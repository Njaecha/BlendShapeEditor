using System;
using System.Collections.Generic;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor.Api
{
	/// A face selection for extension panels. Paint mode drags a brush over the faces under it (scroll for the radius),
	/// Point mode clicks faces or Alt+drags a box. In both, Ctrl removes and the select-linked key adds (with Ctrl:
	/// removes) everything connected to the face under the cursor, or off the mesh grows the selection like SelectLinked. The selection is all or nothing per face; with symmetry
	/// on, the mirrored faces follow. Every stroke, click, box or key press is one undo step. Forward the panel's calls to
	/// the matching methods.
	public sealed class FaceSelectionBrush
	{
		public enum Tool
		{
			Paint,
			Point
		}

		public FaceSelectionBrush(Color color)
		{
			Color = color;
		}

		public Tool Mode { get; set; }

		/// Selected faces, in global face indices.
		public HashSet<int> Faces { get; } = new HashSet<int>();

		/// Changes whenever the selection does.
		public int Version { get; private set; }

		public Color Color { get; set; }

		/// Replaces the selection, as one undo step.
		public void Set(IEditContext context, IEnumerable<int> faces)
		{
			Record(context, () =>
			{
				Faces.Clear();
				foreach (int face in faces)
					if ((uint)face < (uint)context.FaceCount)
						Faces.Add(face);
			});
		}

		public void SelectAll(IEditContext context)
		{
			var all = new int[context.FaceCount];
			for (var i = 0; i < all.Length; i++)
				all[i] = i;
			Set(context, all);
		}

		public void Clear(IEditContext context)
		{
			Set(context, new int[0]);
		}

		public void Invert(IEditContext context)
		{
			var inverted = new List<int>(context.FaceCount - Faces.Count);
			for (var face = 0; face < context.FaceCount; face++)
				if (!Faces.Contains(face))
					inverted.Add(face);
			Set(context, inverted);
		}

		/// Adds every face sharing a vertex (or a welded twin) with a selected face.
		public void Grow(IEditContext context)
		{
			var grown = new HashSet<int>(Faces);
			foreach (int face in Faces)
				ForEachNeighbour(context, face, neighbour => grown.Add(neighbour));
			Set(context, grown);
		}

		/// Drops every selected face that shares a vertex (or a welded twin) with an unselected face.
		public void Shrink(IEditContext context)
		{
			var shrunk = new List<int>();
			foreach (int face in Faces)
			{
				var inner = true;
				ForEachNeighbour(context, face, neighbour => inner &= Faces.Contains(neighbour));
				if (inner)
					shrunk.Add(face);
			}
			Set(context, shrunk);
		}

		/// Adds everything linked to the selection (<see cref="MeshSelection"/>, the context's delimiters).
		public void SelectLinked(IEditContext context)
		{
			var linked = new HashSet<int>(Faces);
			MeshSelection.LinkedFaces(context, Faces, linked);
			Set(context, linked);
		}

		/// Adds the mirror face of every selected face, across the context's mirror plane whether symmetry is on or not.
		/// Returns how many selected faces found no face within the mirror tolerance (-1: no mirror plane).
		public int MirrorSelection(IEditContext context)
		{
			Transform space = context.Space;
			if (context.Mirror == null || !space)
				return -1;
			var mirrored = new HashSet<int>(Faces);
			var unmatched = 0;
			foreach (int face in Faces)
			{
				Vector3 world = space.TransformPoint(context.FaceCenter(face));
				int partner = context.NearestFace(space.InverseTransformPoint(context.Mirror.ReflectPoint(world)), context.MirrorMatchTolerance);
				if (partner >= 0)
					mirrored.Add(partner);
				else
					unmatched++;
			}
			Set(context, mirrored);
			return unmatched;
		}

		/// Replaces the selection without an undo step, e.g. when the session's faces change (null: empty).
		public void Reset(IEnumerable<int> faces = null)
		{
			CancelInteraction(null);
			Faces.Clear();
			if (faces != null)
				foreach (int face in faces)
					Faces.Add(face);
			Version++;
		}

		public bool IsBusy => _painting || _boxing || _clickPending;

		public void OnUpdate(IEditContext context)
		{
			// Released over the window, where the viewport never sees the MouseUp. Update runs before OnGUI, so wait
			// one frame: on the release frame itself the MouseUp is still to come.
			if (!IsBusy)
				return;
			if (UnityEngine.Input.GetMouseButton(0))
			{
				_releasePending = false;
				return;
			}
			if (_releasePending)
				CancelInteraction(context);
			_releasePending = true;
		}

		public void OnViewportEvent(IEditContext context, Event e, Camera camera)
		{
			if (MeshSelection.IsSelectLinkedKey(e, out bool deselect))
			{
				int face = context.HoverFace;
				if (face >= 0 && !IsBusy)
				{
					var linked = new HashSet<int>();
					MeshSelection.LinkedFaces(context, MeshSelection.WithMirror(context, face), linked);
					Record(context, () => Apply(new List<int>(linked), deselect));
				}
				else if (face < 0 && !deselect && !IsBusy && Faces.Count > 0)
					SelectLinked(context);
				e.Use();
				return;
			}
			if (context.IsCameraControlActive && !IsBusy)
				return;

			if (Mode == Tool.Paint && context.HoverFace >= 0 && !_boxing)
			{
				float scroll = context.MouseScrollDelta.y;
				if (scroll != 0f)
					context.BrushRadius = Mathf.Clamp(context.BrushRadius + scroll * 0.001f * BSE.BrushRadiusScrollMod.Value, 0.001f, 0.5f);
			}
			if (e.button != 0)
				return;

			switch (e.type)
			{
				case EventType.MouseDown when e.alt && Mode == Tool.Point:
					_boxing = true;
					_releasePending = false;
					_boxStart = _boxEnd = e.mousePosition;
					context.SetCameraEnabled(false);
					e.Use();
					break;
				case EventType.MouseDown when !e.alt && context.HoverFace >= 0 && Mode == Tool.Paint:
					_strokeBefore = new HashSet<int>(Faces);
					_painting = true;
					_releasePending = false;
					context.SetCameraEnabled(false);
					Paint(context, camera, e.control);
					e.Use();
					break;
				case EventType.MouseDown when !e.alt && context.HoverFace >= 0 && Mode == Tool.Point:
					_clickPending = true;
					_releasePending = false;
					context.SetCameraEnabled(false);
					e.Use();
					break;
				case EventType.MouseDrag when _painting:
					Paint(context, camera, e.control);
					e.Use();
					break;
				case EventType.MouseDrag when _boxing:
					_boxEnd = e.mousePosition;
					e.Use();
					break;
				case EventType.MouseUp when _painting:
					EndStroke(context);
					e.Use();
					break;
				case EventType.MouseUp when _boxing:
				{
					_boxing = false;
					context.SetCameraEnabled(true);
					bool erase = e.control;
					Record(context, () => SelectBox(context, camera, erase));
					e.Use();
					break;
				}
				case EventType.MouseUp when _clickPending:
				{
					_clickPending = false;
					context.SetCameraEnabled(true);
					int face = context.HoverFace;
					bool erase = e.control;
					if (face >= 0)
						Record(context, () => SelectPoint(context, face, erase));
					e.Use();
					break;
				}
			}
		}

		public void OnRender(IEditContext context)
		{
			if (Faces.Count > 0)
				context.DrawFaces(Faces, Color);
			if (_boxing)
				context.DrawScreenRect(_boxStart, _boxEnd);
			else if (context.HoverFace >= 0)
			{
				Color hover = Color;
				hover.a = 0.9f;
				if (Mode == Tool.Paint)
				{
					DrawPaintPreview(context);
					context.DrawBrushCircle(context.HoverPoint, context.HoverNormal, context.BrushRadius, hover);
				}
				else
				{
					_hoverFace[0] = context.HoverFace;
					hover = Color.Lerp(hover, Color.white, 0.5f);
					hover.a = 0.6f;
					context.DrawFaces(_hoverFace, hover);
				}
			}
		}

		/// Ends a stroke, click or box in progress: a stroke is kept, a click or box is dropped.
		public void CancelInteraction(IEditContext context)
		{
			if (_painting && context != null)
				EndStroke(context);
			_painting = false;
			if (_boxing || _clickPending)
				context?.SetCameraEnabled(true);
			_boxing = false;
			_clickPending = false;
		}

		private void EndStroke(IEditContext context)
		{
			_painting = false;
			context.SetCameraEnabled(true);
			PushUndo(context, _strokeBefore);
			_strokeBefore = null;
		}

		private void Paint(IEditContext context, Camera camera, bool erase)
		{
			int seed = context.RaycastFace(camera.ScreenPointToRay(InputHelper.MousePosition), out Vector3 hitWorld, out _);
			CollectBrushFaces(context, seed, hitWorld, _scratch);
			Apply(_scratch, erase);
		}

		/// Shades the faces a stroke would paint here (darker while Ctrl would remove them). Only recollected when the
		/// brush moves or changes.
		private void DrawPaintPreview(IEditContext context)
		{
			Vector3 point = context.HoverPoint;
			float radius = context.BrushRadius;
			bool symmetry = context.SymmetryEnabled;
			if (context.HoverFace != _previewFace || point != _previewPoint || radius != _previewRadius || symmetry != _previewSymmetry)
			{
				CollectBrushFaces(context, context.HoverFace, point, _preview);
				_previewFace = context.HoverFace;
				_previewPoint = point;
				_previewRadius = radius;
				_previewSymmetry = symmetry;
			}
			if (_preview.Count == 0)
				return;
			bool erase = UnityEngine.Input.GetKey(KeyCode.LeftControl) || UnityEngine.Input.GetKey(KeyCode.RightControl);
			Color tint = erase ? Color.Lerp(Color, Color.black, 0.6f) : Color.Lerp(Color, Color.white, 0.5f);
			tint.a = 0.45f;
			context.DrawFaces(_preview, tint);
		}

		/// The faces under the brush at a hit on `seed` (world point), and with symmetry on at the mirrored point.
		private static void CollectBrushFaces(IEditContext context, int seed, Vector3 hitWorld, List<int> result)
		{
			result.Clear();
			Transform space = context.Space;
			if (seed < 0 || !space)
				return;
			float localRadius = space.InverseTransformVector(new Vector3(context.BrushRadius, 0f, 0f)).magnitude;
			CollectConnected(context, seed, space.InverseTransformPoint(hitWorld), localRadius, context.VisibleFaces, result);

			if (!context.SymmetryEnabled || context.Mirror == null)
				return;
			Vector3 mirrored = space.InverseTransformPoint(context.Mirror.ReflectPoint(hitWorld));
			int mirrorSeed = context.NearestFace(mirrored, localRadius);
			if (mirrorSeed < 0)
				return;
			// No visibility filter: the mirrored side is often turned away from the camera.
			CollectConnected(context, mirrorSeed, mirrored, localRadius, null, result);
		}

		/// The faces around `seed` whose centre is within the radius, reached by walking across shared vertices so a
		/// stroke stays on the surface under the brush (no reaching through to clothing underneath).
		private static void CollectConnected(IEditContext context, int seed, Vector3 center, float radius, bool[] visible,
			List<int> result)
		{
			float radiusSq = radius * radius;
			var seen = new HashSet<int> { seed };
			var queue = new Queue<int>();
			queue.Enqueue(seed);
			while (queue.Count > 0)
			{
				int face = queue.Dequeue();
				result.Add(face);
				ForEachNeighbour(context, face, neighbour =>
				{
					if (!seen.Add(neighbour))
						return;
					if (visible != null && neighbour < visible.Length && !visible[neighbour])
						return;
					if ((context.FaceCenter(neighbour) - center).sqrMagnitude <= radiusSq)
						queue.Enqueue(neighbour);
				});
			}
		}

		/// A face and, with symmetry on, the face at its mirrored centre.
		private void SelectPoint(IEditContext context, int face, bool erase)
		{
			_scratch.Clear();
			_scratch.Add(face);
			int partner = MeshSelection.MirrorFace(context, face);
			if (partner >= 0)
				_scratch.Add(partner);
			Apply(_scratch, erase);
		}

		private void SelectBox(IEditContext context, Camera camera, bool erase)
		{
			Transform space = context.Space;
			if (!space)
				return;
			float xMin = Mathf.Min(_boxStart.x, _boxEnd.x);
			float xMax = Mathf.Max(_boxStart.x, _boxEnd.x);
			// GUI space (Y down) to screen space (Y up)
			float yMin = Screen.height - Mathf.Max(_boxStart.y, _boxEnd.y);
			float yMax = Screen.height - Mathf.Min(_boxStart.y, _boxEnd.y);
			var rect = new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
			bool[] visible = context.VisibleFaces;
			Matrix4x4 toWorld = space.localToWorldMatrix;
			var projector = new ScreenProjector(camera);

			_scratch.Clear();
			int faceCount = context.FaceCount;
			for (var face = 0; face < faceCount; face++)
			{
				if (visible != null && face < visible.Length && !visible[face])
					continue;
				if (projector.Project(toWorld.MultiplyPoint3x4(context.FaceCenter(face)), out float x, out float y)
				    && rect.Contains(new Vector2(x, y)))
					_scratch.Add(face);
			}

			if (context.SymmetryEnabled && context.Mirror != null)
			{
				float tolerance = context.MirrorMatchTolerance;
				int count = _scratch.Count;
				for (var i = 0; i < count; i++)
				{
					Vector3 world = toWorld.MultiplyPoint3x4(context.FaceCenter(_scratch[i]));
					int partner = context.NearestFace(space.InverseTransformPoint(context.Mirror.ReflectPoint(world)), tolerance);
					if (partner >= 0)
						_scratch.Add(partner);
				}
			}
			Apply(_scratch, erase);
		}

		private void Apply(List<int> faces, bool erase)
		{
			var changed = false;
			foreach (int face in faces)
				changed |= erase ? Faces.Remove(face) : Faces.Add(face);
			if (changed)
				Version++;
		}

		/// Faces sharing a vertex with `face`, or with a vertex welded to one of its corners.
		private static void ForEachNeighbour(IEditContext context, int face, Action<int> visit)
		{
			int[] triangles = context.Triangles;
			IList<int>[] facesOfVertex = context.FacesOfVertex;
			for (var corner = 0; corner < 3; corner++)
			{
				int vertex = triangles[face * 3 + corner];
				int[] welded = context.WeldedTo(vertex);
				if (welded == null)
				{
					foreach (int other in facesOfVertex[vertex])
						visit(other);
					continue;
				}
				foreach (int twin in welded)
					foreach (int other in facesOfVertex[twin])
						visit(other);
			}
		}

		private void Record(IEditContext context, Action edit)
		{
			var before = new HashSet<int>(Faces);
			edit();
			Version++;
			PushUndo(context, before);
		}

		private void PushUndo(IEditContext context, HashSet<int> before)
		{
			if (before == null)
				return;
			var added = new List<int>();
			var removed = new List<int>();
			foreach (int face in Faces)
				if (!before.Contains(face))
					added.Add(face);
			foreach (int face in before)
				if (!Faces.Contains(face))
					removed.Add(face);
			if (added.Count > 0 || removed.Count > 0)
				context.PushUndo(new UndoEntry(this, added.ToArray(), removed.ToArray()));
		}

		private sealed class UndoEntry : IUndoEntry
		{
			public UndoEntry(FaceSelectionBrush owner, int[] added, int[] removed)
			{
				_owner = owner;
				_added = added;
				_removed = removed;
			}

			public void Undo(UndoContext ctx) => Swap(_added, _removed);

			public void Redo(UndoContext ctx) => Swap(_removed, _added);

			private void Swap(int[] drop, int[] restore)
			{
				foreach (int face in drop)
					_owner.Faces.Remove(face);
				foreach (int face in restore)
					_owner.Faces.Add(face);
				_owner.Version++;
			}

			private readonly FaceSelectionBrush _owner;
			private readonly int[] _added;
			private readonly int[] _removed;
		}

		private readonly List<int> _scratch = new List<int>();
		private HashSet<int> _strokeBefore;
		private readonly int[] _hoverFace = new int[1];
		private readonly List<int> _preview = new List<int>();
		private int _previewFace = -1;
		private Vector3 _previewPoint;
		private float _previewRadius;
		private bool _previewSymmetry;
		private bool _painting;
		private bool _boxing;
		private bool _clickPending;
		private bool _releasePending;
		private Vector2 _boxStart;
		private Vector2 _boxEnd;
	}
}

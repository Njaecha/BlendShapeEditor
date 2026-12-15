using System;
using System.Collections.Generic;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor.Api
{
	/// Paints per-vertex weights the way the mask is painted, for panels: Paint mode drags a brush over the surface
	/// under the cursor (strength, hardness, the shared brush radius and falloff), Select mode clicks vertices or
	/// Alt+drags a box. Ctrl lowers instead of raising. In both, the select-linked key fills (with Ctrl: clears)
	/// everything connected to the face under the cursor. Welded twins and, with symmetry on, the mirrored vertices
	/// follow. Every stroke, click, box or key press is one undo step. Forward the panel's calls to the matching methods.
	public sealed class VertexWeightBrush
	{
		public enum Tool
		{
			Paint,
			Select
		}

		public VertexWeightBrush(IVertexWeights weights, Color color)
		{
			Weights = weights;
			Color = color;
		}

		public IVertexWeights Weights { get; set; }
		public Color Color { get; set; }
		public Tool Mode { get; set; }

		/// Weight a stroke paints up to.
		public float Strength { get; set; } = 1f;

		/// Share of the brush radius painted at full strength; the falloff only covers the rest.
		public float Hardness { get; set; } = 0.5f;

		public bool IsBusy => _painting || _boxing || _clickPending;

		public void Invert(IEditContext context)
		{
			Record(context, () =>
			{
				for (var i = 0; i < Weights.VertexCount; i++)
					Weights.Set(i, 1f - Weights.Get(i));
			});
		}

		public void Clear(IEditContext context)
		{
			Record(context, () =>
			{
				for (var i = 0; i < Weights.VertexCount; i++)
					Weights.Set(i, 0f);
			});
		}

		/// Raises everything linked to the vertices with weight (<see cref="MeshSelection"/>, the context's
		/// delimiters) to full weight.
		public void SelectLinked(IEditContext context)
		{
			if (Weights == null)
				return;
			var seeds = new List<int>();
			for (var i = 0; i < Weights.VertexCount; i++)
				if (Weights.Get(i) > 0f)
					seeds.Add(i);
			var linked = new HashSet<int>();
			MeshSelection.LinkedVertices(context, seeds, linked);
			Record(context, () =>
			{
				foreach (int vertex in linked)
					ApplyWithTwins(context, vertex, 1f, false);
			});
		}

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
			if (Weights == null)
				return;
			if (MeshSelection.IsSelectLinkedKey(e, out bool deselect))
			{
				int face = context.HoverFace;
				if (face >= 0 && !IsBusy)
				{
					var linked = new HashSet<int>();
					MeshSelection.LinkedVerticesOfFaces(context, MeshSelection.WithMirror(context, face), linked);
					Record(context, () =>
					{
						foreach (int vertex in linked)
							ApplyWithTwins(context, vertex, 1f, deselect);
					});
				}
				else if (face < 0 && !deselect && !IsBusy)
					SelectLinked(context);
				e.Use();
				return;
			}
			if (context.IsCameraControlActive && !IsBusy)
				return;
			if (Mode == Tool.Paint)
				ProcessPaintEvent(context, e, camera);
			else
				ProcessSelectEvent(context, e, camera);
		}

		public void OnRender(IEditContext context)
		{
			if (_boxing)
				context.DrawScreenRect(_boxStart, _boxEnd);
			else if (Mode == Tool.Paint && context.HoverFace >= 0)
			{
				Color ring = Color;
				ring.a = 0.9f;
				context.DrawBrushCircle(context.HoverPoint, context.HoverNormal, context.BrushRadius, ring);
			}
		}

		/// Ends whatever is in progress: a stroke is kept, a click or box is dropped.
		public void CancelInteraction(IEditContext context)
		{
			if (_painting && context != null)
				EndStroke(context);
			_painting = false;
			if ((_boxing || _clickPending) && context != null)
				context.SetCameraEnabled(true);
			_boxing = false;
			_clickPending = false;
		}

		#region Paint

		private void ProcessPaintEvent(IEditContext context, Event e, Camera camera)
		{
			if (context.HoverFace >= 0 || _painting)
			{
				float scroll = context.MouseScrollDelta.y;
				if (scroll != 0f)
				{
					if (e.alt)
						Strength = Mathf.Clamp(Strength + scroll * 0.001f * BSE.BrushStrengthScrollMod.Value, 0.01f, 1f);
					else
						context.BrushRadius = Mathf.Clamp(context.BrushRadius + scroll * 0.001f * BSE.BrushRadiusScrollMod.Value, 0.001f, 0.5f);
				}
			}
			if (e.button != 0)
				return;
			if (e.type == EventType.MouseDown && !e.alt && context.HoverFace >= 0)
			{
				_strokeBefore = VertexWeightsUndoEntry.Snapshot(Weights);
				_painting = true;
				_releasePending = false;
				context.SetCameraEnabled(false);
				Paint(context, camera, e.control);
				e.Use();
			}
			else if (e.type == EventType.MouseDrag && _painting)
			{
				Paint(context, camera, e.control);
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _painting)
			{
				EndStroke(context);
				e.Use();
			}
		}

		private void EndStroke(IEditContext context)
		{
			_painting = false;
			context.SetCameraEnabled(true);
			PushUndo(context, _strokeBefore);
			_strokeBefore = null;
		}

		/// Paints the connected surface under the brush, so a stroke does not reach through to a separate layer
		/// (clothing over skin) or to faces turned away from the camera. With symmetry on, the brush is repeated at
		/// the mirrored hit point, so it doesn't depend on the mesh being exactly symmetric.
		private void Paint(IEditContext context, Camera camera, bool erase)
		{
			Transform space = context.Space;
			if (!space)
				return;
			Ray ray = camera.ScreenPointToRay(InputHelper.MousePosition);
			if (!context.CollectBrushVertices(ray, _hits, true, out Vector3 hitWorld, out Vector3 hitNormal))
				return;
			PaintRegion(context, _hits, space.InverseTransformPoint(hitWorld), erase);

			if (!context.SymmetryEnabled || context.Mirror == null)
				return;
			Vector3 mirrorWorld = context.Mirror.ReflectPoint(hitWorld);
			// No visibility filter: the mirrored side is often turned away from the camera.
			context.CollectBrushVerticesAt(mirrorWorld, context.Mirror.ReflectVector(hitNormal), _hits);
			PaintRegion(context, _hits, space.InverseTransformPoint(mirrorWorld), erase);
		}

		/// Weights each vertex of `region` by its distance from `center` (session space), shaped by hardness.
		private void PaintRegion(IEditContext context, Dictionary<int, float> region, Vector3 center, bool erase)
		{
			Vector3[] positions = context.Positions;
			float localRadius = context.Space.InverseTransformVector(new Vector3(context.BrushRadius, 0f, 0f)).magnitude;
			if (positions == null || localRadius <= 0f)
				return;
			foreach (int vertex in region.Keys)
			{
				float distance = Vector3.Distance(positions[vertex], center) / localRadius;
				Apply(context, vertex, Falloff(context, distance) * Strength, erase, false);
			}
		}

		/// Full strength inside `Hardness` of the radius, then the brush falloff across the remaining ring.
		private float Falloff(IEditContext context, float normalizedDistance)
		{
			if (normalizedDistance <= Hardness || Hardness >= 1f)
				return normalizedDistance <= 1f ? 1f : 0f;
			return context.BrushFalloffAt((normalizedDistance - Hardness) / (1f - Hardness));
		}

		#endregion

		#region Select

		/// Click a vertex, or Alt+drag a box; Ctrl lowers.
		private void ProcessSelectEvent(IEditContext context, Event e, Camera camera)
		{
			if (e.button != 0)
				return;
			if (e.type == EventType.MouseDown && e.alt)
			{
				_boxing = true;
				_releasePending = false;
				_boxStart = _boxEnd = e.mousePosition;
				context.SetCameraEnabled(false);
				e.Use();
			}
			else if (e.type == EventType.MouseDrag && _boxing)
			{
				_boxEnd = e.mousePosition;
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _boxing)
			{
				_boxing = false;
				context.SetCameraEnabled(true);
				bool erase = e.control;
				Record(context, () => SelectBox(context, camera, erase));
				e.Use();
			}
			else if (e.type == EventType.MouseDown && context.HoverVertex >= 0)
			{
				_clickPending = true;
				_releasePending = false;
				context.SetCameraEnabled(false);
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _clickPending)
			{
				_clickPending = false;
				context.SetCameraEnabled(true);
				int vertex = context.HoverVertex;
				bool erase = e.control;
				if (vertex >= 0)
					Record(context, () => Apply(context, vertex, 1f, erase, true));
				e.Use();
			}
		}

		private void SelectBox(IEditContext context, Camera camera, bool erase)
		{
			bool isClick = Mathf.Abs(_boxEnd.x - _boxStart.x) < 5f && Mathf.Abs(_boxEnd.y - _boxStart.y) < 5f;
			if (isClick)
			{
				if (context.HoverVertex >= 0)
					Apply(context, context.HoverVertex, 1f, erase, true);
				return;
			}
			// GUI space (Y down) to screen space (Y up)
			float xMin = Mathf.Min(_boxStart.x, _boxEnd.x);
			float xMax = Mathf.Max(_boxStart.x, _boxEnd.x);
			float yMin = Screen.height - Mathf.Max(_boxStart.y, _boxEnd.y);
			float yMax = Screen.height - Mathf.Min(_boxStart.y, _boxEnd.y);
			context.CollectVerticesInScreenRect(camera, new Rect(xMin, yMin, xMax - xMin, yMax - yMin), _boxHits, true);
			foreach (int vertex in _boxHits)
				Apply(context, vertex, 1f, erase, true);
		}

		#endregion

		/// Raises (or with `erase`, lowers) a vertex to `amount`, together with its welded twins and, with `mirror` while
		/// symmetry is on, the vertex nearest its mirrored position. Painting only raises and erasing only lowers, so
		/// going over the same spot within a stroke doesn't build up.
		private void Apply(IEditContext context, int vertex, float amount, bool erase, bool mirror)
		{
			ApplyWithTwins(context, vertex, amount, erase);
			Vector3[] positions = context.Positions;
			if (!mirror || !context.SymmetryEnabled || context.Mirror == null || !context.Space || positions == null
			    || (uint)vertex >= (uint)positions.Length)
				return;
			Vector3 mirrored = context.Space.InverseTransformPoint(context.Mirror.ReflectPoint(context.Space.TransformPoint(positions[vertex])));
			int partner = context.NearestVertex(mirrored, context.MirrorMatchTolerance);
			if (partner >= 0)
				ApplyWithTwins(context, partner, amount, erase);
		}

		private void ApplyWithTwins(IEditContext context, int vertex, float amount, bool erase)
		{
			ApplyOne(vertex, amount, erase);
			int[] twins = context.WeldedTo(vertex);
			if (twins == null)
				return;
			foreach (int twin in twins)
				ApplyOne(twin, amount, erase);
		}

		private void ApplyOne(int vertex, float amount, bool erase)
		{
			float weight = Weights.Get(vertex);
			Weights.Set(vertex, erase ? Mathf.Min(weight, 1f - amount) : Mathf.Max(weight, amount));
		}

		private void Record(IEditContext context, Action edit)
		{
			if (Weights == null)
				return;
			float[] before = VertexWeightsUndoEntry.Snapshot(Weights);
			edit();
			PushUndo(context, before);
		}

		private void PushUndo(IEditContext context, float[] before)
		{
			VertexWeightsUndoEntry entry = VertexWeightsUndoEntry.FromSnapshot(Weights, before);
			if (entry != null)
				context.PushUndo(entry);
		}

		private readonly Dictionary<int, float> _hits = new Dictionary<int, float>();
		private readonly List<int> _boxHits = new List<int>();
		private float[] _strokeBefore;
		private bool _painting;
		private bool _boxing;
		private bool _clickPending;
		private bool _releasePending;
		private Vector2 _boxStart;
		private Vector2 _boxEnd;
	}
}

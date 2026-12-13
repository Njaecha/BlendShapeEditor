using System;
using System.Collections.Generic;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// The vertex mask (frozen vertices) and the gizmo selection's undo, split out of the main overlay file.
	public partial class ShapePaintOverlay
	{
		private void UpdateMaskTools()
		{
			MeshToolRequest request = Window.PendingMeshRequest;
			Window.PendingMeshRequest = MeshToolRequest.None;

			if (!Window.IsEditMode || !_session.HasTarget)
			{
				CancelMaskInteraction();
				Window.MaskConfiguring = false;
				Window.MaskedVertexCount = 0;
				return;
			}

			VertexMask mask = _session.Mask;
			switch (request)
			{
				case MeshToolRequest.InvertMask:
					RecordMaskEdit(mask.Invert);
					break;
				case MeshToolRequest.ClearMask:
					RecordMaskEdit(mask.Clear);
					break;
			}

			if (!Window.MaskConfiguring)
				CancelMaskInteraction();
			UpdateMaskRelease();

			if (mask.Version != _maskVersion)
			{
				_maskVersion = mask.Version;
				_wireColorsDirty = true;
			}
			Window.MaskedVertexCount = mask.MaskedCount;
			RefreshGizmoTarget();
		}

		/// Released over the UI, where OnGUI never sees the MouseUp. Update runs before OnGUI, so wait one frame:
		/// on the release frame itself the MouseUp is still to come.
		private void UpdateMaskRelease()
		{
			if (!_maskPainting && !_maskClickPending && !_maskBoxSelecting)
				return;
			if (UnityEngine.Input.GetMouseButton(0))
			{
				_maskReleasePending = false;
				return;
			}
			if (_maskReleasePending)
				CancelMaskInteraction();
			_maskReleasePending = true;
		}

		/// Ends whatever mask interaction is in progress: a paint stroke is kept, a click or box is dropped.
		private void CancelMaskInteraction()
		{
			if (_maskPainting)
				EndMaskStroke();
			if (_maskBoxSelecting)
			{
				_maskBoxSelecting = false;
				_isBoxSelecting = false;
				Input?.SetCameraEnabled(true);
			}
			if (_maskClickPending)
			{
				_maskClickPending = false;
				Input?.SetCameraEnabled(true);
			}
		}

		#region Undo

		/// Runs a mask change as a single undo step.
		private void RecordMaskEdit(Action edit)
		{
			float[] before = _session.Mask.Snapshot();
			edit();
			PushMaskUndo(before);
		}

		private void PushMaskUndo(float[] before)
		{
			MaskUndoEntry entry = MaskUndoEntry.FromSnapshot(_session.Mask, before);
			if (entry == null || _undoStack == null)
				return;
			_undoStack.Push(entry);
			StudioUndoBridge.PushDummy(this);
		}

		/// Runs a gizmo selection change as a single undo step.
		private void RecordSelectionEdit(Action edit)
		{
			var before = new HashSet<int>(_session.SelectedVertices);
			edit();
			PushSelectionUndo(before);
		}

		private void PushSelectionUndo(HashSet<int> before)
		{
			HashSet<int> now = _session.SelectedVertices;
			var added = new List<int>();
			var removed = new List<int>();
			foreach (int vertex in now)
				if (!before.Contains(vertex))
					added.Add(vertex);
			foreach (int vertex in before)
				if (!now.Contains(vertex))
					removed.Add(vertex);
			if (added.Count == 0 && removed.Count == 0)
				return;

			_undoStack?.Push(new SelectionUndoEntry(now, added.ToArray(), removed.ToArray()));
			StudioUndoBridge.PushDummy(this);
		}

		/// Undoing a selection change bypasses the gizmo; refreshing it once the selection settles keeps the gizmo
		/// on what is actually selected.
		private void RefreshGizmoTarget()
		{
			if (_isBrushing || _session.Positions == null || SelectionKey() == _gizmoSelectionKey)
				return;
			UpdateGizmoTarget(_session.Positions);
		}

		private long SelectionKey()
		{
			unchecked
			{
				ulong hash = (ulong)_session.VertexCount * 31UL;
				foreach (int vertex in _session.SelectedVertices)
					hash += ((ulong)vertex + 1UL) * 0x9E3779B97F4A7C15UL;
				return (long)(hash ^ (ulong)_session.SelectedVertices.Count << 40);
			}
		}

		#endregion

		#region Input

		private void ProcessMaskEvent(Event e, Camera cam)
		{
			if (Input.IsCamControlNow && !_maskPainting && !_maskBoxSelecting && !_maskClickPending)
				return;
			if (Window.MaskToolIndex == 0)
				ProcessMaskPaintEvent(e, cam);
			else
				ProcessMaskSelectEvent(e, cam);
		}

		private void ProcessMaskPaintEvent(Event e, Camera cam)
		{
			if (_hasHit || _maskPainting)
			{
				float delta = InputHelper.MouseScrollDelta.y;
				if (e.alt)
					Window.MaskStrength = Mathf.Clamp(Window.MaskStrength + delta * 0.001f * BSE.BrushStrengthScrollMod.Value, 0.01f, 1f);
				else
					Window.BrushRadius = Mathf.Clamp(Window.BrushRadius + delta * 0.001f * BSE.BrushRadiusScrollMod.Value, 0.001f, 0.5f);
			}
			if (e.button != 0)
				return;
			if (e.type == EventType.MouseDown && !e.alt && _hasHit)
			{
				_maskStrokeBefore = _session.Mask.Snapshot();
				_maskPainting = true;
				_maskReleasePending = false;
				Input?.SetCameraEnabled(false);
				PaintMask(e, cam);
				e.Use();
			}
			else if (e.type == EventType.MouseDrag && _maskPainting)
			{
				PaintMask(e, cam);
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _maskPainting)
			{
				EndMaskStroke();
				e.Use();
			}
		}

		private void EndMaskStroke()
		{
			if (!_maskPainting)
				return;
			_maskPainting = false;
			PushMaskUndo(_maskStrokeBefore);
			_maskStrokeBefore = null;
			Input?.SetCameraEnabled(true);
		}

		/// Click a vertex, or Alt+drag a box, to mask; Ctrl unmasks.
		private void ProcessMaskSelectEvent(Event e, Camera cam)
		{
			if (e.button != 0)
				return;
			if (e.type == EventType.MouseDown && e.alt)
			{
				_isBoxSelecting = true;
				_maskBoxSelecting = true;
				_maskReleasePending = false;
				_boxStart = e.mousePosition;
				_boxEnd = e.mousePosition;
				Input?.SetCameraEnabled(false);
				e.Use();
			}
			else if (e.type == EventType.MouseDrag && _maskBoxSelecting)
			{
				_boxEnd = e.mousePosition;
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _maskBoxSelecting)
			{
				_maskBoxSelecting = false;
				_isBoxSelecting = false;
				bool erase = e.control;
				RecordMaskEdit(() => MaskBox(cam, erase));
				Input?.SetCameraEnabled(true);
				e.Use();
			}
			else if (e.type == EventType.MouseDown && _hoverVertexIndex >= 0)
			{
				_maskClickPending = true;
				_maskReleasePending = false;
				Input?.SetCameraEnabled(false);
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _maskClickPending)
			{
				_maskClickPending = false;
				Input?.SetCameraEnabled(true);
				int vertex = _hoverVertexIndex;
				bool erase = e.control;
				if (vertex >= 0)
					RecordMaskEdit(() => MaskVertex(vertex, 1f, erase));
				e.Use();
			}
		}

		private void MaskBox(Camera cam, bool erase)
		{
			bool isClick = Mathf.Abs(_boxEnd.x - _boxStart.x) < 5f && Mathf.Abs(_boxEnd.y - _boxStart.y) < 5f;
			if (isClick)
			{
				if (_hoverVertexIndex >= 0)
					MaskVertex(_hoverVertexIndex, 1f, erase);
				return;
			}
			// GUI space (Y down) to screen space (Y up)
			float xMin = Mathf.Min(_boxStart.x, _boxEnd.x);
			float xMax = Mathf.Max(_boxStart.x, _boxEnd.x);
			float yMin = Screen.height - Mathf.Max(_boxStart.y, _boxEnd.y);
			float yMax = Screen.height - Mathf.Min(_boxStart.y, _boxEnd.y);
			_session.CollectInScreenRect(cam, new Rect(xMin, yMin, xMax - xMin, yMax - yMin), _maskScratchList, VisibleVertexFilter());
			foreach (int vertex in _maskScratchList)
				MaskVertex(vertex, 1f, erase);
		}

		/// Paints the connected surface under the brush, so a stroke does not reach through to a separate layer
		/// (clothing over skin) or to faces turned away from the camera. With symmetry on, the brush is repeated at
		/// the mirrored hit point like the deformation brushes do, so it doesn't depend on the mesh being exactly
		/// symmetric.
		private void PaintMask(Event e, Camera cam)
		{
			Transform space = _session.Space;
			if (!space)
				return;
			float strength = _session.Strength;
			_session.Strength = 1f;
			BrushResult result = _session.BrushSelect(cam.ScreenPointToRay(InputHelper.MousePosition));
			if (result == null || result.AffectedVertices.Count == 0)
			{
				_session.Strength = strength;
				return;
			}
			Vector3 hitWorld = result.HitPoint;
			Vector3 hitNormal = result.HitNormal;
			bool erase = e.control;
			CollectSurfaceRegion(result, _maskPaintHits, VisibleVertexFilter());
			PaintMaskRegion(_maskPaintHits, space.InverseTransformPoint(hitWorld), erase);

			if (_symmetryEnabled)
			{
				Vector3 mirrorWorld = _mirrorPlane.ReflectPoint(hitWorld);
				Vector3 mirrorSpace = space.InverseTransformPoint(mirrorWorld);
				BrushResult mirrored = _session.BrushSelectAtPoint(mirrorSpace, mirrorWorld, _mirrorPlane.ReflectVector(hitNormal));
				if (mirrored != null)
				{
					// No visibility filter: the mirrored side is often turned away from the camera.
					CollectSurfaceRegion(mirrored, _maskPaintHits);
					PaintMaskRegion(_maskPaintHits, mirrorSpace, erase);
				}
			}
			_session.Strength = strength;
		}

		/// Masks each vertex of `region` by its distance from `center` (session space), shaped by hardness.
		private void PaintMaskRegion(Dictionary<int, float> region, Vector3 center, bool erase)
		{
			Vector3[] positions = _session.Positions;
			float localRadius = _session.Space.InverseTransformVector(new Vector3(Window.BrushRadius, 0f, 0f)).magnitude;
			if (positions == null || localRadius <= 0f)
				return;
			float amount = Window.MaskStrength;
			float hardness = Window.MaskHardness;
			foreach (int vertex in region.Keys)
			{
				float distance = Vector3.Distance(positions[vertex], center) / localRadius;
				MaskVertex(vertex, MaskFalloff(distance, hardness) * amount, erase, false);
			}
		}

		/// Full strength inside `hardness` of the radius, then the brush falloff across the remaining ring.
		private float MaskFalloff(float normalizedDistance, float hardness)
		{
			if (normalizedDistance <= hardness || hardness >= 1f)
				return normalizedDistance <= 1f ? 1f : 0f;
			return _session.CalculateFalloff((normalizedDistance - hardness) / (1f - hardness));
		}

		/// Per-vertex visibility for picking, or null when every vertex counts (vertex back-face culling off, or
		/// no visibility computed yet). Picking follows what the dots show.
		private bool[] VisibleVertexFilter()
		{
			bool cull = Window.VertexDisplayMode == ShapeEditorWindow.VertexDisplayType.BackfaceCulling;
			return cull && _vertexVisible != null && _vertexVisible.Length == _session.VertexCount ? _vertexVisible : null;
		}

		/// Masks (or with `erase`, unmasks) a vertex up to `amount`, together with its welded twins and, with
		/// `mirror` while symmetry is on, the vertex nearest its mirrored position. Painting only raises the mask and
		/// erasing only lowers it, so going over the same spot within a stroke doesn't build up.
		private void MaskVertex(int vertex, float amount, bool erase, bool mirror = true)
		{
			_maskApplyAmount = amount;
			_maskApplyErase = erase;
			MaskWithTwins(vertex);
			Vector3[] positions = _session.Positions;
			if (!mirror || !_symmetryEnabled || _session.Grid == null || !_session.Space || positions == null || vertex >= positions.Length)
				return;
			int partner = NearestVertex(_mirrorPlane.ReflectSpacePoint(_session.Space, positions[vertex]));
			if (partner >= 0)
				MaskWithTwins(partner);
		}

		/// The vertex nearest `spacePoint`, or -1. The search starts at Mirror Match Tolerance and widens until it
		/// finds one, up to 5% of the mesh size, so a slightly asymmetric mesh still finds its partner but a point
		/// with nothing nearby (off the mesh) doesn't grab a far-away vertex.
		private int NearestVertex(Vector3 spacePoint)
		{
			if (_nearestCallback == null)
				_nearestCallback = (found, distSq) =>
				{
					if (distSq < _nearestDistSq)
					{
						_nearestDistSq = distSq;
						_nearestIndex = found;
					}
				};
			float maxRadius = Mathf.Max(_meshBoundsLocal.extents.magnitude * 0.05f, BSE.MirrorMatchTolerance.Value);
			_nearestIndex = -1;
			_nearestDistSq = float.MaxValue;
			for (float radius = BSE.MirrorMatchTolerance.Value; ; radius *= 4f)
			{
				radius = Mathf.Min(radius, maxRadius);
				_session.Grid.FindVerticesInRadius(spacePoint, radius, _nearestCallback);
				if (_nearestIndex >= 0 || radius >= maxRadius)
					return _nearestIndex;
			}
		}

		private void MaskWithTwins(int vertex)
		{
			MaskOne(vertex);
			if (Window.WeldEnabled && _weldGroups.TryGetGroup(vertex, out int[] twins))
				foreach (int twin in twins)
					MaskOne(twin);
		}

		private void MaskOne(int vertex)
		{
			VertexMask mask = _session.Mask;
			float weight = mask.Get(vertex);
			mask.Set(vertex, _maskApplyErase ? Mathf.Min(weight, 1f - _maskApplyAmount) : Mathf.Max(weight, _maskApplyAmount));
		}

		#endregion

		#region Drawing

		/// Paints the base colours, then tints the edges of masked vertices by how masked they are.
		private void RebuildWireColors(bool useSoftColors, bool useBrushColors, bool showWeldColor,
			HashSet<int> selectedVerts, HashSet<int> mirrorVerts)
		{
			PaintWireColors(useSoftColors, useBrushColors, showWeldColor, selectedVerts, mirrorVerts);

			VertexMask mask = _session.Mask;
			if (mask.IsEmpty || _wireColors == null
			    || Window.WireframeDisplayMode == ShapeEditorWindow.WireframeDisplayType.Interact)
				return;
			Color32 maskedColor = BSE.WireColorMasked.Value;
			int count = Math.Min(_wireColors.Length, mask.VertexCount);
			for (var i = 0; i < count; i++)
			{
				float weight = mask.Get(i);
				if (weight > 0f)
					_wireColors[i] = Color32.Lerp(_wireColors[i], maskedColor, weight);
			}
		}

		/// Dots of masked vertices fade out by how masked they are.
		private float MaskedDotAlpha(int vertex)
		{
			float weight = _session.Mask.Get(vertex);
			return weight > 0f ? Mathf.Lerp(1f, BSE.MaskedVertexOpacity.Value, weight) : 1f;
		}

		/// While configuring the mask, shades every face touching a masked vertex, fading with the mask weight.
		/// Drawn like the wireframe: through other geometry, back faces culled when the wireframe culls them.
		private void DrawMaskFill()
		{
			VertexMask mask = _session.Mask;
			if (!Window.MaskConfiguring || mask.IsEmpty || Window.OverlayHide || _wireTris == null || _wireVerts == null
			    || _triFrontFacing == null || _triFrontFacing.Length != _wireTris.Length / 3)
				return;
			IList<EditPart> parts = _session.Parts;
			int[] partOf = _session.PartIndexOfVertex;
			if (_wireParts.Count != parts.Count || partOf == null || partOf.Length != _wireVerts.Length
			    || mask.VertexCount != _wireVerts.Length)
				return;

			Color32 fill = BSE.MaskFillColor.Value;
			foreach (WirePartMesh wire in _wireParts)
			{
				wire.FillScratch.Clear();
				if (_maskFillColorsDirty)
					wire.FillMaskVersion = -1;
			}
			_maskFillColorsDirty = false;
			bool cull = Window.WireframeDisplayMode == ShapeEditorWindow.WireframeDisplayType.BackfaceCulling;
			int triCount = _wireTris.Length / 3;
			for (var t = 0; t < triCount; t++)
			{
				if (cull && !_triFrontFacing[t])
					continue;
				int b = t * 3;
				int i0 = _wireTris[b];
				int i1 = _wireTris[b + 1];
				int i2 = _wireTris[b + 2];
				if (mask.Get(i0) <= 0f && mask.Get(i1) <= 0f && mask.Get(i2) <= 0f)
					continue;
				int p = partOf[i0];
				int offset = parts[p].Offset;
				List<int> indices = _wireParts[p].FillScratch;
				indices.Add(i0 - offset);
				indices.Add(i1 - offset);
				indices.Add(i2 - offset);
			}

			_cursorMaterial.SetPass(0);
			for (var p = 0; p < _wireParts.Count; p++)
			{
				WirePartMesh wire = _wireParts[p];
				int count = wire.FillScratch.Count;
				if (count == 0)
					continue;
				int offset = parts[p].Offset;
				if (!wire.FillMesh)
				{
					wire.FillMesh = new Mesh();
					wire.FillMesh.MarkDynamic();
					wire.FillColors = new Color32[wire.Verts.Length];
					wire.FillMaskVersion = -1;
				}
				if (wire.FillMaskVersion != mask.Version)
				{
					wire.FillMaskVersion = mask.Version;
					for (var i = 0; i < wire.FillColors.Length; i++)
					{
						Color32 c = fill;
						c.a = (byte)(fill.a * mask.Get(offset + i));
						wire.FillColors[i] = c;
					}
				}
				Array.Copy(_wireVerts, offset, wire.Verts, 0, wire.Verts.Length);
				wire.FillMesh.vertices = wire.Verts;
				wire.FillMesh.colors32 = wire.FillColors;
				if (wire.FillIndices == null || wire.FillIndices.Length != count)
					wire.FillIndices = new int[count];
				wire.FillScratch.CopyTo(wire.FillIndices);
				wire.FillMesh.SetIndices(wire.FillIndices, MeshTopology.Triangles, 0);
				Graphics.DrawMeshNow(wire.FillMesh, Matrix4x4.identity);
			}
		}

		#endregion

		private long _gizmoSelectionKey = -1;
		private int _maskVersion = -1;
		private bool _maskFillColorsDirty = true;
		private bool _maskPainting;
		private bool _maskBoxSelecting;
		private bool _maskClickPending;
		private bool _maskReleasePending;
		private float[] _maskStrokeBefore;
		private float _maskApplyAmount;
		private bool _maskApplyErase;
		private Action<int, float> _nearestCallback;
		private int _nearestIndex;
		private float _nearestDistSq;
		private readonly Dictionary<int, float> _maskPaintHits = new Dictionary<int, float>();
		private readonly List<int> _maskScratchList = new List<int>();
	}
}

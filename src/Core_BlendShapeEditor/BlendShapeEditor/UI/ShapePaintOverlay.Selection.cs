using System;
using System.Collections.Generic;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// Selection as the working region, split out of the main overlay file.
	/// The vertex selection made with the Mask tool is what brushes and the gizmo are limited to.
	public partial class ShapePaintOverlay
	{
		private void UpdateSelectionTools()
		{
			MeshToolRequest request = Window.PendingMeshRequest;
			Window.PendingMeshRequest = MeshToolRequest.None;

			if (!Window.IsEditMode || !_session.HasTarget)
			{
				Window.SelectedVertexCount = 0;
				return;
			}

			SyncRegion();
			switch (request)
			{
				case MeshToolRequest.InvertSelection:
					RecordSelectionEdit(InvertSelection);
					break;
				case MeshToolRequest.ClearSelection:
					RecordSelectionEdit(_session.ClearSelection);
					break;
			}
			SyncRegion();
			RefreshGizmoTarget();
			Window.SelectedVertexCount = _session.SelectedVertices.Count;
		}

		/// Runs a selection change as a single undo step.
		private void RecordSelectionEdit(Action edit)
		{
			var before = new HashSet<int>(_session.SelectedVertices);
			edit();
			PushSelectionUndo(before);
		}

		/// A Mask brush stroke changes the selection over many frames; it is one undo step from press to release.
		private void BeginSelectionStroke()
		{
			_strokeSelectionBefore = new HashSet<int>(_session.SelectedVertices);
		}

		private void EndSelectionStroke()
		{
			if (_strokeSelectionBefore == null)
				return;
			PushSelectionUndo(_strokeSelectionBefore);
			_strokeSelectionBefore = null;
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

		/// The gizmo is built from the selection, which the Mask brush, Invert, Clear and undo all change without
		/// going through the gizmo. Refreshing it once the selection settles keeps "select, then switch tool" working.
		private void RefreshGizmoTarget()
		{
			if (_isBrushing || _selectionKey == _gizmoSelectionKey || _session.Positions == null)
				return;
			UpdateGizmoTarget(_session.Positions);
		}

		/// Keeps the edit region equal to the selection. The selection is changed from many places, so this
		/// notices a change by its fingerprint rather than being told.
		private void SyncRegion()
		{
			EditRegion region = _session.Region;
			long key = SelectionKey();
			if (key == _selectionKey && region.Version == _regionVersion)
				return;

			_selectionKey = key;
			region.Rebuild(_session.SelectedVertices, TwinsOf);
			_regionVersion = region.Version;
			_wireColorsDirty = true;
		}

		private int[] TwinsOf(int vertex)
		{
			return _weldGroups.TryGetGroup(vertex, out int[] members) ? members : null;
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

		private void InvertSelection()
		{
			List<int> outside = _session.Region.Outside();
			_session.SelectedVertices.Clear();
			foreach (int vertex in outside)
				_session.SelectedVertices.Add(vertex);
		}

		/// The Mask brush: paints vertices into the selection, or out of it while Ctrl is held, and does the same on
		/// the mirrored side while symmetry is on. A vertex and its welded twins always go in and out together,
		/// whatever the weld toggle says.
		private void PaintSelection(Event e, Camera cam)
		{
			BrushResult result = _session.BrushSelect(cam.ScreenPointToRay(InputHelper.MousePosition));
			if (result == null || result.AffectedVertices.Count == 0)
				return;

			bool remove = e.control;
			SelectHits(result, remove);
			_brushAffectedVertices = result.AffectedVertices;

			BrushResult mirrored = _symmetryEnabled && _session.Space ? MirrorOf(result) : null;
			if (mirrored != null && mirrored.AffectedVertices.Count > 0)
				SelectHits(mirrored, remove);
			_brushMirrorAffectedVertices = mirrored?.AffectedVertices;
		}

		private BrushResult MirrorOf(BrushResult result)
		{
			Vector3 mirrorWorld = _mirrorPlane.ReflectPoint(result.HitPoint);
			Vector3 mirrorNormal = _mirrorPlane.ReflectVector(result.HitNormal);
			return _session.BrushSelectAtPoint(_session.Space.InverseTransformPoint(mirrorWorld), mirrorWorld, mirrorNormal);
		}

		private void SelectHits(BrushResult result, bool remove)
		{
			foreach (KeyValuePair<int, float> hit in result.AffectedVertices)
			{
				if (hit.Value <= 0f)
					continue;
				Select(hit.Key, remove);
				int[] twins = TwinsOf(hit.Key);
				if (twins == null)
					continue;
				foreach (int twin in twins)
					Select(twin, remove);
			}
		}

		private void Select(int vertex, bool remove)
		{
			if (remove)
				_session.SelectedVertices.Remove(vertex);
			else
				_session.SelectedVertices.Add(vertex);
		}

		/// Paints the base colours, then, while a brush is active, marks the selection the brushes are limited to.
		/// In Gizmo mode the base painting already shows the selection.
		private void RebuildWireColors(bool useSoftColors, bool useBrushColors, bool showWeldColor,
			HashSet<int> selectedVerts, HashSet<int> mirrorVerts)
		{
			PaintWireColors(useSoftColors, useBrushColors, showWeldColor, selectedVerts, mirrorVerts);

			EditRegion region = _session.Region;
			if (Window.OperationMode != ShapeEditorWindow.OpMode.Brush || !region.IsRestricted || _wireColors == null)
				return;
			Color32 selectedColor = BSE.WireColorSelected.Value;
			int count = Math.Min(_wireColors.Length, region.VertexCount);
			for (var i = 0; i < count; i++)
				if (region.Includes(i))
					_wireColors[i] = Color32.Lerp(_wireColors[i], selectedColor, RegionTintStrength);
		}

		/// Blended rather than replaced, so a brush's own highlight stays readable inside the selection.
		private const float RegionTintStrength = 0.6f;

		private long _selectionKey;
		private long _gizmoSelectionKey = -1;
		private HashSet<int> _strokeSelectionBefore;
		private int _regionVersion = -1;
	}
}

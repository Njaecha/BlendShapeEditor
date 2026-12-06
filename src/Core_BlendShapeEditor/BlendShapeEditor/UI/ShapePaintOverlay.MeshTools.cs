using System;
using System.Collections.Generic;
using BlendShapeEditor.Topology;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// Selection as the working region, and subdivision of the selected faces, split out of the main overlay file.
	/// The vertex selection made with the Mask tool is what brushes are limited to and what gets subdivided.
	public partial class ShapePaintOverlay
	{
		private void UpdateMeshTools()
		{
			MeshToolRequest request = Window.PendingMeshRequest;
			Window.PendingMeshRequest = MeshToolRequest.None;

			if (!Window.IsEditMode || !_session.HasTarget)
			{
				Window.MeshStatus.Reset();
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

			RefreshMeshStatus();
			if (request == MeshToolRequest.Subdivide && Window.MeshStatus.CanSubdivide)
				RunSubdivision();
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

		private void RefreshMeshStatus()
		{
			MeshToolsStatus status = Window.MeshStatus;
			int ceiling = TopologyLimits.VertexCeiling;
			status.UsedVertices = _session.VertexCount;
			status.VertexCeiling = ceiling;
			status.SelectedVertexCount = _session.SelectedVertices.Count;

			if (IsSubdivisionBlocked(out ITopologyOwner owner, out string blocker))
			{
				status.UnavailableReason = blocker;
				status.Availability = SubdivideAvailability.Unavailable;
				return;
			}
			status.UnavailableReason = null;

			float tolerance = SubdivisionWorkflow.ResolveWeldTolerance(owner, _session.Parts[0].Renderer, BSE.WeldRadius.Value);
			long key = PreviewKey(tolerance);
			bool inputsChanged = key != _previewKey;
			if (inputsChanged)
			{
				_previewKey = key;
				status.ConfirmPending = false;
				_previewFaces = _session.Region.IsRestricted
					? FaceSelector.FromVertices(_session.RestTriangles, _session.Region.Includes)
					: NoFaces;
				_previewMeasured = false;
			}
			status.SelectedFaceCount = _previewFaces.Length;
			if (_previewFaces.Length == 0)
			{
				status.Availability = SubdivideAvailability.NoSelection;
				return;
			}

			if (!_previewMeasured)
			{
				SubdivisionPreviewResult preview = SubdivisionPreview.Measure(_session.RestPositions, _session.RestTriangles,
					_previewFaces, Window.SubdivisionLevels, ceiling, tolerance);
				_previewWithinCeiling = preview.WithinCeiling;
				status.PreviewVertexCount = preview.VertexCount;
				_previewMeasured = true;
			}
			status.Availability = _previewWithinCeiling ? SubdivideAvailability.Ready : SubdivideAvailability.OverLimit;
		}

		/// Fingerprint of everything the preview depends on, so it is only recomputed when one of them changes.
		private long PreviewKey(float weldTolerance)
		{
			unchecked
			{
				return _selectionKey * 31L + Window.SubdivisionLevels * 7919L + (long)(weldTolerance * 1e7f);
			}
		}

		/// Whether something stands in the way of subdividing right now, with the reason to show if so.
		private bool IsSubdivisionBlocked(out ITopologyOwner owner, out string reason)
		{
			owner = null;
			reason = null;
			if (_session.Parts.Count != 1)
			{
				reason = i18n.SubdivideNeedsSingleRenderer;
				return true;
			}
			if (Window.ActiveDeformData?.EditingExistingShapeName != null)
			{
				reason = i18n.SubdivideShapeInProgress;
				return true;
			}
			if (_session.RestPositions == null || _session.RestTriangles == null)
			{
				reason = i18n.SubdivideMeshUnreadable;
				return true;
			}

			Renderer renderer = _session.Parts[0].Renderer;
			if (!TryGetTopologyOwner(renderer, out owner))
			{
				reason = i18n.SubdivideNeedsSingleRenderer;
				return true;
			}
			return !owner.CanSubdivide(renderer, out reason);
		}

		/// The owner of a renderer never changes while it is being edited, and this is asked every frame, so the
		/// lookup is remembered until the renderer or the owner goes away.
		private bool TryGetTopologyOwner(Renderer renderer, out ITopologyOwner owner)
		{
			owner = null;
			if (!renderer)
				return false;
			if (renderer == _ownerRenderer && _cachedOwner is UnityEngine.Object alive && alive)
			{
				owner = _cachedOwner;
				return true;
			}

			if (!renderer.TryGetOwningController(out UnityEngine.Object controller))
				return false;
			owner = controller as ITopologyOwner;
			_ownerRenderer = renderer;
			_cachedOwner = owner;
			return owner != null;
		}

		/// Leaves edit mode, changes the mesh, and re-enters, because the session caches the mesh's topology.
		private void RunSubdivision()
		{
			Renderer renderer = _session.Parts[0].Renderer;
			if (!TryGetTopologyOwner(renderer, out ITopologyOwner owner))
				return;

			FaceSelection faces = FaceSelection.Of(_previewFaces);
			float[] selectedFlags = SelectionFlags();
			DoExitEditMode();
			SubdivisionOutcome outcome = SubdivisionWorkflow.Subdivide(owner, renderer, faces, Window.SubdivisionLevels,
				BSE.WeldRadius.Value);

			OnRefreshRenderers?.Invoke();
			DoEnterEditMode();
			_previewKey = 0;
			RestoreSelection(outcome.Succeeded ? outcome.Result.ExpandScalars(selectedFlags) : selectedFlags);

			Window.MeshStatus.LastMessageIsError = !outcome.Succeeded;
			Window.MeshStatus.LastMessage = DescribeOutcome(outcome);
			if (outcome.Succeeded)
				BSE.Logger.LogInfo($"Subdivided '{renderer.name}': {outcome.ResultVertexCount} vertices.");
			else
				BSE.Logger.LogWarning($"Subdivision of '{renderer.name}' refused: {outcome.Message}");
		}

		private float[] SelectionFlags()
		{
			var flags = new float[_session.VertexCount];
			foreach (int vertex in _session.SelectedVertices)
				if (vertex >= 0 && vertex < flags.Length)
					flags[vertex] = 1f;
			return flags;
		}

		/// Keeps the user's selection across the re-entry. After a subdivision a new vertex is selected when both
		/// of the vertices it was created between were, so the selection covers the same region as before.
		private void RestoreSelection(float[] flags)
		{
			if (flags == null)
				return;
			for (var vertex = 0; vertex < flags.Length && vertex < _session.VertexCount; vertex++)
				if (flags[vertex] >= 1f)
					_session.SelectedVertices.Add(vertex);
		}

		private static string DescribeOutcome(SubdivisionOutcome outcome)
		{
			if (!outcome.Succeeded)
				return string.Format(i18n.SubdivideFailedFmt, outcome.Message);

			string message = string.Format(i18n.SubdivideDoneFmt, outcome.ResultVertexCount);
			if (outcome.ShapesMigrated > 0)
				message += " " + string.Format(i18n.SubdivideShapesMigratedFmt, outcome.ShapesMigrated);
			if (outcome.LayerStacksDropped > 0)
				message += " " + string.Format(i18n.SubdivideStacksDroppedFmt, outcome.LayerStacksDropped);
			return message;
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

		private static readonly int[] NoFaces = new int[0];

		private long _selectionKey;
		private long _gizmoSelectionKey = -1;
		private HashSet<int> _strokeSelectionBefore;
		private int _regionVersion = -1;
		private long _previewKey;
		private int[] _previewFaces = NoFaces;
		private bool _previewMeasured;
		private bool _previewWithinCeiling;
		private Renderer _ownerRenderer;
		private ITopologyOwner _cachedOwner;
	}
}

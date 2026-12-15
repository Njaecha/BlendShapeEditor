using System;
using System.Collections.Generic;
using UnityEngine;
using BlendShapeEditor.Api;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// What the vertex mask (frozen vertices) does outside its panel (MaskPanel), and the gizmo selection's undo.
	public partial class ShapePaintOverlay
	{
		/// The mask shows in the wireframe and the dots, and freezes part of the gizmo target; follow its changes.
		private void UpdateMaskState()
		{
			if (!Window.IsEditMode || !_session.HasTarget)
				return;
			VertexMask mask = _session.Mask;
			if (mask.Version != _maskVersion)
			{
				_maskVersion = mask.Version;
				_wireColorsDirty = true;
			}
			RefreshGizmoTarget();
		}

		#region Gizmo selection undo

		/// Runs a gizmo selection change as a single undo step.
		/// Gizmo mode: the select-linked key over the model adds (with Ctrl: removes) everything connected to the face
		/// under the cursor. The gizmo mirrors the selection itself, so no mirrored seed is needed.
		private bool ProcessGizmoLinkedKey(Event e, Camera cam)
		{
			if (!MeshSelection.IsSelectLinkedKey(e, out bool deselect))
				return false;
			e.Use();
			int face = _session.RaycastFace(cam.ScreenPointToRay(InputHelper.MousePosition), out _, out _);
			if (face < 0)
			{
				if (!deselect)
					SelectLinkedFromSelection();
				return true;
			}
			var linked = new HashSet<int>();
			MeshSelection.LinkedVerticesOfFaces(this, new[] { face }, linked);
			RecordSelectionEdit(() =>
			{
				if (deselect)
					_session.SelectedVertices.ExceptWith(linked);
				else
					_session.SelectedVertices.UnionWith(linked);
			});
			UpdateGizmoTarget(_session.Positions);
			return true;
		}

		/// Gizmo mode: adds everything linked to the selected vertices.
		internal void SelectLinkedFromSelection()
		{
			if (!_session.HasTarget || _session.SelectedVertices.Count == 0)
				return;
			var linked = new HashSet<int>();
			MeshSelection.LinkedVertices(this, _session.SelectedVertices, linked);
			RecordSelectionEdit(() => _session.SelectedVertices.UnionWith(linked));
			UpdateGizmoTarget(_session.Positions);
		}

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

		/// The vertex nearest `spacePoint` within Mirror Match Tolerance, or -1.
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
			_nearestIndex = -1;
			_nearestDistSq = float.MaxValue;
			_session.Grid.FindVerticesInRadius(spacePoint, BSE.MirrorMatchTolerance.Value, _nearestCallback);
			return _nearestIndex;
		}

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

		#endregion

		private long _gizmoSelectionKey = -1;
		private int _maskVersion = -1;
		private System.Action<int, float> _nearestCallback;
		private int _nearestIndex;
		private float _nearestDistSq;
	}
}

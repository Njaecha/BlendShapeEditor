using System;
using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Gizmos for panels (IEditContext.CreateGizmo / CreateVertexGizmo): each belongs to the panel that created it and is
	/// hovered, dragged and drawn here while that panel is open.
	public partial class ShapePaintOverlay
	{
		IGizmo IEditContext.CreateGizmo()
		{
			var gizmo = new PanelGizmo();
			GizmosOf(OwningPanel()).Add(gizmo);
			return gizmo;
		}

		IVertexGizmo IEditContext.CreateVertexGizmo(IVertexDisplacementTarget target)
		{
			if (target == null)
				throw new ArgumentNullException(nameof(target));
			var gizmo = new PanelVertexGizmo(target);
			GizmosOf(OwningPanel()).Add(gizmo);
			return gizmo;
		}

		private EditorPanel OwningPanel()
		{
			EditorPanel panel = _invokingPanel ?? _openPanel;
			if (panel == null)
				throw new InvalidOperationException("Gizmos can only be created from a panel's callbacks");
			return panel;
		}

		private List<PanelGizmoBase> GizmosOf(EditorPanel panel)
		{
			if (!_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos))
				_panelGizmos[panel] = gizmos = new List<PanelGizmoBase>();
			return gizmos;
		}

		/// Per frame while the panel is open: settings, targets, hover, and drags released over the window.
		private void UpdatePanelGizmos(EditorPanel panel)
		{
			if (!_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos) || gizmos.Count == 0)
				return;
			bool anyDragging = false;
			foreach (PanelGizmoBase gizmo in gizmos)
				anyDragging |= gizmo.IsDragging;
			bool blocked = ShapeEditorWindow.IsMouseOverUI || (Input != null && Input.IsCamControlNow) || !_camera;

			foreach (PanelGizmoBase gizmo in gizmos)
			{
				if (gizmo is PanelVertexGizmo vertexGizmo)
					SyncVertexGizmo(vertexGizmo);
				else if (gizmo is PanelGizmo plain)
					plain.Handle.SizeFactor = Window.GizmoSizeFactor;

				// Released over the window, where the viewport never sees the MouseUp. Update runs before OnGUI, so wait
				// one frame: on the release frame itself the MouseUp is still to come.
				if (gizmo.IsDragging && !UnityEngine.Input.GetMouseButton(0))
				{
					if (gizmo.ReleasePending)
						EndGizmoDrag(gizmo);
					gizmo.ReleasePending = true;
				}

				if (!gizmo.Visible || blocked || (anyDragging && !gizmo.IsDragging))
					gizmo.ClearHover();
				else
					gizmo.UpdateHover(this, InputHelper.MousePosition, _camera);
			}
		}

		/// The panel's gizmos get the mouse first. True when one of them took the event.
		private bool ProcessPanelGizmoEvent(EditorPanel panel, Event e, Camera cam)
		{
			if (e.button != 0 || !_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos) || gizmos.Count == 0)
				return false;
			Vector2 screen = GUIToScreenPos(e.mousePosition);
			foreach (PanelGizmoBase gizmo in gizmos)
			{
				if (!gizmo.IsDragging)
					continue;
				if (e.type == EventType.MouseDrag)
				{
					gizmo.UpdateDrag(this, screen, cam);
					e.Use();
					return true;
				}
				if (e.type == EventType.MouseUp)
				{
					EndGizmoDrag(gizmo);
					e.Use();
					return true;
				}
				return false;
			}
			if (e.type != EventType.MouseDown || e.alt || Input.IsCamControlNow)
				return false;
			foreach (PanelGizmoBase gizmo in gizmos)
			{
				if (!gizmo.Visible || !gizmo.IsHovered || !gizmo.BeginDrag(this, screen, cam))
					continue;
				gizmo.ReleasePending = false;
				Input?.SetCameraEnabled(false);
				e.Use();
				return true;
			}
			return false;
		}

		private void EndGizmoDrag(PanelGizmoBase gizmo)
		{
			gizmo.EndDrag();
			Input?.SetCameraEnabled(true);
		}

		private void RenderPanelGizmos(EditorPanel panel)
		{
			if (!_camera || !_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos))
				return;
			foreach (PanelGizmoBase gizmo in gizmos)
				if (gizmo.Visible)
					gizmo.Render(this, _camera);
		}

		private void EndPanelGizmoDrags(EditorPanel panel)
		{
			if (!_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos))
				return;
			foreach (PanelGizmoBase gizmo in gizmos)
			{
				if (gizmo.IsDragging)
					EndGizmoDrag(gizmo);
				gizmo.ClearHover();
			}
		}

		/// The session's vertices are about to go away: vertex gizmos forget theirs.
		private void ResetPanelGizmos(EditorPanel panel)
		{
			EndPanelGizmoDrags(panel);
			if (!_panelGizmos.TryGetValue(panel, out List<PanelGizmoBase> gizmos))
				return;
			foreach (PanelGizmoBase gizmo in gizmos)
				if (gizmo is PanelVertexGizmo vertexGizmo)
					vertexGizmo.SetVertices(null);
		}

		/// A vertex gizmo follows the window's gizmo settings and symmetry like the main one; its weights are rebuilt when
		/// its vertices or those settings change.
		private void SyncVertexGizmo(PanelVertexGizmo vertexGizmo)
		{
			TransformGizmo gizmo = vertexGizmo.Gizmo;
			gizmo.Session = _session;
			gizmo.Mirror = _mirrorPlane;
			gizmo.SymmetryEnabled = _symmetryEnabled;
			gizmo.SetObjectRoot(_gizmo != null ? _gizmoObjectRoot : null);
			gizmo.Mode = (GizmoMode)Window.GizmoModeIndex;
			gizmo.Space = (GizmoSpace)Window.GizmoSpaceIndex;
			gizmo.SoftSelectionEnabled = Window.GizmoSoftSelection;
			gizmo.SoftSelectionRadius = Window.GizmoSoftRadius;
			gizmo.SoftFalloff = Window.GizmoFalloff;
			gizmo.SoftHardness = Window.GizmoSoftHardness;
			gizmo.SoftMode = (SoftSelectMode)Window.SoftSelectModeIndex;
			gizmo.SizeFactor = Window.GizmoSizeFactor;
			Vector3[] positions = _session.Positions;
			if (positions == null || gizmo.IsDragging)
				return;

			int key = Window.GizmoSoftSelection.GetHashCode() * 31 + Window.GizmoSoftRadius.GetHashCode() * 17
			          + Window.SoftSelectModeIndex * 7 + (int)Window.GizmoFalloff * 3 + Window.GizmoSoftHardness.GetHashCode() * 13 + (_symmetryEnabled ? 1 : 0)
			          + (Window.WeldEnabled ? 2 : 0) + _mirrorPlane.GetState().GetHashCode();
			if (vertexGizmo.Dirty || key != vertexGizmo.SettingsKey)
			{
				vertexGizmo.Dirty = false;
				vertexGizmo.SettingsKey = key;
				RebuildVertexGizmoTarget(gizmo, vertexGizmo.Selected, positions);
			}
			else
			{
				gizmo.UpdateCentroid(positions);
			}
		}

		/// The same target set-up as the main gizmo: welded twins, mirror partners, soft weights.
		private void RebuildVertexGizmoTarget(TransformGizmo gizmo, HashSet<int> selected, Vector3[] positions)
		{
			var target = new HashSet<int>(selected);
			if (Window.WeldEnabled)
				foreach (int vertex in selected)
					if (_weldGroups.TryGetGroup(vertex, out int[] members))
						foreach (int member in members)
							target.Add(member);
			gizmo.SetTarget(target, positions, _session.Normals);
			if (_symmetryEnabled && gizmo.HasTarget && _session.Grid != null)
			{
				var mirrorIndices = new HashSet<int>();
				foreach (int vertex in target)
				{
					if ((uint)vertex >= (uint)positions.Length)
						continue;
					int partner = NearestVertex(_mirrorPlane.ReflectSpacePoint(_session.Space, positions[vertex]));
					if (partner >= 0 && !target.Contains(partner))
						mirrorIndices.Add(partner);
				}
				gizmo.SetMirrorTarget(mirrorIndices);
			}
			List<int>[] adjacency = _smoothTool?.Adjacency;
			if (gizmo.SoftSelectionEnabled && gizmo.HasTarget)
				gizmo.ComputeSoftWeights(positions, _session.Grid, adjacency);
			if (_symmetryEnabled && gizmo.HasMirrorTarget && gizmo.SoftSelectionEnabled)
				gizmo.ComputeMirrorSoftWeights(positions, _session.Grid, adjacency);
		}

		private readonly Dictionary<EditorPanel, List<PanelGizmoBase>> _panelGizmos = new Dictionary<EditorPanel, List<PanelGizmoBase>>();

		private abstract class PanelGizmoBase
		{
			public bool Visible { get; set; } = true;
			public bool ReleasePending;
			public abstract bool IsHovered { get; }
			public abstract bool IsDragging { get; }
			public abstract void ClearHover();
			public abstract void UpdateHover(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam);
			public abstract bool BeginDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam);
			public abstract void UpdateDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam);
			public abstract void EndDrag();
			public abstract void Render(ShapePaintOverlay overlay, Camera cam);
		}

		private sealed class PanelGizmo : PanelGizmoBase, IGizmo
		{
			public readonly GizmoHandle Handle = new GizmoHandle();

			public GizmoMode Mode
			{
				get => Handle.Mode;
				set => Handle.Mode = value;
			}

			public Vector3 Pivot
			{
				get => Handle.Pivot;
				set => Handle.Pivot = value;
			}

			public Quaternion Orientation
			{
				get => Handle.Orientation;
				set => Handle.Orientation = value;
			}

			public override bool IsHovered => Handle.HoveredAxis != GizmoEnums.None;
			public override bool IsDragging => Handle.IsDragging;
			public event Action DragStarted;
			public event Action<GizmoDragDelta> Dragged;
			public event Action DragEnded;

			public override void ClearHover() => Handle.ClearHover();

			public override void UpdateHover(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam) => Handle.UpdateHover(mouseScreen, cam);

			public override bool BeginDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam)
			{
				if (!Handle.BeginDrag(mouseScreen))
					return false;
				Raise(overlay, () => DragStarted?.Invoke());
				return true;
			}

			public override void UpdateDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam)
			{
				if (Handle.UpdateDrag(mouseScreen, cam, out GizmoDragDelta delta))
					Raise(overlay, () => Dragged?.Invoke(delta));
			}

			public override void EndDrag()
			{
				Handle.EndDrag();
				Raise(null, () => DragEnded?.Invoke());
			}

			public override void Render(ShapePaintOverlay overlay, Camera cam) => Handle.Render(cam);

			private static void Raise(ShapePaintOverlay overlay, Action call)
			{
				try
				{
					call();
				}
				catch (Exception ex)
				{
					BlendShapeEditorPlugin.Logger.LogError($"A panel's gizmo handler failed: {ex}");
				}
			}
		}

		private sealed class PanelVertexGizmo : PanelGizmoBase, IVertexGizmo
		{
			public PanelVertexGizmo(IVertexDisplacementTarget target)
			{
				Target = target;
			}

			public readonly TransformGizmo Gizmo = new TransformGizmo();
			public readonly IVertexDisplacementTarget Target;
			public readonly HashSet<int> Selected = new HashSet<int>();
			public bool Dirty = true;
			public int SettingsKey;

			public ICollection<int> Vertices => Selected;
			public override bool IsHovered => Gizmo.HoveredAxis != GizmoEnums.None;
			public override bool IsDragging => Gizmo.IsDragging;

			public void SetVertices(IEnumerable<int> vertices)
			{
				Selected.Clear();
				if (vertices != null)
					foreach (int vertex in vertices)
						Selected.Add(vertex);
				Dirty = true;
				if (Selected.Count == 0)
					Gizmo.SetTarget(null, null, null);
			}

			public override void ClearHover() => Gizmo.ClearHover();

			public override void UpdateHover(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam) =>
				Gizmo.UpdateHover(mouseScreen, cam, overlay._session.Space);

			public override bool BeginDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam) =>
				overlay._session.Positions != null && Gizmo.BeginDrag(mouseScreen, cam, overlay._session.Space, Target, overlay._session.Positions);

			public override void UpdateDrag(ShapePaintOverlay overlay, Vector2 mouseScreen, Camera cam) =>
				Gizmo.UpdateDrag(mouseScreen, cam, overlay._session.Space, overlay._session.Positions);

			public override void EndDrag() => Gizmo.EndDrag();

			public override void Render(ShapePaintOverlay overlay, Camera cam)
			{
				Gizmo.Render(cam, overlay._session.Space);
				Gizmo.RenderSoftRadius(cam, overlay._session.Space);
			}
		}
	}
}

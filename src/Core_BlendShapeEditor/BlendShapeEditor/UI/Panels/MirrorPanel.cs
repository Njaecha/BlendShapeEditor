using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// Configuring the mirror plane, as a panel: a translate/rotate gizmo on the plane (a panel gizmo), snapping to the
	/// object root or a renderer, centring between two picked vertices, and reset. Built in: it uses the editor's own
	/// plane and undo directly. The plane itself applies to symmetry whether this panel is open or not.
	internal sealed class MirrorPanel : EditorPanel
	{
		public MirrorPanel(ShapePaintOverlay overlay)
		{
			_overlay = overlay;
		}

		public override string Label => i18n.MirrorConfigure;
		public override string Header => i18n.MirrorPlaneHeader;
		public override string Tooltip => i18n.MirrorConfigureTooltip;
		public override Color Tint => BSE.MirrorConfigColor.Value;
		public override bool FillsHeight => true;

		public override string ToggleLabel(IEditContext context) => IsOpen ? i18n.MirrorConfigureClose : i18n.MirrorConfigure;

		/// Hidden (null reason) while symmetry is off: it only configures symmetry.
		public override bool IsAvailable(IEditContext context, out string reason)
		{
			reason = null;
			return _overlay.Window != null && _overlay.Window.MirrorEnabled;
		}

		public override void OnSessionStarted(IEditContext context)
		{
			if (_handle == null)
			{
				_handle = context.CreateGizmo();
				_handle.DragStarted += OnPlaneDragStarted;
				_handle.Dragged += OnPlaneDragged;
				_handle.DragEnded += OnPlaneDragEnded;
			}
			_snapTargets.Clear();
			var names = new List<string>();
			if (_overlay.ObjectRoot)
			{
				_snapTargets.Add(_overlay.ObjectRoot);
				names.Add(i18n.MirrorObjectRoot);
			}
			foreach (EditPart part in context.Parts)
			{
				_snapTargets.Add(part.Transform);
				names.Add(part.Renderer ? part.Renderer.name : "?");
			}
			_snapNames = names.ToArray();
			StopPicking(context);
		}

		public override void OnClosed(IEditContext context)
		{
			StopPicking(context);
		}

		public override void OnUpdate(IEditContext context)
		{
			// a session that failed half way never told the panels it started
			if (_handle == null)
				return;
			MirrorPlane plane = _overlay.MirrorPlaneState;
			if (_pendingSnapAxis >= 0)
			{
				int axis = _pendingSnapAxis;
				_pendingSnapAxis = -1;
				if (context.Space && _pendingSnapIndex >= 0 && _pendingSnapIndex < _snapTargets.Count && _snapTargets[_pendingSnapIndex])
				{
					MirrorPlane.State before = plane.GetState();
					plane.SnapToTransform(context.Space, _snapTargets[_pendingSnapIndex], axis);
					_overlay.CenterMirrorPlaneOrigin();
					_overlay.MarkMirrorPlaneChanged();
					_overlay.PushMirrorPlaneUndo(before);
				}
			}
			if (_pendingReset)
			{
				_pendingReset = false;
				MirrorPlane.State before = plane.GetState();
				_overlay.ResetMirrorPlane();
				_overlay.PushMirrorPlaneUndo(before);
			}
			if (_pendingPickConfirm)
			{
				_pendingPickConfirm = false;
				if (TryGetPickPoints(context, out Vector3 a, out Vector3 b))
				{
					MirrorPlane.State before = plane.GetState();
					plane.SetFromPoints(context.Space, a, b, context.Space.up);
					_overlay.MarkMirrorPlaneChanged();
					_overlay.PushMirrorPlaneUndo(before);
				}
				StopPicking(context);
			}

			// Released over the window, where the viewport never sees the MouseUp: wait one frame (Update runs before OnGUI).
			if (_pickPressed && !UnityEngine.Input.GetMouseButton(0))
			{
				if (_pickReleasePending)
				{
					_pickPressed = false;
					context.SetCameraEnabled(true);
				}
				_pickReleasePending = true;
			}

			// The plane gizmo is hidden (and inert) while picking vertices for the plane
			_handle.Visible = !_picking;
			_handle.Mode = _gizmoMode == 1 ? GizmoMode.Rotate : GizmoMode.Translate;
			if (!_handle.IsDragging)
			{
				_handle.Pivot = plane.OriginWorld;
				_handle.Orientation = plane.RotationWorld;
			}
		}

		/// While picking, clicks on a hovered vertex add it to the pick (or remove it if already picked); a third pick
		/// replaces the oldest. Outside of picking the plane gizmo takes the mouse.
		public override void OnViewportEvent(IEditContext context, Event e, Camera camera)
		{
			if (!_picking || e.button != 0 || e.alt)
				return;
			if (e.type == EventType.MouseDown && context.HoverVertex >= 0 && !context.IsCameraControlActive)
			{
				_pickPressed = true;
				_pickReleasePending = false;
				context.SetCameraEnabled(false);
				e.Use();
			}
			else if (e.type == EventType.MouseUp && _pickPressed)
			{
				_pickPressed = false;
				context.SetCameraEnabled(true);
				int vertex = context.HoverVertex;
				if (vertex >= 0 && !_picks.Remove(vertex))
				{
					_picks.Add(vertex);
					if (_picks.Count > 2)
						_picks.RemoveAt(0);
				}
				e.Use();
			}
		}

		public override void OnRender(IEditContext context)
		{
			context.DrawVertexDots(_picking ? _picks : null);
			Transform space = context.Space;
			if (!space)
				return;
			Bounds bounds = _overlay.MeshBoundsLocal;
			Vector3 center = space.TransformPoint(bounds.center);
			float halfSize = space.TransformVector(bounds.extents).magnitude;
			// A complete pick previews the plane it would create instead of the current one
			if (_picking && TryGetPickPoints(context, out Vector3 a, out Vector3 b))
			{
				_previewPlane.SetFromPoints(space, a, b, space.up);
				_visual.Plane = _previewPlane;
				_visual.RenderSegment(a, b);
			}
			else
			{
				_visual.Plane = _overlay.MirrorPlaneState;
			}
			_visual.RenderPlane(center, halfSize);
		}

		public override void DrawPanel(IEditContext context)
		{
			ShapeEditorWindow window = _overlay.Window;
			if (Event.current.type == EventType.Layout)
				_layoutPicking = _picking;

			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(i18n.MirrorGizmoLabel, i18n.MirrorGizmoTooltip));
			GUILayout.FlexibleSpace();
			if (window.Hotkey(BSE.KeyGizmoTranslate) || GUILayout.Toggle(_gizmoMode == 0, new GUIContent(string.Format(i18n.TranslateLabelFmt, BSE.KeyGizmoTranslate.S()), i18n.MirrorGizmoTooltip), "Button"))
				_gizmoMode = 0;
			if (window.Hotkey(BSE.KeyGizmoRotate) || GUILayout.Toggle(_gizmoMode == 1, new GUIContent(string.Format(i18n.RotateLabelFmt, BSE.KeyGizmoRotate.S()), i18n.MirrorGizmoTooltip), "Button"))
				_gizmoMode = 1;
			GUILayout.EndHorizontal();
			GUILayout.Space(5f);

			GUILayout.Label(new GUIContent(i18n.MirrorCenterLabel, i18n.MirrorCenterTooltip));
			if (!_layoutPicking)
			{
				if (GUILayout.Button(new GUIContent(i18n.MirrorPickStart, i18n.MirrorPickStartTooltip)))
					StartPicking(context);
			}
			else
			{
				GUILayout.Label(string.Format(i18n.MirrorPickCountFmt, _picks.Count));
				GUILayout.BeginHorizontal();
				bool prevEnabled = GUI.enabled;
				GUI.enabled = prevEnabled && TryGetPickPoints(context, out _, out _);
				if (GUILayout.Button(i18n.MirrorPickConfirm))
					_pendingPickConfirm = true;
				GUI.enabled = prevEnabled;
				if (GUILayout.Button(i18n.MirrorPickCancel))
					StopPicking(context);
				GUILayout.EndHorizontal();
			}
			GUILayout.Space(5f);

			int count = _snapNames?.Length ?? 0;
			if (count > 0)
			{
				// Axis is a sticky choice; clicking a transform in the list snaps the plane to it on that axis
				GUILayout.BeginHorizontal();
				GUILayout.Label(new GUIContent(i18n.MirrorSnapLabel, i18n.MirrorSnapTooltip));
				GUILayout.FlexibleSpace();
				if (GUILayout.Toggle(_snapAxis == 0, new GUIContent("X", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					_snapAxis = 0;
				if (GUILayout.Toggle(_snapAxis == 1, new GUIContent("Y", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					_snapAxis = 1;
				if (GUILayout.Toggle(_snapAxis == 2, new GUIContent("Z", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					_snapAxis = 2;
				GUILayout.EndHorizontal();
				// No MinHeight on the scroll view: IMGUI turns any min/max height option into a max height, which
				// disables stretching. A zero-width 50px strut beside it provides the minimum instead.
				GUILayout.BeginHorizontal(ShapeEditorWindow.FlexibleExpandHeight);
				GUILayoutUtility.GetRect(0f, 50f, GUILayout.Width(0f));
				_snapScroll = GUILayout.BeginScrollView(_snapScroll, "Box", ShapeEditorWindow.FlexibleExpandHeight);
				for (var i = 0; i < count; i++)
				{
					if (GUILayout.Button(new GUIContent(_snapNames[i], i18n.MirrorSnapTooltip)))
					{
						_pendingSnapIndex = i;
						_pendingSnapAxis = _snapAxis;
					}
				}
				GUILayout.EndScrollView();
				GUILayout.EndHorizontal();
			}
			else
			{
				GUILayout.FlexibleSpace();
			}

			if (GUILayout.Button(new GUIContent(i18n.MirrorReset, i18n.MirrorResetTooltip)))
				_pendingReset = true;
		}

		#region Plane gizmo

		private void OnPlaneDragStarted()
		{
			MirrorPlane plane = _overlay.MirrorPlaneState;
			_dragStart = plane.GetState();
			_dragAnchor = _overlay.Session.Space;
			_dragStartOrigin = plane.OriginWorld;
			_dragStartRotation = plane.RotationWorld;
		}

		private void OnPlaneDragged(GizmoDragDelta drag)
		{
			MirrorPlane plane = _overlay.MirrorPlaneState;
			if (_handle.Mode == GizmoMode.Rotate)
			{
				// Rotating about one of the plane's own axes leaves that axis fixed, so the live axes the handle reads
				// stay consistent through the drag.
				Quaternion rotation = Quaternion.AngleAxis(drag.Angle, drag.RotationAxis) * _dragStartRotation;
				plane.SetFromWorld(_dragAnchor, _dragStartOrigin, rotation);
			}
			else
			{
				plane.SetFromWorld(_dragAnchor, _dragStartOrigin + drag.Translation, _dragStartRotation);
			}
			// the handle follows the plane while it is dragged
			_handle.Pivot = plane.OriginWorld;
			_handle.Orientation = plane.RotationWorld;
		}

		/// Mirror targets are refreshed once at the end instead of on every drag frame.
		private void OnPlaneDragEnded()
		{
			_overlay.MarkMirrorPlaneChanged();
			_overlay.PushMirrorPlaneUndo(_dragStart);
		}

		#endregion

		#region Picking

		/// Starts "centre between two vertices", prefilled from a gizmo selection of exactly two vertices.
		private void StartPicking(IEditContext context)
		{
			_picking = true;
			_picks.Clear();
			HashSet<int> selected = _overlay.Session.SelectedVertices;
			if (_overlay.Window.OperationMode == ShapeEditorWindow.OpMode.Gizmo && selected.Count == 2)
				_picks.AddRange(selected);
		}

		private void StopPicking(IEditContext context)
		{
			_picking = false;
			_picks.Clear();
			if (!_pickPressed)
				return;
			_pickPressed = false;
			context.SetCameraEnabled(true);
		}

		/// World positions of the two picked vertices; false unless exactly two are picked and they are further apart
		/// than the weld radius (welded copies of one vertex define no direction).
		private bool TryGetPickPoints(IEditContext context, out Vector3 aWorld, out Vector3 bWorld)
		{
			aWorld = bWorld = Vector3.zero;
			Vector3[] positions = context.Positions;
			Transform space = context.Space;
			if (_picks.Count != 2 || positions == null || !space)
				return false;
			int a = _picks[0];
			int b = _picks[1];
			if ((uint)a >= (uint)positions.Length || (uint)b >= (uint)positions.Length)
				return false;
			if (Vector3.Distance(positions[a], positions[b]) <= context.WeldRadius)
				return false;
			aWorld = space.TransformPoint(positions[a]);
			bWorld = space.TransformPoint(positions[b]);
			return true;
		}

		#endregion

		private readonly ShapePaintOverlay _overlay;
		private readonly MirrorPlaneVisual _visual = new MirrorPlaneVisual();
		private readonly MirrorPlane _previewPlane = new MirrorPlane();
		private readonly List<Transform> _snapTargets = new List<Transform>();
		private readonly List<int> _picks = new List<int>();
		private IGizmo _handle;
		private string[] _snapNames;
		private Vector2 _snapScroll;
		private int _gizmoMode;
		private int _snapAxis;
		private int _pendingSnapAxis = -1;
		private int _pendingSnapIndex;
		private bool _pendingReset;
		private bool _pendingPickConfirm;
		private bool _picking;
		private bool _layoutPicking;
		private bool _pickPressed;
		private bool _pickReleasePending;
		private MirrorPlane.State _dragStart;
		private Transform _dragAnchor;
		private Vector3 _dragStartOrigin;
		private Quaternion _dragStartRotation;
	}
}

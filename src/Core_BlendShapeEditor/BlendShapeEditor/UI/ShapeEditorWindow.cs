using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using JetBrains.Annotations;
using KKAPI.Utilities;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	public class ShapeEditorWindow
	{
		public static bool IsMouseOverUI { get; private set; }
		public bool ShowMeshHighlight { get; set; }
		public bool MatEditFilter { get; set; }
		public OpMode OperationMode { get; set; }
		public BrushToolType SelectedBrushTool { get; set; }
		public float BrushRadius { get; set; }
		public float BrushStrength { get; set; }
		public FalloffMode BrushFalloff { get; set; }
		/// Brushes only reach the mesh surface under the cursor instead of everything inside their sphere.
		public bool BrushSurfaceMode { get; set; }
		public bool MirrorEnabled { get; set; }
		/// While true, the layer list is replaced by the mirror plane controls and brush/gizmo input is suspended.
		public bool MirrorConfiguring { get; set; }
		public string[] MirrorSnapTargetNames { get; set; }
		public int MirrorSnapTargetIndex { get; set; }
		public int MirrorSnapAxis { get; set; }
		public int DeferMirrorSnapAxis { get; set; } = -1;
		public bool DeferMirrorReset { get; set; }
		/// Plane gizmo mode while configuring: 0 = translate, 1 = rotate.
		public int MirrorGizmoModeIndex { get; set; }
		/// "Center between two vertices": clicks in the viewport pick vertices until confirmed or cancelled.
		public bool MirrorPicking { get; set; }
		public int MirrorPickCount { get; set; }
		public bool MirrorPickValid { get; set; }
		public bool DeferMirrorPickConfirm { get; set; }
		/// While true, the layer list is replaced by the mask controls and brush/gizmo input builds the mask instead.
		public bool MaskConfiguring { get; set; }
		/// How the mask is built while configuring: 0 = paint with the brush, 1 = select vertices.
		public int MaskToolIndex { get; set; }
		public float MaskStrength { get; set; } = 1f;
		/// Share of the brush radius that paints the mask at full strength; the falloff only covers the rest.
		public float MaskHardness { get; set; } = 0.5f;
		/// Number of masked vertices, written by the overlay.
		public int MaskedVertexCount { get; set; }
		public int GizmoModeIndex { get; set; }
		/// Selection-only state: the gizmo is neither drawn nor hit-tested. Toggled by re-picking the active mode.
		public bool GizmoHidden { get; set; }
		public int GizmoSpaceIndex { get; set; }
		public bool GizmoSoftSelection { get; set; }
		public int SoftSelectModeIndex { get; set; }
		public float GizmoSoftRadius { get; set; }
		public float GizmoSizeFactor { get; set; }
		public FalloffMode GizmoFalloff { get; set; }
		public bool DeferSkinningDiagnostic { get; set; }
		public WireframeDisplayType WireframeDisplayMode { get; set; } = WireframeDisplayType.BackfaceCulling;
		public VertexDisplayType VertexDisplayMode { get; set; } = VertexDisplayType.BackfaceCulling;
		public bool OverlayHide { get; set; } = false;
		public bool WeldEnabled { get; set; }
		public bool DeferRebuildWeldGroups { get; set; }
		public bool IsEditMode { get; private set; }
		/// Renderer whose button in the renderer list is under the mouse, for the mesh highlight.
		public Renderer HoveredRenderer { get; private set; }
		public float PreviewWeight { get; set; } = 1f;

		/// When editing an existing shape, keeps PreviewWeight synced to the shape's live weight.
		public bool SyncPreviewWithLiveWeight { get; set; } = true;

		public ShapeEditorWindow(int windowId, Rect initialRect)
		{
			_windowId = windowId;
			_windowRect = initialRect;
			BrushRadius = BSE.DefaultBrushRadius.Value;
			BrushStrength = BSE.DefaultBrushStrength.Value;
			GizmoSoftRadius = 0.1f;
			GizmoSizeFactor = 0.10f;
		}

		public bool Visible { get; set; }

		public void Toggle()
		{
			Visible = !Visible;
		}

		public void SetEditMode(bool active)
		{
			IsEditMode = active;
		}

		public void DrawGUI()
		{
			if (!Visible)
				return;
			
			EnsureWindowStyle();
			_windowRect = GUILayout.Window(_windowId, _windowRect, DrawWindow, string.Format(i18n.WindowTitleFmt, BSE.Version), _windowStyle, GUILayout.MinWidth(400f));

			if (_showHelp)
			{
				_helpWindowRect = new Rect(_windowRect.xMax, _windowRect.y, 500f, _windowRect.height);
				_helpWindowRect = GUI.Window(_windowId + 1, _helpWindowRect, DrawHelpWindow, i18n.HelpWindowTitle, _windowStyle);
			}

			Vector2 screenMouse = new Vector2(Input.mousePosition.x, (float)Screen.height - Input.mousePosition.y);
			IsMouseOverUI = _windowRect.Contains(screenMouse) || (_showHelp && _helpWindowRect.Contains(screenMouse)) || GUIUtility.hotControl != 0;
			if (_showHelp)
				IMGUIUtils.EatInputInRect(_helpWindowRect);
		}

		private void DrawWindow(int id)
		{
			GUILayout.BeginVertical();
			if (GUI.Button(new Rect(new Vector2(_windowRect.width-25, 5), new Vector2(20, 20)),"?"))
				_showHelp = !_showHelp;
			
			Color guic = GUI.color;
			if (MaterialEditorBridge.BridgeAvailable) // only show ME-connect toggle if bridge is available
			{
				if (MatEditFilter) GUI.color = Color.magenta;
				bool prevMef = MatEditFilter;
				MatEditFilter = GUI.Toggle(new Rect(5,2,110,20),MatEditFilter, new GUIContent(i18n.MaterialEditorFilter, i18n.MaterialEditorFilterTooltip));
				if (prevMef != MatEditFilter)
				{
					DeferRefreshRenderers = true;
				}
				GUI.color = guic;
			}
			
			GUILayout.Space(5f);

			DrawShapeTab();

			GUILayout.EndVertical();
			
			IMGUIUtils.DrawTooltip(_windowRect, 200);
			_windowRect = IMGUIUtils.DragResizeEatWindow(id,  _windowRect);
		}

		private void DrawHelpWindow(int id)
		{
			if (_helpLabelStyle == null)
				_helpLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };

			_helpScroll = GUILayout.BeginScrollView(_helpScroll);
			Color guic = GUI.color;
			GUI.color = Color.red;
			GUILayout.Label(i18n.HelpWarning, "Box");
			GUI.color = guic;
			GUILayout.Label(i18n.HelpRenderersHeader, "Box");
			GUILayout.Label(i18n.HelpRenderers, _helpLabelStyle);
			if (IsEditMode)
			{
				if (OperationMode == OpMode.Brush)
				{
					GUILayout.Label(i18n.HelpBrushToolsHeader, "Box");
					GUILayout.Label(string.Format(i18n.HelpBrushTools, BSE.KeyBrushMove.S(), BSE.KeyBrushSmooth.S(), BSE.KeyBrushInflate.S()), _helpLabelStyle);
					GUILayout.Label(i18n.HelpBrushParamsHeader, "Box");
					GUILayout.Label(i18n.HelpBrushParams, _helpLabelStyle);
				}
				else
				{
					GUILayout.Label(i18n.HelpGizmoSelectionHeader, "Box");
					GUILayout.Label(i18n.HelpGizmoSelection, _helpLabelStyle);
					GUILayout.Label(i18n.HelpGizmoToolsHeader, "Box");
					GUILayout.Label(string.Format(i18n.HelpGizmoTools, BSE.KeyGizmoTranslate.S(), BSE.KeyGizmoRotate.S(), BSE.KeyGizmoScale.S()), _helpLabelStyle);
					GUILayout.Label(string.Format(i18n.HelpGizmoSpaceHeader, BSE.KeyGizmoCycleGizmoSpace.S()), "Box");
					GUILayout.Label(i18n.HelpGizmoSpace, _helpLabelStyle);
					GUILayout.Label(string.Format(i18n.HelpGizmoSoftSelectionHeader, BSE.KeyGizmoSoftSelection.S()), "Box");
					GUILayout.Label(string.Format(i18n.HelpGizmoSoftSelection, BSE.KeyGizmoCycleSoftMode.S()), _helpLabelStyle);
				}
			}
			GUILayout.Label(string.Format(i18n.HelpMirrorHeader, BSE.KeyMirror.S()), "Box");
			GUILayout.Label(i18n.HelpMirror, _helpLabelStyle);
			GUILayout.Label(i18n.HelpMaskHeader, "Box");
			GUILayout.Label(i18n.HelpMask, _helpLabelStyle);
			GUILayout.Label(i18n.HelpLayersHeader, "Box");
			GUILayout.Label(string.Format(i18n.HelpLayers, BSE.KeyLayerNew.S(), BSE.KeyLayerRemove.S(), BSE.KeyLayerNext.S(), BSE.KeyLayerPrevious.S(), BSE.KeyLayerDown.S(), BSE.KeyLayerUp.S(), BSE.KeyLayerOpacityDown.S(), BSE.KeyLayerOpacityUp.S()), _helpLabelStyle);
			GUILayout.Label(i18n.HelpBakeHeader, "Box");
			GUILayout.Label(i18n.HelpBake, _helpLabelStyle);
			GUILayout.Label(i18n.HelpAdditionalHeader, "Box");
			GUILayout.Label(string.Format(i18n.HelpAdditional, BSE.KeyUndo.S(), BSE.KeyRedo.S()), _helpLabelStyle);
			GUILayout.EndScrollView();
		}

		private void DrawShapeTab()
		{
			CaptureLayoutState();
			DeformData activeDeformData = ActiveDeformData;
			DrawRendererSelection();
			GUILayout.Space(5f);
			Color guic = GUI.color;

			if (!IsEditMode)
			{
				if (SelectedRendererIndex == -1) GUI.enabled = false;
				GUI.color = _editButtonColor;
				if (GUILayout.Button(i18n.EnterEditMode))
					DeferEnterEditMode = true;
				GUI.color = guic;
				GUI.enabled = true;

				DrawEditExistingShapeControls();
				return;
			}

			GUI.color = Color.yellow;
			if (GUILayout.Button(i18n.ExitEditMode))
				DeferExitEditMode = true;
			GUI.color = guic;
			DrawCullingToggles();
			GUILayout.Space(5f);

			if (activeDeformData == null || !activeDeformData.HasLayers)
			{
				GUI.color = Color.yellow;
				GUILayout.Label(i18n.NoLayerWarning);
				GUI.color = guic;
				MirrorConfiguring = false;
				MaskConfiguring = false;
				DrawLayerPanel(activeDeformData);
				GUILayout.FlexibleSpace();
				DrawPreviewSlider();
				return;
			}

			GUILayout.BeginHorizontal();
			if (Hotkey(BSE.KeyMode))
			{
				OperationMode = OperationMode == OpMode.Brush ? OpMode.Gizmo : OpMode.Brush;
				DeferUpdateWireColors = true;
			}
			if (GUILayout.Toggle(OperationMode == OpMode.Brush, i18n.BrushMode, "Button"))
			{
				OperationMode = OpMode.Brush;
				DeferUpdateWireColors = true;
			}
			GUILayout.Label($"[{BSE.KeyMode.S()}]", _labelTextCenterStyle, GUILayout.Width(30));
			if (GUILayout.Toggle(OperationMode == OpMode.Gizmo, i18n.GizmoMode, "Button"))
			{
				OperationMode = OpMode.Gizmo;
				DeferUpdateWireColors = true;
			}
			GUILayout.EndHorizontal();
			GUILayout.Space(3f);

			if (_layoutMode == OpMode.Brush)
				DrawBrushControls();
			else
				DrawGizmoControls();

			DrawWeldControls();
			DrawMirrorControls();
			DrawMaskControls();
			if (MirrorConfiguring)
				DrawMirrorConfigPanel();
			else if (MaskConfiguring)
				DrawMaskConfigPanel();
			else
				DrawLayerPanel(activeDeformData);
			GUILayout.Space(5f);
			// The mirror panel's list stretches with FlexibleSpace weight itself (see FlexibleExpandHeight), so it
			// takes exactly the space this FlexibleSpace would take in layer mode.
			if (!MirrorConfiguring)
				GUILayout.FlexibleSpace();
			DrawPreviewSlider();
			DrawBakeControls();
		}

		private void DrawPreviewSlider()
		{
			bool hasLayers = ActiveDeformData != null && ActiveDeformData.HasLayers;
			if (!hasLayers) return;
			bool isEditingExisting = ActiveDeformData.EditingExistingShapeName != null;

			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(string.Format(i18n.PreviewWeightFmt, PreviewWeight.ToString("F2")), i18n.PreviewWeightTooltip), GUILayout.ExpandWidth(false));
			bool prevEnabled = GUI.enabled;
			if (isEditingExisting && SyncPreviewWithLiveWeight)
				GUI.enabled = false;
			PreviewWeight = GUILayout.HorizontalSlider(PreviewWeight, 0f, 1f, slider: _layerSliderStyle, GUI.skin.horizontalSliderThumb, GUILayout.ExpandWidth(true));
			GUI.enabled = prevEnabled;
			if (isEditingExisting)
			{
				SyncPreviewWithLiveWeight = GUILayout.Toggle(SyncPreviewWithLiveWeight,
					new GUIContent(i18n.SyncPreviewLabel, i18n.SyncPreviewTooltip), GUI.skin.button, GUILayout.ExpandWidth(false));
			}
			GUILayout.EndHorizontal();

		}

		private void DrawEditExistingShapeControls()
		{
			List<string> shapeNames = GetSelectedShapeNames();
			int shapeCount = shapeNames.Count;
			if (shapeCount == 0)
				return;
			
			GUILayout.BeginHorizontal();
			string toggleLabel = _showExistingShapeList ? i18n.CollapseExistingShapeList : i18n.ExpandExistingShapeList;
			if (GUILayout.Button(new GUIContent(toggleLabel, i18n.EditExistingShapeTooltip), _showExistingShapeList ? GUILayout.ExpandWidth(false) : GUILayout.ExpandWidth(true)))
				_showExistingShapeList = !_showExistingShapeList;

			if (_showExistingShapeList)
			{
				_existingShapeFilter = GUILayout.TextField(_existingShapeFilter, GUILayout.ExpandWidth(true));
				bool hasSelection = !string.IsNullOrEmpty(_selectedExistingShapeName);
				bool prevEnabled = GUI.enabled;
				if (!hasSelection) GUI.enabled = false;
				Color guic = GUI.color;
				GUI.color = _editButtonColor;
				if (GUILayout.Button(i18n.EditExistingShapeButton, GUILayout.Width(50f)))
					DeferEditExistingShapeName = _selectedExistingShapeName;
				GUI.color = guic;
				GUI.enabled = prevEnabled;
			}
			GUILayout.EndHorizontal();

			if (!_showExistingShapeList)
				return;

			bool filtering = !string.IsNullOrEmpty(_existingShapeFilter);
			_existingShapeScroll = GUILayout.BeginScrollView(_existingShapeScroll, "Box", GUILayout.Height(100f));
			for (var i = 0; i < shapeCount; i++)
			{
				string shapeName = shapeNames[i];
				if (filtering && shapeName.IndexOf(_existingShapeFilter, StringComparison.OrdinalIgnoreCase) < 0)
					continue;
				Color guic = GUI.color;
				if (_selectedExistingShapeName == shapeName) GUI.color = Color.cyan;
				if (GUILayout.Toggle(_selectedExistingShapeName == shapeName, shapeName, "Button"))
					_selectedExistingShapeName = shapeName;
				GUI.color = guic;
			}
			GUILayout.EndScrollView();
		}

		private void DrawBakeControls()
		{
			bool isUpdatingExisting = ActiveDeformData?.EditingExistingShapeName != null;
			Color guic = GUI.color;
			GUILayout.Label(i18n.BakeHeader, "Box");
			if (isUpdatingExisting)
			{
				GUILayout.Label($"{i18n.BakeNameLabel} {ActiveDeformData.EditingExistingShapeName}");
				BakeCalcNormals = GUILayout.Toggle(BakeCalcNormals,
					new GUIContent(BakeCalcNormals ? i18n.BakeCalcNormalsOnFmt : i18n.BakeCalcNormalsOffFmt,
						i18n.BakeCalcNormalsTooltip),
					GUI.skin.button);
			}
			else
			{
				GUILayout.BeginHorizontal();
				BakeSeparate = GUILayout.Toggle(BakeSeparate, 
					new GUIContent(BakeSeparate ? i18n.BakeSeparateLabelOnFmt : i18n.BakeSeparateLabelOffFmt, 
						i18n.BakeSeparateTooltip), 
					GUI.skin.button);
				BakeCalcNormals = GUILayout.Toggle(BakeCalcNormals,
					new GUIContent(BakeCalcNormals ? i18n.BakeCalcNormalsOnFmt : i18n.BakeCalcNormalsOffFmt,
						i18n.BakeCalcNormalsTooltip),
					GUI.skin.button);
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				GUILayout.Label(BakeSeparate ? i18n.BakePrefixLabel : i18n.BakeNameLabel, GUILayout.Width(55f));
				var prevNameInput = _bakeNameInput;
				_bakeNameInput = GUILayout.TextField(_bakeNameInput);
				if (prevNameInput != _bakeNameInput)
				{
					BakeShapeName = _bakeNameInput;
					DeferCheckNameAvailability = true;
				}
				GUILayout.EndHorizontal();
			}
			
			bool hasLayers = ActiveDeformData != null && ActiveDeformData.HasLayers;
			bool prev = GUI.enabled;
			if (!hasLayers || !IsEditMode)
				GUI.enabled = false;
			if (!isUpdatingExisting && BakeNamingIssues != null)
			{
				GUI.color = Color.yellow;
				GUILayout.Label(i18n.BakeNameConflictWarning);
				GUILayout.Label(BakeNamingIssues);
			}
			else
			{
				GUI.color = _editButtonColor;
				if (GUILayout.Button(isUpdatingExisting ? i18n.UpdateButton : i18n.BakeButton))
				{
					if (!isUpdatingExisting) BakeShapeName = _bakeNameInput;
					DeferBake = true;
				}
			}

			GUI.color = guic;
			GUI.enabled = prev;
		}

		private void DrawBrushControls()
		{
			// Brush hotkeys are skipped while configuring the mirror: they share keys with the plane gizmo's
			// Translate/Rotate, and the first Hotkey() check to see a press consumes it.
			if (!_showAdvancedBrushes)
			{
				GUILayout.BeginHorizontal();
				Color guic = GUI.color;
				GUI.color = BSE.BrushColorMove.Value;
				if ((!MirrorConfiguring && Hotkey(BSE.KeyBrushMove)) || GUILayout.Toggle(SelectedBrushTool == BrushToolType.Move, new GUIContent(string.Format(i18n.MoveToolLabelFmt, BSE.KeyBrushMove.S()), string.Format(i18n.MoveToolTooltipFmt, BSE.KeyBrushMove.S())), "Button"))
					SelectedBrushTool = BrushToolType.Move;
				GUI.color = BSE.BrushColorSmooth.Value;
				if ((!MirrorConfiguring && Hotkey(BSE.KeyBrushSmooth)) || GUILayout.Toggle(SelectedBrushTool == BrushToolType.Smooth, new GUIContent(string.Format(i18n.SmoothToolLabelFmt, BSE.KeyBrushSmooth.S()), string.Format(i18n.SmoothToolTooltipFmt, BSE.KeyBrushSmooth.S())), "Button"))
					SelectedBrushTool = BrushToolType.Smooth;
				GUI.color = BSE.BrushColorInflate.Value;
				if ((!MirrorConfiguring && Hotkey(BSE.KeyBrushInflate)) || GUILayout.Toggle(SelectedBrushTool == BrushToolType.Inflate, new GUIContent(string.Format(i18n.InflateToolLabelFmt, BSE.KeyBrushInflate.S()), string.Format(i18n.InflateToolTooltipFmt, BSE.KeyBrushInflate.S())), "Button"))
					SelectedBrushTool = BrushToolType.Inflate;
				GUI.color = guic;
				if (GUILayout.Button(new GUIContent("▼", "Open advanced brush selection"), _smallButtonStyle, GUILayout.Width(20f)))
				{
					_showAdvancedBrushes = true;
				}
				GUILayout.EndHorizontal();
			}
			else
			{
				string[] brushNames = {
					"Move", "Smooth", "Inflate", "Draw", "DrawS",
					"Blob", "Clay", "ClStrp", "ClThmb",
					"Crease", "Layer", "Fill", "Flatten", "Move2D"
				};
				int selected = (int)SelectedBrushTool;
				int newSelected = GUILayout.SelectionGrid(selected, brushNames, 4);
				if (newSelected != selected)
					SelectedBrushTool = (BrushToolType)newSelected;
				
				Rect lastRect = GUILayoutUtility.GetLastRect();
				#if KKS
				if (GUI.Button(new Rect(lastRect.x + lastRect.width - 22, lastRect.y + lastRect.height - 22, 20, 20),
					    new GUIContent("▲", "Close advanced brush selection"), _smallButtonStyle))
				{
					_showAdvancedBrushes = false;
				}
				#else
				if (GUILayout.Button(new GUIContent("▲ Close Advanced Brushes", "Close advanced brush selection")))
				{
					_showAdvancedBrushes = false;
				}
				#endif
			}

			GUILayout.BeginHorizontal();
			GUILayout.Label(string.Format(i18n.BrushRadiusFmt, BrushRadius.ToString("F3")));
			GUILayout.Label(i18n.ScrollHint, _labelTextRightStyle);
			GUILayout.EndHorizontal();
			BrushRadius = GUILayout.HorizontalSlider(BrushRadius, 0.001f, 0.5f);
			GUILayout.BeginHorizontal();
			GUILayout.Label(string.Format(i18n.StrengthFmt, BrushStrength.ToString("F2")));
			GUILayout.Label(i18n.AltScrollHint, _labelTextRightStyle);
			GUILayout.EndHorizontal();
			BrushStrength = GUILayout.HorizontalSlider(BrushStrength, 0.01f, 1f);

			GUILayout.BeginHorizontal();
			if (GUILayout.Toggle(BrushFalloff == FalloffMode.Linear, i18n.FalloffLinear, "Button"))
				BrushFalloff = FalloffMode.Linear;
			if (GUILayout.Toggle(BrushFalloff == FalloffMode.Smooth, i18n.FalloffSmooth, "Button"))
				BrushFalloff = FalloffMode.Smooth;
			if (GUILayout.Toggle(BrushFalloff == FalloffMode.Sharp, i18n.FalloffSharp, "Button"))
				BrushFalloff = FalloffMode.Sharp;
			GUILayout.EndHorizontal();

			GUILayout.BeginHorizontal();
			if (GUILayout.Toggle(!BrushSurfaceMode, new GUIContent(i18n.SoftModeVolume, i18n.BrushVolumeTooltip), "Button"))
				BrushSurfaceMode = false;
			if (GUILayout.Toggle(BrushSurfaceMode, new GUIContent(i18n.SoftModeSurface, i18n.BrushSurfaceTooltip), "Button"))
				BrushSurfaceMode = true;
			GUILayout.EndHorizontal();
		}
		
		/// IMGUI draws the window once per event and throws if two passes of the same frame draw a different number of
		/// controls. A hotkey or a click changes state in the middle of a pass, so what decides which rows exist is
		/// frozen at the Layout event and every later pass of the frame draws the same rows; the change shows up on the
		/// next frame.
		private void CaptureLayoutState()
		{
			if (Event.current.type != EventType.Layout)
				return;
			_layoutMode = OperationMode;
			_layoutMaskTool = MaskToolIndex;
		}

		private OpMode _layoutMode;
		private int _layoutMaskTool;

		/// A mode button; picking the mode that is already active (button or hotkey) toggles the gizmo off,
		/// leaving a selection-only state, and picking any mode brings it back.
		private void DrawGizmoModeToggle(int mode, ConfigEntry<KeyboardShortcut> key, string labelFmt)
		{
			bool active = GizmoModeIndex == mode && !GizmoHidden;
			bool pressed = !MirrorConfiguring && Hotkey(key);
			if (GUILayout.Toggle(active, string.Format(labelFmt, key.S()), "Button", GUILayout.Width((_windowRect.width-10)/3-10)) != active)
				pressed = true;
			if (!pressed)
				return;
			if (active)
			{
				GizmoHidden = true;
			}
			else
			{
				GizmoModeIndex = mode;
				GizmoHidden = false;
			}
		}

		private void DrawGizmoControls()
		{
			GUILayout.BeginHorizontal();
			DrawGizmoModeToggle(0, BSE.KeyGizmoTranslate, i18n.TranslateLabelFmt);
			GUILayout.FlexibleSpace();
			DrawGizmoModeToggle(1, BSE.KeyGizmoRotate, i18n.RotateLabelFmt);
			GUILayout.FlexibleSpace();
			DrawGizmoModeToggle(2, BSE.KeyGizmoScale, i18n.ScaleLabelFmt);
			GUILayout.EndHorizontal();

			if (Hotkey(BSE.KeyGizmoCycleGizmoSpace))
			{
				GizmoSpaceIndex++;
				if (GizmoSpaceIndex > 2) GizmoSpaceIndex = 0;
			}
			GUILayout.BeginHorizontal();
			if (GUILayout.Toggle(GizmoSpaceIndex == 0, new GUIContent(i18n.WorldSpace, string.Format(i18n.WorldSpaceTooltipFmt, BSE.KeyGizmoCycleGizmoSpace)), "Button", GUILayout.Width((_windowRect.width-10)/3-10)))
				GizmoSpaceIndex = 0;
			GUILayout.FlexibleSpace();
			if (GUILayout.Toggle(GizmoSpaceIndex == 1, new GUIContent(i18n.ObjectSpace, string.Format(i18n.ObjectSpaceTooltipFmt, BSE.KeyGizmoCycleGizmoSpace)), "Button", GUILayout.Width((_windowRect.width-10)/3-10)))
				GizmoSpaceIndex = 1;
			GUILayout.FlexibleSpace();
			if (GUILayout.Toggle(GizmoSpaceIndex == 2, new GUIContent(i18n.NormalSpace, string.Format(i18n.NormalSpaceTooltipFmt, BSE.KeyGizmoCycleGizmoSpace)), "Button", GUILayout.Width((_windowRect.width-10)/3-10)))
				GizmoSpaceIndex = 2;
			GUILayout.EndHorizontal();

			GUILayout.BeginHorizontal();
			GUILayout.Label(string.Format(i18n.GizmoSizeFactorFmt, GizmoSizeFactor));
			GUILayout.Label(i18n.AltScrollHint, _labelTextRightStyle);
			GUILayout.EndHorizontal();
			GizmoSizeFactor = GUILayout.HorizontalSlider(GizmoSizeFactor, 0.01f, 0.15f);

			if (Hotkey(BSE.KeyGizmoSoftSelection)) GizmoSoftSelection = !GizmoSoftSelection;
			GUILayout.BeginHorizontal();
			GizmoSoftSelection = GUILayout.Toggle(GizmoSoftSelection, i18n.SoftSelection);
			GUILayout.Label($"[{BSE.KeyGizmoSoftSelection.S()}]", _labelTextRightStyle);
			GUILayout.EndHorizontal();
			if (GizmoSoftSelection)
			{
				if (Hotkey(BSE.KeyGizmoSoftSelection))
				{
					SoftSelectModeIndex = SoftSelectModeIndex == 0 ? 1 : 0;
				}
				GUILayout.BeginHorizontal();
				if (GUILayout.Toggle(SoftSelectModeIndex == 0, new GUIContent(i18n.SoftModeVolume, string.Format(i18n.SoftModeVolumeTooltipFmt, BSE.KeyGizmoSoftSelection.S())), "Button"))
					SoftSelectModeIndex = 0;
				if (GUILayout.Toggle(SoftSelectModeIndex == 1, new GUIContent(i18n.SoftModeSurface, string.Format(i18n.SoftModeSurfaceTooltipFmt, BSE.KeyGizmoSoftSelection.S())), "Button"))
					SoftSelectModeIndex = 1;
				GUILayout.EndHorizontal();

				GUILayout.BeginHorizontal();
				GUILayout.Label(string.Format(i18n.SoftSelectionRadiusFmt, GizmoSoftRadius));
				GUILayout.Label(i18n.ScrollHint, _labelTextRightStyle);
				GUILayout.EndHorizontal();
				GizmoSoftRadius = GUILayout.HorizontalSlider(GizmoSoftRadius, 0.001f, 0.5f);

				GUILayout.BeginHorizontal();
				if (GUILayout.Toggle(GizmoFalloff == FalloffMode.Linear, i18n.FalloffLinear, "Button"))
					GizmoFalloff = FalloffMode.Linear;
				if (GUILayout.Toggle(GizmoFalloff == FalloffMode.Smooth, i18n.FalloffSmooth, "Button"))
					GizmoFalloff = FalloffMode.Smooth;
				if (GUILayout.Toggle(GizmoFalloff == FalloffMode.Sharp, i18n.FalloffSharp, "Button"))
					GizmoFalloff = FalloffMode.Sharp;
				GUILayout.EndHorizontal();
			}

			if (!BSE.ShowDebuggingControls.Value) return;
			// section for debugging and diagnostics controls
			if (GUILayout.Button(new GUIContent("Log Skinning Diagnostic",
				    "Logs bone weights and the bind<->posed round-trip error for the currently selected vertices.")))
				DeferSkinningDiagnostic = true;
		}

		private void DrawCullingToggles()
		{
			Color guic =  GUI.color;
			GUILayout.BeginHorizontal();
			string vertexLabel;
			switch (VertexDisplayMode)
			{
				case VertexDisplayType.All: vertexLabel = i18n.VertexDisplayAll; break;
				case VertexDisplayType.BackfaceCulling: vertexLabel = i18n.VertexDisplayBackface; break;
				case VertexDisplayType.Interact: vertexLabel = i18n.VertexDisplayInteract; break;
				default: vertexLabel = VertexDisplayMode.ToString(); break;
			}
			if (GUILayout.Button(new GUIContent(vertexLabel, i18n.VertexDisplayTooltip)))
			{
				int i = (int)VertexDisplayMode + 1;
				if (i >= Enum.GetNames(typeof(VertexDisplayType)).Length) i = 0;
				VertexDisplayMode = (VertexDisplayType)i;
			}

			if (OverlayHide) GUI.color = _hiddenIndicatorColor;
			if (Hotkey(BSE.KeyHideOverlay) || GUILayout.Button(
				    new GUIContent(i18n.OverlayHideButton, i18n.OverlayHideTooltip), _smallButtonStyle, GUILayout.Width(25)))
			{
				this.OverlayHide = !this.OverlayHide;
			}

			GUI.color = guic;
			
			string wireframeLabel;
			switch (WireframeDisplayMode)
			{
				case WireframeDisplayType.All: wireframeLabel = i18n.WireframeCullOff; break;
				case WireframeDisplayType.BackfaceCulling: wireframeLabel = i18n.WireframeCullOn; break;
				case WireframeDisplayType.Interact: wireframeLabel = i18n.WireframeInteractOnly; break;
				default: wireframeLabel = WireframeDisplayMode.ToString(); break;
			}
			if (GUILayout.Button(new GUIContent(wireframeLabel, i18n.WireframeCullTooltip)))
			{
				int wi = (int)WireframeDisplayMode + 1;
				if (wi >= Enum.GetNames(typeof(WireframeDisplayType)).Length) wi = 0;
				WireframeDisplayMode = (WireframeDisplayType)wi;
			}
			GUILayout.EndHorizontal();
		}

		private void DrawWeldControls()
		{
			Color guic = GUI.color;
			GUILayout.BeginHorizontal();
			if (WeldEnabled) GUI.color = BSE.WeldToggleColor.Value;
			string weldButtonLabel = WeldEnabled ? i18n.WeldToggleButtonOnFmt : i18n.WeldToggleButtonOffFmt;
			if (Hotkey(BSE.KeyToggleWeld) || GUILayout.Button(new GUIContent(weldButtonLabel, i18n.WeldToggleTooltip), GUILayout.ExpandWidth(true)))
			{
				WeldEnabled = !WeldEnabled;
				if (WeldEnabled) DeferRebuildWeldGroups = true;
			}
			GUI.color = guic;
			GUILayout.Label($"[{BSE.KeyToggleWeld.S()}]", _labelTextRightStyle, GUILayout.ExpandWidth(false));
			GUILayout.EndHorizontal();
		}

		private void DrawMirrorControls()
		{
			if (Hotkey(BSE.KeyMirror)) MirrorEnabled = !MirrorEnabled;
			GUILayout.BeginHorizontal();
			MirrorEnabled = GUILayout.Toggle(MirrorEnabled, i18n.Mirror);
			GUILayout.Label($"[{BSE.KeyMirror.S()}]", _labelTextRightStyle);
			GUILayout.EndHorizontal();
			if (!MirrorEnabled)
			{
				MirrorConfiguring = false;
				return;
			}
			Color prevBackground = GUI.backgroundColor;
			if (MirrorConfiguring) GUI.backgroundColor = BSE.MirrorConfigColor.Value;
			MirrorConfiguring = GUILayout.Toggle(MirrorConfiguring,
				new GUIContent(MirrorConfiguring ? i18n.MirrorConfigureClose : i18n.MirrorConfigure, i18n.MirrorConfigureTooltip), "Button");
			GUI.backgroundColor = prevBackground;
			if (MirrorConfiguring)
				MaskConfiguring = false;
		}

		private void DrawMaskControls()
		{
			Color prevBackground = GUI.backgroundColor;
			if (MaskConfiguring) GUI.backgroundColor = BSE.MaskConfigColor.Value;
			string label;
			if (MaskConfiguring)
				label = i18n.MaskConfigureClose;
			else if (MaskedVertexCount > 0)
				label = string.Format(i18n.MaskConfigureActiveFmt, MaskedVertexCount);
			else
				label = i18n.MaskConfigure;
			bool configuring = GUILayout.Toggle(MaskConfiguring, new GUIContent(label, i18n.MaskConfigureTooltip), "Button");
			GUI.backgroundColor = prevBackground;
			if (configuring && !MaskConfiguring)
				MirrorConfiguring = false;
			MaskConfiguring = configuring;
		}

		/// Shown in place of the layer list while configuring the mask, tinted like its toggle above.
		private void DrawMaskConfigPanel()
		{
			Color prevBackground = GUI.backgroundColor;
			GUI.backgroundColor = BSE.MaskConfigColor.Value;
			GUILayout.BeginVertical(GUI.skin.box);
			GUI.backgroundColor = prevBackground;
			GUILayout.Label(i18n.MaskHeader, "Box");

			GUILayout.BeginHorizontal();
			if (GUILayout.Toggle(MaskToolIndex == 0, new GUIContent(i18n.MaskPaint, i18n.MaskPaintTooltip), "Button"))
				MaskToolIndex = 0;
			if (GUILayout.Toggle(MaskToolIndex == 1, new GUIContent(i18n.MaskSelect, i18n.MaskSelectTooltip), "Button"))
				MaskToolIndex = 1;
			GUILayout.EndHorizontal();

			if (_layoutMaskTool == 0)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Label(string.Format(i18n.BrushRadiusFmt, BrushRadius.ToString("F3")));
				GUILayout.Label(i18n.ScrollHint, _labelTextRightStyle);
				GUILayout.EndHorizontal();
				BrushRadius = GUILayout.HorizontalSlider(BrushRadius, 0.001f, 0.5f);
				GUILayout.BeginHorizontal();
				GUILayout.Label(string.Format(i18n.MaskStrengthFmt, MaskStrength.ToString("F2")));
				GUILayout.Label(i18n.MaskPaintHint, _labelTextRightStyle);
				GUILayout.EndHorizontal();
				MaskStrength = GUILayout.HorizontalSlider(MaskStrength, 0.01f, 1f);
				GUILayout.Label(new GUIContent(string.Format(i18n.MaskHardnessFmt, MaskHardness.ToString("F2")), i18n.MaskHardnessTooltip));
				MaskHardness = GUILayout.HorizontalSlider(MaskHardness, 0f, 1f);
				GUILayout.BeginHorizontal();
				if (GUILayout.Toggle(BrushFalloff == FalloffMode.Linear, i18n.FalloffLinear, "Button"))
					BrushFalloff = FalloffMode.Linear;
				if (GUILayout.Toggle(BrushFalloff == FalloffMode.Smooth, i18n.FalloffSmooth, "Button"))
					BrushFalloff = FalloffMode.Smooth;
				if (GUILayout.Toggle(BrushFalloff == FalloffMode.Sharp, i18n.FalloffSharp, "Button"))
					BrushFalloff = FalloffMode.Sharp;
				GUILayout.EndHorizontal();
			}
			else
			{
				GUILayout.Label(i18n.MaskSelectHint);
			}
			GUILayout.Space(5f);

			GUILayout.Label(string.Format(i18n.MaskCountFmt, MaskedVertexCount));
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(new GUIContent(i18n.MaskInvert, i18n.MaskInvertTooltip)))
				PendingMeshRequest = MeshToolRequest.InvertMask;
			if (GUILayout.Button(new GUIContent(i18n.MaskClear, i18n.MaskClearTooltip)))
				PendingMeshRequest = MeshToolRequest.ClearMask;
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}

		/// Shown in place of the layer list while configuring; tinted so it reads as one menu with the toggle above.
		private void DrawMirrorConfigPanel()
		{
			Color prevBackground = GUI.backgroundColor;
			GUI.backgroundColor = BSE.MirrorConfigColor.Value;
			GUILayout.BeginVertical(GUI.skin.box);
			GUI.backgroundColor = prevBackground;
			GUILayout.Label(i18n.MirrorPlaneHeader, "Box");

			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(i18n.MirrorGizmoLabel, i18n.MirrorGizmoTooltip));
			GUILayout.FlexibleSpace();
			if (Hotkey(BSE.KeyGizmoTranslate) || GUILayout.Toggle(MirrorGizmoModeIndex == 0, new GUIContent(string.Format(i18n.TranslateLabelFmt, BSE.KeyGizmoTranslate.S()), i18n.MirrorGizmoTooltip), "Button"))
				MirrorGizmoModeIndex = 0;
			if (Hotkey(BSE.KeyGizmoRotate) || GUILayout.Toggle(MirrorGizmoModeIndex == 1, new GUIContent(string.Format(i18n.RotateLabelFmt, BSE.KeyGizmoRotate.S()), i18n.MirrorGizmoTooltip), "Button"))
				MirrorGizmoModeIndex = 1;
			GUILayout.EndHorizontal();
			GUILayout.Space(5f);

			GUILayout.Label(new GUIContent(i18n.MirrorCenterLabel, i18n.MirrorCenterTooltip));
			if (!MirrorPicking)
			{
				if (GUILayout.Button(new GUIContent(i18n.MirrorPickStart, i18n.MirrorPickStartTooltip)))
					MirrorPicking = true;
			}
			else
			{
				GUILayout.Label(string.Format(i18n.MirrorPickCountFmt, MirrorPickCount));
				GUILayout.BeginHorizontal();
				bool prevEnabled = GUI.enabled;
				GUI.enabled = prevEnabled && MirrorPickValid;
				if (GUILayout.Button(i18n.MirrorPickConfirm))
					DeferMirrorPickConfirm = true;
				GUI.enabled = prevEnabled;
				if (GUILayout.Button(i18n.MirrorPickCancel))
					MirrorPicking = false;
				GUILayout.EndHorizontal();
			}
			GUILayout.Space(5f);

			string[] names = MirrorSnapTargetNames;
			int count = names?.Length ?? 0;
			if (count > 0)
			{
				// Axis is a sticky choice; clicking a transform in the list snaps the plane to it on that axis
				GUILayout.BeginHorizontal();
				GUILayout.Label(new GUIContent(i18n.MirrorSnapLabel, i18n.MirrorSnapTooltip));
				GUILayout.FlexibleSpace();
				if (GUILayout.Toggle(MirrorSnapAxis == 0, new GUIContent("X", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					MirrorSnapAxis = 0;
				if (GUILayout.Toggle(MirrorSnapAxis == 1, new GUIContent("Y", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					MirrorSnapAxis = 1;
				if (GUILayout.Toggle(MirrorSnapAxis == 2, new GUIContent("Z", i18n.MirrorSnapTooltip), "Button", GUILayout.Width(25f)))
					MirrorSnapAxis = 2;
				GUILayout.EndHorizontal();
				// No MinHeight on the scroll view: IMGUI turns any min/max height option into a max height, which
				// disables stretching. A zero-width 50px strut beside it provides the minimum instead.
				GUILayout.BeginHorizontal(FlexibleExpandHeight);
				GUILayoutUtility.GetRect(0f, 50f, GUILayout.Width(0f));
				_mirrorSnapScroll = GUILayout.BeginScrollView(_mirrorSnapScroll, "Box", FlexibleExpandHeight);
				for (var i = 0; i < count; i++)
				{
					if (GUILayout.Button(new GUIContent(names[i], i18n.MirrorSnapTooltip)))
					{
						MirrorSnapTargetIndex = i;
						DeferMirrorSnapAxis = MirrorSnapAxis;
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
				DeferMirrorReset = true;
			GUILayout.EndVertical();
		}

		private void DrawLayerPanel(DeformData data)
		{
			GUILayout.Label(i18n.Layers, "Box");
			if (Hotkey(BSE.KeyLayerNew) || GUILayout.Button(string.Format(i18n.AddLayerFmt, BSE.KeyLayerNew.S())))
			{
				DeferLayerAdd = true;
				DeferCheckNameAvailability = true;
			}

			if (data == null || data.Layers.Count == 0)
				return;

			_layerScroll = GUILayout.BeginScrollView(_layerScroll, GUILayout.ExpandHeight(true));
			for (var i = 0; i < data.Layers.Count; i++)
			{
				DeformLayer layer = data.Layers[i];
				bool isActive = data.ActiveLayerIndex == i;
				
				Color guic = GUI.color;
				if (isActive) GUI.color = new Color(0.4f, 0.8f, 1f);
				GUILayout.BeginHorizontal("Box");
				GUI.color = guic;
				if (_renamingLayerIndex == i)
				{
					_renamingText = GUILayout.TextField(_renamingText, GUILayout.MinWidth(100f));
					if (GUILayout.Button("OK", _smallButtonStyle, GUILayout.Width(30f)))
					{
						if (!string.IsNullOrEmpty(_renamingText))
						{
							data.RenameLayer(i, _renamingText);
							DeferCheckNameAvailability = true;
						}
						_renamingLayerIndex = -1;
					}
				}
				else
				{ 
					guic = GUI.color;
					if (isActive) GUI.color = new Color(0.4f, 0.8f, 1f);
					if (GUILayout.Button(new GUIContent(layer.Name, string.Format(i18n.LayerSelectTooltipFmt, BSE.KeyLayerNext.S(), BSE.KeyLayerPrevious.S())), _layerButtonStyle, GUILayout.MinWidth(100f)))
					{
						data.SetActiveLayer(i);
					}
					GUI.color = guic;
				}

				float newWeight = GUILayout.HorizontalSlider(layer.Weight, 0f, 1f, slider: _layerSliderStyle, GUI.skin.horizontalSliderThumb, GUILayout.Width(80f));
				if (!Mathf.Approximately(newWeight, layer.Weight))
				{
					if (_weightSliderLayer != i)
					{
						_weightSliderLayer = i;
						_weightSliderBefore = layer.Weight;
					}
					data.SetLayerWeight(i, newWeight);
				}
				else if (_weightSliderLayer == i)
				{
					WeightUndoLayer = i;
					WeightUndoBefore = _weightSliderBefore;
					WeightUndoAfter = layer.Weight;
					_weightSliderLayer = -1;
				}

				GUILayout.Label(layer.Weight.ToString("F2"), GUILayout.Width(30f));
				
				if (layer.Hidden) GUI.color = _hiddenIndicatorColor;
				string hideTooltip = layer.Hidden ? i18n.LayerShowTooltip : i18n.LayerHideTooltip;
				// for some unholy reason "H" is displayed as [Letter "H"], so I have to use an alternative character: Ｈ
				if (GUILayout.Button(new GUIContent("Ｈ", hideTooltip), _smallButtonStyle, GUILayout.Width(20f)))
				{
					data.SetLayerHidden(i, !layer.Hidden);
				}
				GUI.color = guic;

				if (i == 0) GUI.enabled = false;
				if (GUILayout.Button(new GUIContent("˄", string.Format(i18n.LayerMoveUpTooltipFmt, BSE.KeyLayerUp.S())), _smallButtonStyle, GUILayout.Width(20f)))
				{
					DeferLayerMoveUp = i;
				}
				GUI.enabled = true;
				if (i == data.Layers.Count - 1) GUI.enabled = false;
				if (GUILayout.Button(new GUIContent("˅", string.Format(i18n.LayerMoveDownTooltipFmt, BSE.KeyLayerDown.S())), _smallButtonStyle, GUILayout.Width(20f)))
				{
					DeferLayerMoveDown = i;
				}
				GUI.enabled = true;
				if (GUILayout.Button(new GUIContent("R", i18n.LayerRenameTooltip), _smallButtonStyle, GUILayout.Width(20f)))
				{
					_renamingLayerIndex = i;
					_renamingText = data.Layers[i].Name;
				}
				Color guicColor = GUI.color;
				GUI.color = Color.red;
				if (GUILayout.Button(new GUIContent("╳", string.Format(i18n.LayerRemoveTooltipFmt, BSE.KeyLayerRemove.S())), _smallButtonStyle, GUILayout.Width(20f)))
				{
					DeferLayerRemove = i;
				}
				GUI.color = guicColor;
				
				
				GUILayout.EndHorizontal();
			}
			GUILayout.EndScrollView();

			if (Hotkey(BSE.KeyLayerNext) && data.ActiveLayerIndex < data.Layers.Count - 1)
			{
				data.SetActiveLayer(data.ActiveLayerIndex + 1);
			}

			if (Hotkey(BSE.KeyLayerDown) && data.ActiveLayerIndex < data.Layers.Count - 1)
			{
				DeferLayerMoveDown = data.ActiveLayerIndex;
			}

			if (Hotkey(BSE.KeyLayerPrevious) && data.ActiveLayerIndex > 0)
			{
				data.SetActiveLayer(data.ActiveLayerIndex - 1);
			}
			
			if (Hotkey(BSE.KeyLayerUp) && data.ActiveLayerIndex > 0)
			{
				DeferLayerMoveUp = data.ActiveLayerIndex;
			}

			if (Hotkey(BSE.KeyLayerRemove))
			{
				DeferLayerRemove = data.ActiveLayerIndex;
			}

			if (Hotkey(BSE.KeyLayerOpacityUp))
			{
				float weight = data.ActiveLayer.Weight;
				if (weight + 0.1f > 1f) data.SetLayerWeight(data.ActiveLayerIndex, 1f);
				data.SetLayerWeight(data.ActiveLayerIndex, weight+0.1f);
			}

			if (Hotkey(BSE.KeyLayerOpacityDown))
			{
				float weight = data.ActiveLayer.Weight;
				if (weight - 0.1f < 0f) data.SetLayerWeight(data.ActiveLayerIndex, 0f);
				data.SetLayerWeight(data.ActiveLayerIndex, weight-0.1f);
			}
		}

		private void DrawRendererSelection()
		{
			if (Renderers.Count == 0)
			{
				Color guic = GUI.color;
				GUI.color = Color.red;
				GUILayout.Label(!MatEditFilter
					? i18n.SelectObject
					: i18n.MaterialEditorNoRenderers);
				GUI.color = guic;
				return;
			}

			if (IsEditMode && !_expandRendererPanel)
			{
				GUILayout.Space(5);
				if (GUILayout.Button(i18n.ExpandRendererPanel))
				{
					_expandRendererPanel = true;
				}
				return;
			}
			
			ShowMeshHighlight = GUILayout.Toggle(ShowMeshHighlight, i18n.ShowMeshHighlight);
			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(i18n.TargetMesh, i18n.TargetMeshTooltip));
			if (IsEditMode)
			{
				if (GUILayout.Button(i18n.CollapseRendererPanel))
				{
					_expandRendererPanel = false;
				}
			}
			GUILayout.EndHorizontal();
			GUILayout.BeginHorizontal();
			_rendererFilter = GUILayout.TextField(_rendererFilter);
			if (GUILayout.Button(new GUIContent(i18n.RefreshRenderers, i18n.RefreshRenderersTooltip), GUILayout.Width(70f)))
			{
				DeferRefreshRenderers = true;
			}
			GUILayout.EndHorizontal();
			int selectedCount = GetSelectedRenderers().Count;
			// Always shown (hint or count) so the list below doesn't jump when a second renderer is added.
			GUILayout.Label(selectedCount > 1 ? string.Format(i18n.MultiRendererSelectedFmt, selectedCount) : i18n.MultiRendererHint);
			
			bool filtering = !string.IsNullOrEmpty(_rendererFilter);
			bool prev = GUI.enabled;
			// The selection is fixed while editing; the session was built from it.
			bool listEnabled = !IsEditMode;
			GUI.enabled = listEnabled;

			bool repaint = Event.current.type == EventType.Repaint;
			Renderer hoverCandidate = null;
			_rendererScroll = GUILayout.BeginScrollView(_rendererScroll, "Box", GUILayout.ExpandHeight(true));
			for (var i = 0; i < Renderers.Count; i++)
			{
				if (!Renderers[i])
					continue;
				if (filtering && Renderers[i].name.IndexOf(_rendererFilter, StringComparison.OrdinalIgnoreCase) < 0)
					continue;
				string name = Renderers[i].name;
				var blendShapeCount = 0;
				if (!(Renderers[i] is SkinnedMeshRenderer smr))
				{
					name += i18n.NotSkinnedSuffix;
					GUI.enabled = false;
				}
				else
				{
					blendShapeCount = smr.sharedMesh.blendShapeCount;
				}
				Color guic = GUI.color;
				GUILayout.BeginHorizontal();
				bool isSelected = IsRendererSelected(i);
				if (isSelected) GUI.color = Color.cyan;
				if (GUILayout.Toggle(isSelected, name, "Button") != isSelected)
				{
					if (Event.current.control)
						ToggleRendererInSelection(i);
					else
						SelectSingleRenderer(i);
				}
				// Inside the scroll view, mouse position and layout rects share content coordinates
				if (repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
					hoverCandidate = Renderers[i];
				GUI.color = guic;
				GUI.enabled = listEnabled;
				if (blendShapeCount > 0)
				{
					GUI.color = _exitingShapeIndicatorColor;
					GUILayout.Label(string.Format(blendShapeCount > 1 ? i18n.ShapeCountPluralFmt : i18n.ShapeCountSingularFmt, blendShapeCount), GUI.skin.box, GUILayout.ExpandWidth(false));
					GUI.color = guic;
				}
				GUILayout.EndHorizontal();
			}
			GUILayout.EndScrollView();
			// Only counts while the mouse is inside the visible scroll area; a button scrolled out of view can
			// otherwise still contain the (content-space) mouse position.
			if (repaint)
				HoveredRenderer = hoverCandidate && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition) ? hoverCandidate : null;

			GUI.enabled = prev;
		}

		public void IncrementBakeShapeName()
		{
			string name = BakeShapeName;
			int underscoreIdx = name.LastIndexOf('_');
			if (underscoreIdx >= 0 && int.TryParse(name.Substring(underscoreIdx + 1), out int n))
			{
				name = name.Substring(0, underscoreIdx + 1) + (n + 1).ToString();
			}
			else
			{
				name = name + "_2";
			}
			BakeShapeName = name;
			_bakeNameInput = name;
		}

		public void SetBakeName(string name)
		{
			BakeShapeName = name;
			_bakeNameInput = name;
		}

		public void Cleanup()
		{
			if (_bgTex)
			{
				UnityEngine.Object.Destroy(_bgTex);
				_bgTex = null;
			}
		}

		private void EnsureWindowStyle()
		{
			if (_windowStyle == null)
			{
				Texture2D bg = EnsureBackgroundTex();
				_windowStyle = new GUIStyle(GUI.skin.window)
				{
					normal =
					{
						background = bg
					},
					onNormal =
					{
						background = bg
					}
				};
			}

			if (_labelTextRightStyle == null)
			{
				_labelTextRightStyle = new GUIStyle(GUI.skin.label)
				{
					alignment = TextAnchor.MiddleRight
				};
			}
			if (_labelTextCenterStyle == null)
			{
				RectOffset p = GUI.skin.label.padding;
				RectOffset m = GUI.skin.label.margin;
				_labelTextCenterStyle = new GUIStyle(GUI.skin.label)
				{
					alignment = TextAnchor.MiddleCenter,
					padding = new RectOffset(p.left,0,p.top,p.bottom),
					margin = new RectOffset(m.left+5,0,m.top,m.bottom),
				};
			}

			if (_smallButtonStyle == null)
			{
				RectOffset p = GUI.skin.button.padding;
				_smallButtonStyle = new GUIStyle(GUI.skin.button)
				{
					alignment = TextAnchor.MiddleCenter,
					padding = new RectOffset(left: 1, top: p.top, right: 1, bottom: p.bottom),
				};
			}
			
			if (_layerButtonStyle == null)
			{
				_layerButtonStyle = new GUIStyle(GUI.skin.button)
				{
					alignment = TextAnchor.MiddleLeft,
					active =
					{
						textColor = Color.cyan
					},
					hover = 
					{
						textColor = Color.cyan
					}
				};
			}
			
			if (_layerSliderStyle == null)
			{
				RectOffset p = GUI.skin.horizontalSlider.padding;
				RectOffset m = GUI.skin.horizontalSlider.margin;
				_layerSliderStyle = new GUIStyle(GUI.skin.horizontalSlider)
				{
					padding = new RectOffset(p.left, p.right, p.top, p.bottom),
					margin = new RectOffset(m.left, m.right, m.top+5, m.bottom),
				};
			}
		}

		private Texture2D EnsureBackgroundTex()
		{
			if (!_bgTex)
			{
				_bgTex = new Texture2D(1, 1);
				_bgTex.SetPixel(0, 0, new Color(0.15f, 0.15f, 0.15f, 0.92f));
				_bgTex.Apply();
			}
			return _bgTex;
		}

		private readonly List<KeyboardShortcut> _shortcutsUsed = new List<KeyboardShortcut>();
		private bool Hotkey(ConfigEntry<KeyboardShortcut> shortcut)
		{
			return Hotkey(shortcut.Value);
		}
		private bool Hotkey(KeyboardShortcut shortcut)
		{
			if (shortcut.MainKey == KeyCode.None) return false;
			bool down = shortcut.IsDown();
			if (down) HotkeyUsed = true;

			// remember if hotkey was already used this press (else holding the key will spam it, which is bad for the cycle hotkeys)
			var hotkeyUsage = false;
			if (InputHelper.LastReleasedKeyCode == shortcut.MainKey)
			{
				_shortcutsUsed.Remove(shortcut);
			}
			if (down && !_shortcutsUsed.Contains(shortcut))
			{
				hotkeyUsage = true;
				_shortcutsUsed.Add(shortcut);
				//BSE.Logger.LogDebug($"Hokey press registered: {shortcut.ToString()}");
			}
			
			return hotkeyUsage;
		}

		private readonly int _windowId;
		private Rect _windowRect;
		private GUIStyle _windowStyle;
		private Texture2D _bgTex;
		private bool _showHelp;
		private bool _expandRendererPanel;
		private bool _showAdvancedBrushes;
		private Rect _helpWindowRect;
		private Vector2 _helpScroll;
		private GUIStyle _helpLabelStyle;
		private GUIStyle _labelTextCenterStyle;
		private GUIStyle _labelTextRightStyle;
		private GUIStyle _layerSliderStyle;
		private GUIStyle _layerButtonStyle;
		private GUIStyle _smallButtonStyle;
		private Vector2 _layerScroll;
		private Vector2 _rendererScroll;
		private Vector2 _mirrorSnapScroll;

		/// ExpandHeight with the weight GUILayout.FlexibleSpace uses (10000 instead of 1), so an element can win
		/// the free height against FlexibleSpaces and other ExpandHeight lists like FlexibleSpace itself does.
		private static readonly GUILayoutOption FlexibleExpandHeight = CreateFlexibleExpandHeight();

		private static GUILayoutOption CreateFlexibleExpandHeight()
		{
			GUILayoutOption option = GUILayout.ExpandHeight(true);
			try
			{
				FieldInfo value = typeof(GUILayoutOption).GetField("value", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				value?.SetValue(option, 10000);
			}
			catch (Exception)
			{
				// Falls back to the normal weight; the list then just grows less eagerly
			}
			return option;
		}
		private string _rendererFilter = "";
		private bool _showExistingShapeList;
		private Vector2 _existingShapeScroll;
		private string _existingShapeFilter = "";
		private string _selectedExistingShapeName;
		private int _renamingLayerIndex = -1;
		private string _renamingText = "";
		private string _bakeNameInput = "BSE_Shape";
		private readonly Color _editButtonColor = new Color(1f,0.5f,0.7f);
		private readonly Color _exitingShapeIndicatorColor = new Color(1f, 0.6f, 0.4f);
		private readonly Color _hiddenIndicatorColor = new Color(1f, 0.4f, 0.3f);
		internal bool HotkeyUsed;

		public bool DeferEnterEditMode;
		public string DeferEditExistingShapeName;
		public bool DeferExitEditMode;
		public bool DeferLayerAdd;
		public bool DeferRefreshRenderers;
		public bool DeferUpdateWireColors;
		public int DeferLayerRemove = -1;
		public int DeferLayerMoveUp = -1;
		public int DeferLayerMoveDown = -1;
		public bool DeferBake;
		public bool DeferCheckNameAvailability;
		[CanBeNull] internal string BakeNamingIssues = null;
		public string BakeShapeName = "BSE_Shape";
		public bool BakeSeparate = true;
		public bool BakeCalcNormals = true;

		private int _weightSliderLayer = -1;
		private float _weightSliderBefore;
		public int WeightUndoLayer = -1;
		public float WeightUndoBefore;
		public float WeightUndoAfter;

		public List<Renderer> Renderers = new List<Renderer>();
		/// The renderer clicked last (the only one unless more were Ctrl+clicked).
		public int SelectedRendererIndex = -1;
		public Renderer SelectedRenderer => Renderers[Mathf.Clamp(SelectedRendererIndex, 0, Renderers.Count - 1)];

		/// Every selected renderer that can be edited, SelectedRenderer first. Ctrl+clicked renderers are
		/// kept by reference, so a refreshed renderer list drops the ones that are no longer in it.
		public List<Renderer> GetSelectedRenderers()
		{
			var result = new List<Renderer>();
			if (SelectedRendererIndex < 0 || SelectedRendererIndex >= Renderers.Count)
				return result;
			Renderer primary = Renderers[SelectedRendererIndex];
			if (primary)
				result.Add(primary);
			foreach (Renderer r in Renderers)
				if (r && r != primary && _extraSelectedRenderers.Contains(r))
					result.Add(r);
			return result;
		}

		private bool IsRendererSelected(int index)
		{
			if (SelectedRendererIndex < 0 || SelectedRendererIndex >= Renderers.Count)
				return false;
			return index == SelectedRendererIndex || _extraSelectedRenderers.Contains(Renderers[index]);
		}

		private void SelectSingleRenderer(int index)
		{
			SelectedRendererIndex = index;
			_extraSelectedRenderers.Clear();
		}

		private void ToggleRendererInSelection(int index)
		{
			Renderer r = Renderers[index];
			if (SelectedRendererIndex < 0 || SelectedRendererIndex >= Renderers.Count)
			{
				SelectSingleRenderer(index);
				return;
			}
			if (index != SelectedRendererIndex)
			{
				if (!_extraSelectedRenderers.Remove(r))
					_extraSelectedRenderers.Add(r);
				return;
			}
			// Deselecting the primary: promote another selected renderer, or clear the selection.
			Renderer next = GetSelectedRenderers().Find(x => x != r);
			if (next)
			{
				_extraSelectedRenderers.Remove(next);
				SelectedRendererIndex = Renderers.IndexOf(next);
			}
			else
			{
				SelectedRendererIndex = -1;
			}
		}

		/// Blendshape names across every selected skinned renderer, in first-seen order.
		private List<string> GetSelectedShapeNames()
		{
			var names = new List<string>();
			var seen = new HashSet<string>();
			foreach (Renderer r in GetSelectedRenderers())
			{
				if (!(r is SkinnedMeshRenderer smr) || !smr.sharedMesh)
					continue;
				Mesh mesh = smr.sharedMesh;
				for (var i = 0; i < mesh.blendShapeCount; i++)
				{
					string shapeName = mesh.GetBlendShapeName(i);
					if (seen.Add(shapeName))
						names.Add(shapeName);
				}
			}
			return names;
		}

		private readonly HashSet<Renderer> _extraSelectedRenderers = new HashSet<Renderer>();
		public DeformData ActiveDeformData;
		public int VertexCount;

		/// Set by the window; the overlay carries it out on its next update.
		public MeshToolRequest PendingMeshRequest;

		public enum OpMode
		{
			Brush,
			Gizmo
		}

		public enum BrushToolType
		{
			Move,
			Smooth,
			Inflate,
			Draw,
			DrawSharp,
			Blob,
			Clay,
			ClayStrips,
			ClayThumb,
			Crease,
			Layer,
			Fill,
			Flatten,
			Move2D
		}

		public enum VertexDisplayType
		{
			All,
			BackfaceCulling,
			Interact
		}

		public enum WireframeDisplayType
		{
			All,
			BackfaceCulling,
			Interact
		}
	}
}

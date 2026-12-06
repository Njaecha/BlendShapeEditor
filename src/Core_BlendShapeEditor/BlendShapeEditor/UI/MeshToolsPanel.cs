using BlendShapeEditor.Topology;
using UnityEngine;

namespace BlendShapeEditor
{
	/// The collapsible "Mesh Density" section of the editor window: how many vertices the mesh has and may have,
	/// and subdivision of the selected faces. It only draws and records what was clicked; the overlay acts on it.
	public class MeshToolsPanel
	{
		private const float StepperWidth = 24f;

		/// `bracketStyle` is the window's right-aligned style for the bracketed note beside a button, and
		/// `noteWidth` the width the Weld row gives its own note, so both rows end where the other does.
		public void Draw(ShapeEditorWindow window, GUIStyle bracketStyle, float noteWidth)
		{
			MeshToolsStatus status = window.MeshStatus;

			// A click changes the foldout in the middle of a pass; which rows exist is decided at the Layout event.
			if (Event.current.type == EventType.Layout)
				_drawExpanded = _expanded;

			GUILayout.BeginHorizontal();
			_expanded = GUILayout.Toggle(_expanded, new GUIContent(i18n.MeshToolsHeader, i18n.MeshToolsTooltip), "Button",
				GUILayout.ExpandWidth(true));
			GUILayout.Label($"[{status.Budget.Percent}%]", bracketStyle, GUILayout.Width(noteWidth));
			GUILayout.EndHorizontal();
			if (!_drawExpanded)
				return;

			DrawVertexCount(status.Budget);
			DrawLevels(window);
			DrawState(status);
			DrawSubdivideButton(window, status);

			if (string.IsNullOrEmpty(status.LastMessage))
				return;
			Color previous = GUI.color;
			GUI.color = status.LastMessageIsError ? Color.red : Color.green;
			GUILayout.Label(status.LastMessage);
			GUI.color = previous;
		}

		private static void DrawVertexCount(SubdivisionBudget budget)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(
				string.Format(i18n.VertexBudgetFmt, budget.Used, budget.Ceiling, budget.Percent), i18n.VertexBudgetTooltip));
			GUILayout.FlexibleSpace();
			GUILayout.Label(string.Format(i18n.VertexRemainingFmt, budget.Remaining));
			GUILayout.EndHorizontal();
		}

		private static void DrawLevels(ShapeEditorWindow window)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(new GUIContent(string.Format(i18n.SubdivideLevelsFmt, window.SubdivisionLevels),
				i18n.SubdivideLevelsTooltip));
			GUILayout.FlexibleSpace();
			if (GUILayout.Button("-", GUILayout.Width(StepperWidth)))
				window.SubdivisionLevels = Mathf.Max(1, window.SubdivisionLevels - 1);
			if (GUILayout.Button("+", GUILayout.Width(StepperWidth)))
				window.SubdivisionLevels = Mathf.Min(TopologyLimits.MaxSubdivisionLevelsPerOperation,
					window.SubdivisionLevels + 1);
			GUILayout.EndHorizontal();
		}

		/// One short line. How to choose faces lives in its tooltip, so it is there for whoever needs it.
		private static void DrawState(MeshToolsStatus status)
		{
			Color previous = GUI.color;
			string text;
			switch (status.Availability)
			{
				case SubdivideAvailability.Unavailable:
					GUI.color = Color.yellow;
					text = status.UnavailableReason;
					break;
				case SubdivideAvailability.NoSelection:
					text = i18n.SubdivideNoFaces;
					break;
				case SubdivideAvailability.OverLimit:
					GUI.color = Color.red;
					text = string.Format(i18n.SubdivideOverLimitFmt, status.PreviewVertexCount, status.VertexCeiling);
					break;
				default:
					text = string.Format(i18n.SubdividePreviewFmt, status.SelectedFaceCount,
						status.PreviewVertexCount - status.UsedVertices);
					break;
			}
			GUILayout.Label(new GUIContent(text, i18n.SubdivideHint));
			GUI.color = previous;
		}

		private static void DrawSubdivideButton(ShapeEditorWindow window, MeshToolsStatus status)
		{
			Color previous = GUI.color;
			bool wasEnabled = GUI.enabled;
			GUI.enabled = wasEnabled && status.CanSubdivide;
			GUI.color = status.ConfirmPending ? Color.yellow : previous;

			string label = status.ConfirmPending ? i18n.SubdivideConfirm : i18n.SubdivideButton;
			if (GUILayout.Button(new GUIContent(label, i18n.SubdivideHint)))
			{
				if (status.ConfirmPending)
					window.PendingMeshRequest = MeshToolRequest.Subdivide;
				status.ConfirmPending = !status.ConfirmPending;
			}

			GUI.enabled = wasEnabled;
			GUI.color = previous;
		}

		private bool _expanded;
		private bool _drawExpanded;
	}
}

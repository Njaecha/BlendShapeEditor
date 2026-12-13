using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// The mask (frozen vertices) as a panel: painted or selected with a VertexWeightBrush, shown as a shaded fill.
	/// Built only from the public API, like an extension would be. The mask itself lives in the session and applies to
	/// every tool whether this panel is open or not.
	internal sealed class MaskPanel : EditorPanel
	{
		public override string Label => i18n.MaskHeader;
		public override string Header => i18n.MaskHeader;
		public override string Tooltip => i18n.MaskConfigureTooltip;
		public override Color Tint => BSE.MaskConfigColor.Value;

		public override string ToggleLabel(IEditContext context)
		{
			if (IsOpen)
				return i18n.MaskConfigureClose;
			int count = MaskedCount(context.Mask);
			return count > 0 ? string.Format(i18n.MaskConfigureActiveFmt, count) : i18n.MaskConfigure;
		}

		public override void OnSessionStarted(IEditContext context)
		{
			_brush.Weights = context.Mask;
			_fillVersion = -1;
			_countVersion = -1;
		}

		public override void OnClosed(IEditContext context)
		{
			_brush.CancelInteraction(context);
		}

		public override void OnUpdate(IEditContext context)
		{
			_brush.Weights = context.Mask;
			_brush.Color = BSE.MaskConfigColor.Value;
			_brush.OnUpdate(context);
		}

		public override void OnViewportEvent(IEditContext context, Event e, Camera camera)
		{
			_brush.OnViewportEvent(context, e, camera);
		}

		public override void OnRender(IEditContext context)
		{
			IVertexWeights mask = context.Mask;
			if (mask != null && mask.VertexCount == context.VertexCount)
			{
				if (_fillVersion != mask.Version)
				{
					CollectMaskedFaces(context, mask);
					_fillVersion = mask.Version;
				}
				if (_fillFaces.Count > 0)
				{
					Color32 fill = BSE.MaskFillColor.Value;
					context.DrawFaces(_fillFaces, vertex =>
					{
						Color32 c = fill;
						c.a = (byte)(fill.a * mask.Get(vertex));
						return c;
					}, mask.Version);
				}
			}
			context.DrawVertexDots();
			_brush.OnRender(context);
		}

		public override void DrawPanel(IEditContext context)
		{
			if (Event.current.type == EventType.Layout)
				_layoutMode = _brush.Mode;
			if (_rightLabel == null)
				_rightLabel = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };

			GUILayout.BeginHorizontal();
			if (GUILayout.Toggle(_brush.Mode == VertexWeightBrush.Tool.Paint, new GUIContent(i18n.MaskPaint, i18n.MaskPaintTooltip), "Button"))
				_brush.Mode = VertexWeightBrush.Tool.Paint;
			if (GUILayout.Toggle(_brush.Mode == VertexWeightBrush.Tool.Select, new GUIContent(i18n.MaskSelect, i18n.MaskSelectTooltip), "Button"))
				_brush.Mode = VertexWeightBrush.Tool.Select;
			GUILayout.EndHorizontal();

			if (_layoutMode == VertexWeightBrush.Tool.Paint)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Label(string.Format(i18n.BrushRadiusFmt, context.BrushRadius.ToString("F3")));
				GUILayout.Label(i18n.ScrollHint, _rightLabel);
				GUILayout.EndHorizontal();
				context.BrushRadius = GUILayout.HorizontalSlider(context.BrushRadius, 0.001f, 0.5f);
				GUILayout.BeginHorizontal();
				GUILayout.Label(string.Format(i18n.MaskStrengthFmt, _brush.Strength.ToString("F2")));
				GUILayout.Label(i18n.MaskPaintHint, _rightLabel);
				GUILayout.EndHorizontal();
				_brush.Strength = GUILayout.HorizontalSlider(_brush.Strength, 0.01f, 1f);
				GUILayout.Label(new GUIContent(string.Format(i18n.MaskHardnessFmt, _brush.Hardness.ToString("F2")), i18n.MaskHardnessTooltip));
				_brush.Hardness = GUILayout.HorizontalSlider(_brush.Hardness, 0f, 1f);
				GUILayout.BeginHorizontal();
				if (GUILayout.Toggle(context.BrushFalloff == FalloffMode.Linear, i18n.FalloffLinear, "Button"))
					context.BrushFalloff = FalloffMode.Linear;
				if (GUILayout.Toggle(context.BrushFalloff == FalloffMode.Smooth, i18n.FalloffSmooth, "Button"))
					context.BrushFalloff = FalloffMode.Smooth;
				if (GUILayout.Toggle(context.BrushFalloff == FalloffMode.Sharp, i18n.FalloffSharp, "Button"))
					context.BrushFalloff = FalloffMode.Sharp;
				GUILayout.EndHorizontal();
			}
			else
			{
				GUILayout.Label(i18n.MaskSelectHint);
			}
			GUILayout.Space(5f);

			GUILayout.Label(string.Format(i18n.MaskCountFmt, MaskedCount(context.Mask)));
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(new GUIContent(i18n.MaskInvert, i18n.MaskInvertTooltip)))
				_brush.Invert(context);
			if (GUILayout.Button(new GUIContent(i18n.MaskClear, i18n.MaskClearTooltip)))
				_brush.Clear(context);
			GUILayout.EndHorizontal();
			if (MeshSelection.DrawLinkedControls(context))
				_brush.SelectLinked(context);
		}

		/// Faces touching a masked vertex.
		private void CollectMaskedFaces(IEditContext context, IVertexWeights mask)
		{
			_fillFaces.Clear();
			int[] triangles = context.Triangles;
			if (triangles == null)
				return;
			for (var face = 0; face < context.FaceCount; face++)
			{
				int b = face * 3;
				if (mask.Get(triangles[b]) > 0f || mask.Get(triangles[b + 1]) > 0f || mask.Get(triangles[b + 2]) > 0f)
					_fillFaces.Add(face);
			}
		}

		private int MaskedCount(IVertexWeights mask)
		{
			if (mask == null)
				return 0;
			if (mask is VertexMask vertexMask)
				return vertexMask.MaskedCount;
			if (_countVersion == mask.Version)
				return _count;
			_count = 0;
			for (var i = 0; i < mask.VertexCount; i++)
				if (mask.Get(i) > 0f)
					_count++;
			_countVersion = mask.Version;
			return _count;
		}

		private readonly VertexWeightBrush _brush = new VertexWeightBrush(null, BSE.MaskConfigColor.Value);
		private readonly List<int> _fillFaces = new List<int>();
		private VertexWeightBrush.Tool _layoutMode;
		private int _fillVersion = -1;
		private int _countVersion = -1;
		private int _count;
		private GUIStyle _rightLabel;
	}
}

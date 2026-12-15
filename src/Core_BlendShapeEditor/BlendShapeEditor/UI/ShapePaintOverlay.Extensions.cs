using System;
using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;
using Object = UnityEngine.Object;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// Panels (see EditorPanel; Mask and the mirror configuration are panels too): which one is open, and the editor
	/// as their IEditContext.
	public partial class ShapePaintOverlay : IEditContext
	{
		#region Panel lifecycle

		/// Mask and the mirror configuration first, then the registered extensions.
		private IEnumerable<EditorPanel> AllPanels
		{
			get
			{
				yield return MaskTool;
				yield return MirrorTool;
				foreach (EditorPanel panel in EditorExtensions.Panels)
					yield return panel;
			}
		}

		internal MaskPanel MaskTool => _maskPanel ?? (_maskPanel = new MaskPanel());
		internal MirrorPanel MirrorTool => _mirrorPanelTool ?? (_mirrorPanelTool = new MirrorPanel(this));

		/// The panel open in the window, if it may be open; opens and closes panels as the window's choice changes.
		private void UpdateExtensionPanel()
		{
			EditorPanel wanted = Window.IsEditMode && _session.HasTarget ? Window.ActivePanel : null;
			if (wanted != null && !Available(wanted))
				wanted = null;
			if (wanted != _openPanel)
			{
				ClosePanel();
				if (wanted != null)
				{
					_openPanel = wanted;
					wanted.IsOpen = true;
					Invoke(wanted, p => p.OnOpened(this));
				}
			}
			Window.ActivePanel = _openPanel;
			_panelTakesViewport = _openPanel != null && TakesViewport(_openPanel);
			if (_openPanel == null)
				return;
			if (_panelTakesViewport)
				UpdatePanelGizmos(_openPanel);
			Invoke(_openPanel, p => p.OnUpdate(this));
		}

		/// The panel's TakesViewport; an extension that throws there is treated as taking it, the default.
		internal bool TakesViewport(EditorPanel panel)
		{
			try
			{
				return panel.TakesViewport;
			}
			catch (Exception ex)
			{
				BSE.Logger.LogError($"Panel '{panel.Label}' failed: {ex}");
				return true;
			}
		}

		private bool Available(EditorPanel panel)
		{
			try
			{
				return panel.IsAvailable(this, out _);
			}
			catch (Exception ex)
			{
				BSE.Logger.LogError($"Panel '{panel.Label}' failed: {ex}");
				return false;
			}
		}

		private void ClosePanel()
		{
			EditorPanel panel = _openPanel;
			if (panel == null)
				return;
			EndPanelGizmoDrags(panel);
			Invoke(panel, p => p.OnClosed(this));
			panel.IsOpen = false;
			_openPanel = null;
			_panelTakesViewport = false;
			_hoverFace = -1;
			Input?.SetCameraEnabled(true);
		}

		/// Edit mode started (also after a topology change): every panel hears it, open or not.
		private void NotifySessionStarted()
		{
			foreach (EditorPanel panel in AllPanels)
				Invoke(panel, p => p.OnSessionStarted(this));
		}

		private void NotifySessionEnded()
		{
			foreach (EditorPanel panel in AllPanels)
			{
				ResetPanelGizmos(panel);
				Invoke(panel, p => p.OnSessionEnded(this));
			}
		}

		/// Calls into a panel. An extension's exception must not take the editor down with it. Gizmos created during
		/// the call belong to that panel.
		private void Invoke(EditorPanel panel, Action<EditorPanel> call)
		{
			if (panel == null)
				return;
			EditorPanel previous = _invokingPanel;
			_invokingPanel = panel;
			try
			{
				call(panel);
			}
			catch (Exception ex)
			{
				BSE.Logger.LogError($"Panel '{panel.Label}' failed: {ex}");
			}
			finally
			{
				_invokingPanel = previous;
			}
		}

		/// For the window: draws the open panel with the context set, so gizmos it creates there belong to it.
		internal void DrawOpenPanel(EditorPanel panel)
		{
			Invoke(panel, p => p.DrawPanel(this));
		}

		private bool PanelOpen => _openPanel != null;

		/// The open panel owns the viewport (see EditorPanel.TakesViewport); read once per frame when panels update.
		private bool PanelTakesViewport => _openPanel != null && _panelTakesViewport;

		/// For the window: the open panel owns the viewport, so the brush and gizmo controls are paused.
		internal EditorPanel ViewportPanel => PanelTakesViewport ? _openPanel : null;

		private void UpdatePanelHover(Ray ray)
		{
			_hoverFace = PanelTakesViewport ? _session.RaycastFace(ray, out _hoverPoint, out _hoverNormal) : -1;
		}

		/// A part's mesh replaced by someone else while it is being edited (a card reload, another plugin's mesh swap)
		/// no longer matches the session's vertex numbering or triangles; leave edit mode instead of writing into the
		/// wrong vertices or picking against stale faces.
		private bool SessionMeshesChanged()
		{
			foreach (EditPart part in _session.Parts)
			{
				Mesh mesh = part.Renderer ? MeshHelper.GetMesh(part.Renderer) : null;
				if (!mesh)
					continue;
				if (mesh.vertexCount != part.VertexCount)
				{
					BSE.Logger.LogWarning($"The mesh of '{part.Renderer.name}' changed while it was being edited; leaving edit mode");
					return true;
				}
				int meshId = mesh.GetInstanceID();
				if (meshId == part.TopologyMeshId)
					continue;
				// Replaced by a mesh with the same vertex count. Our own clones (MeshHelper) keep the triangles, so
				// only a different triangle count means the session's faces, adjacency and picking tree are stale.
				// Read once per replacement, not per frame.
				int faceCount;
				using (MeshHelper.ForceReadable())
					faceCount = mesh.triangles.Length / 3;
				if (faceCount != part.FaceCount)
				{
					BSE.Logger.LogWarning($"The triangles of '{part.Renderer.name}' changed while it was being edited; leaving edit mode");
					return true;
				}
				part.TopologyMeshId = meshId;
			}
			return false;
		}

		#endregion

		#region IEditContext: session

		IList<EditPart> IEditContext.Parts => _session.Parts;
		int IEditContext.VertexCount => _session.VertexCount;
		int IEditContext.FaceCount => _session.FaceCount;
		int[] IEditContext.Triangles => _session.RestTriangles;
		Vector3[] IEditContext.Positions => _session.Positions;
		Transform IEditContext.Space => _session.Space;
		float IEditContext.WeldRadius => BSE.WeldRadius.Value;

		int[] IEditContext.WeldedTo(int vertex)
		{
			return Window.WeldEnabled && _weldGroups.TryGetGroup(vertex, out int[] members) ? members : null;
		}

		IVertexWeights IEditContext.Mask => _session.Mask;

		bool IEditContext.IsEditingExistingShape => Window.ActiveDeformData?.EditingExistingShapeName != null;

		IList<int>[] IEditContext.FacesOfVertex
		{
			get
			{
				int[] triangles = _session.RestTriangles;
				if (_facesOfVertex != null && _facesOfVertexSource == triangles)
					return _facesOfVertex;
				var faces = new List<int>[_session.VertexCount];
				for (var v = 0; v < faces.Length; v++)
					faces[v] = new List<int>(6);
				if (triangles != null)
					for (var i = 0; i + 2 < triangles.Length; i += 3)
						for (var c = 0; c < 3; c++)
							if ((uint)triangles[i + c] < (uint)faces.Length)
								faces[triangles[i + c]].Add(i / 3);
				_facesOfVertex = faces;
				_facesOfVertexSource = triangles;
				return _facesOfVertex;
			}
		}

		#endregion

		#region IEditContext: picking

		float IEditContext.BrushRadius
		{
			get => Window.BrushRadius;
			set => Window.BrushRadius = value;
		}

		FalloffMode IEditContext.BrushFalloff
		{
			get => Window.BrushFalloff;
			set => Window.BrushFalloff = value;
		}

		float IEditContext.BrushFalloffAt(float normalizedDistance)
		{
			_session.Falloff = Window.BrushFalloff;
			return _session.CalculateFalloff(normalizedDistance);
		}

		float IEditContext.MirrorMatchTolerance => BSE.MirrorMatchTolerance.Value;

		LinkDelimit IEditContext.LinkDelimit
		{
			get => Window.LinkDelimit;
			set => Window.LinkDelimit = value;
		}

		float IEditContext.LinkMaxAngle
		{
			get => Window.LinkMaxAngle;
			set => Window.LinkMaxAngle = value;
		}
		Camera IEditContext.Camera => _camera;
		int IEditContext.HoverVertex => _hoverVertexIndex;
		bool[] IEditContext.VisibleVertices => VisibleVertexFilter();

		int IEditContext.NearestVertex(Vector3 spacePoint, float maxDistance)
		{
			if (_session.Grid == null)
				return -1;
			int best = -1;
			float bestSq = float.MaxValue;
			_session.Grid.FindVerticesInRadius(spacePoint, maxDistance, (vertex, distSq) =>
			{
				if (distSq >= bestSq)
					return;
				bestSq = distSq;
				best = vertex;
			});
			return best;
		}

		bool IEditContext.CollectBrushVertices(Ray ray, Dictionary<int, float> result, bool visibleOnly, out Vector3 hitPoint,
			out Vector3 hitNormal)
		{
			result.Clear();
			hitPoint = Vector3.zero;
			hitNormal = Vector3.up;
			float strength = _session.Strength;
			_session.Strength = 1f;
			_session.Radius = Window.BrushRadius;
			BrushResult brush = _session.BrushSelect(ray);
			_session.Strength = strength;
			if (brush == null)
				return false;
			hitPoint = brush.HitPoint;
			hitNormal = brush.HitNormal;
			CollectSurfaceRegion(brush, result, visibleOnly ? VisibleVertexFilter() : null);
			return true;
		}

		void IEditContext.CollectBrushVerticesAt(Vector3 worldPoint, Vector3 worldNormal, Dictionary<int, float> result)
		{
			result.Clear();
			if (!_session.Space)
				return;
			float strength = _session.Strength;
			_session.Strength = 1f;
			_session.Radius = Window.BrushRadius;
			BrushResult brush = _session.BrushSelectAtPoint(_session.Space.InverseTransformPoint(worldPoint), worldPoint, worldNormal);
			_session.Strength = strength;
			if (brush != null)
				CollectSurfaceRegion(brush, result);
		}

		void IEditContext.CollectVerticesInScreenRect(Camera camera, Rect screenRect, List<int> result, bool visibleOnly)
		{
			_session.CollectInScreenRect(camera, screenRect, result, visibleOnly ? VisibleVertexFilter() : null);
		}

		/// Per-vertex visibility for picking, or null when every vertex counts (vertex back-face culling off, or no
		/// visibility computed yet). Picking follows what the dots show.
		private bool[] VisibleVertexFilter()
		{
			bool cull = Window.VertexDisplayMode == ShapeEditorWindow.VertexDisplayType.BackfaceCulling;
			return cull && _vertexVisible != null && _vertexVisible.Length == _session.VertexCount ? _vertexVisible : null;
		}

		bool IEditContext.SymmetryEnabled => _symmetryEnabled;
		MirrorPlane IEditContext.Mirror => _mirrorPlane;
		int IEditContext.HoverFace => _hoverFace;
		Vector3 IEditContext.HoverPoint => _hoverPoint;
		Vector3 IEditContext.HoverNormal => _hoverNormal;

		int IEditContext.RaycastFace(Ray ray, out Vector3 point, out Vector3 normal)
		{
			return _session.RaycastFace(ray, out point, out normal);
		}

		bool[] IEditContext.VisibleFaces
		{
			get
			{
				bool cull = Window.WireframeDisplayMode == ShapeEditorWindow.WireframeDisplayType.BackfaceCulling;
				return cull && _triFrontFacing != null && _triFrontFacing.Length == _session.FaceCount ? _triFrontFacing : null;
			}
		}

		public Vector3 FaceCenter(int face)
		{
			int[] triangles = _session.RestTriangles;
			Vector3[] positions = _session.Positions;
			int b = face * 3;
			return (positions[triangles[b]] + positions[triangles[b + 1]] + positions[triangles[b + 2]]) / 3f;
		}

		int IEditContext.NearestFace(Vector3 spacePoint, float maxDistance)
		{
			if (_session.Grid == null || _session.Positions == null)
				return -1;
			IList<int>[] facesOfVertex = ((IEditContext)this).FacesOfVertex;
			int best = -1;
			float bestSq = maxDistance * maxDistance;
			_session.Grid.FindVerticesInRadius(spacePoint, maxDistance, (vertex, _) =>
			{
				foreach (int face in facesOfVertex[vertex])
				{
					float distSq = (FaceCenter(face) - spacePoint).sqrMagnitude;
					if (distSq > bestSq)
						continue;
					bestSq = distSq;
					best = face;
				}
			});
			return best;
		}

		#endregion

		#region IEditContext: input and drawing

		void IEditContext.SetCameraEnabled(bool enabled) => Input?.SetCameraEnabled(enabled);
		bool IEditContext.IsCameraControlActive => Input != null && Input.IsCamControlNow;
		Vector2 IEditContext.MouseScrollDelta => InputHelper.MouseScrollDelta;

		void IEditContext.DrawBrushCircle(Vector3 worldCenter, Vector3 worldNormal, float worldRadius, Color color)
		{
			_cursorMaterial.SetPass(0);
			GL.PushMatrix();
			GL.MultMatrix(Matrix4x4.identity);
			DrawBrushCircle(worldCenter, worldNormal, worldRadius, color);
			GL.PopMatrix();
		}

		void IEditContext.DrawScreenRect(Vector2 guiStart, Vector2 guiEnd)
		{
			_cursorMaterial.SetPass(0);
			Vector2 start = _boxStart, end = _boxEnd;
			_boxStart = guiStart;
			_boxEnd = guiEnd;
			DrawBoxSelectRect();
			_boxStart = start;
			_boxEnd = end;
		}

		void IEditContext.DrawFaces(ICollection<int> faces, Color color)
		{
			Color32 color32 = color;
			DrawPanelFaces(faces, null, 1L << 40 | (long)((uint)color32.r << 24 | (uint)color32.g << 16 | (uint)color32.b << 8 | color32.a), color32);
		}

		void IEditContext.DrawFaces(ICollection<int> faces, Func<int, Color32> vertexColor, int colorsVersion)
		{
			if (vertexColor == null)
				return;
			long key = 2L << 40 | (uint)colorsVersion;
			DrawPanelFaces(faces, vertexColor, key, default(Color32));
		}

		void IEditContext.DrawVertexDots(ICollection<int> highlighted)
		{
			if (_wireVerts == null || !_cursorMaterial)
				return;
			_panelDotHighlights = highlighted;
			_cursorMaterial.SetPass(0);
			GL.PushMatrix();
			GL.MultMatrix(Matrix4x4.identity);
			DrawVertexDots(_camera);
			GL.PopMatrix();
			_panelDotHighlights = null;
		}

		/// Shades `faces` with either one colour or a colour per vertex (blended across each face). The colours are
		/// re-uploaded only when `colorsKey` changes.
		private void DrawPanelFaces(ICollection<int> faces, Func<int, Color32> vertexColor, long colorsKey, Color32 uniform)
		{
			int[] triangles = _session.RestTriangles;
			IList<EditPart> parts = _session.Parts;
			if (faces == null || faces.Count == 0 || Window.OverlayHide || triangles == null || _wireVerts == null
			    || _wireVerts.Length != _session.VertexCount)
				return;
			bool[] visible = ((IEditContext)this).VisibleFaces;

			// Each call of a frame has its own meshes, so several fills don't keep re-uploading each other's colours
			while (_panelFills.Count <= _panelFillCalls)
				_panelFills.Add(new List<PanelFillPart>());
			List<PanelFillPart> fills = _panelFills[_panelFillCalls++];
			while (fills.Count < parts.Count)
				fills.Add(new PanelFillPart());
			foreach (PanelFillPart fill in fills)
				fill.Indices.Clear();
			int[] partOf = _session.PartIndexOfVertex;
			foreach (int face in faces)
			{
				if ((uint)face >= (uint)_session.FaceCount || (visible != null && !visible[face]))
					continue;
				int b = face * 3;
				int p = partOf[triangles[b]];
				int offset = parts[p].Offset;
				List<int> indices = fills[p].Indices;
				indices.Add(triangles[b] - offset);
				indices.Add(triangles[b + 1] - offset);
				indices.Add(triangles[b + 2] - offset);
			}

			_cursorMaterial.SetPass(0);
			for (var p = 0; p < parts.Count; p++)
			{
				PanelFillPart fill = fills[p];
				if (fill.Indices.Count == 0)
					continue;
				int vertexCount = parts[p].VertexCount;
				if (!fill.Mesh)
				{
					fill.Mesh = new Mesh();
					fill.Mesh.MarkDynamic();
				}
				if (fill.Verts == null || fill.Verts.Length != vertexCount)
				{
					fill.Mesh.Clear();
					fill.Verts = new Vector3[vertexCount];
					fill.Colors = new Color32[vertexCount];
					fill.ColorsKey = 0;
					MeshHelper.FitIndexFormat(fill.Mesh, vertexCount);
				}
				if (fill.ColorsKey != colorsKey)
				{
					int offset = parts[p].Offset;
					for (var i = 0; i < fill.Colors.Length; i++)
						fill.Colors[i] = vertexColor != null ? vertexColor(offset + i) : uniform;
					fill.ColorsKey = colorsKey;
				}
				Array.Copy(_wireVerts, parts[p].Offset, fill.Verts, 0, vertexCount);
				fill.Mesh.vertices = fill.Verts;
				fill.Mesh.colors32 = fill.Colors;
				if (fill.IndexArray == null || fill.IndexArray.Length != fill.Indices.Count)
					fill.IndexArray = new int[fill.Indices.Count];
				fill.Indices.CopyTo(fill.IndexArray);
				fill.Mesh.SetIndices(fill.IndexArray, MeshTopology.Triangles, 0);
				Graphics.DrawMeshNow(fill.Mesh, Matrix4x4.identity);
			}
		}

		private void DestroyPanelFill()
		{
			foreach (List<PanelFillPart> fills in _panelFills)
				foreach (PanelFillPart fill in fills)
					if (fill.Mesh)
						Destroy(fill.Mesh);
			_panelFills.Clear();
		}

		void IEditContext.PushUndo(IUndoEntry entry)
		{
			if (entry == null || _undoStack == null)
				return;
			_undoStack.Push(entry);
			StudioUndoBridge.PushDummy(this);
		}

		#endregion

		#region IEditContext: topology

		Dictionary<Renderer, IVertexRemap> IEditContext.ChangeTopology(IList<Renderer> renderers,
			Func<Renderer, IVertexRemap> change)
		{
			if (!_session.HasTarget || renderers == null || change == null || Window.ActiveDeformData?.EditingExistingShapeName != null)
				return null;

			var sessionRenderers = new List<Renderer>();
			var oldOffsets = new List<int>();
			var oldCounts = new List<int>();
			foreach (EditPart part in _session.Parts)
			{
				sessionRenderers.Add(part.Renderer);
				oldOffsets.Add(part.Offset);
				oldCounts.Add(part.VertexCount);
			}
			float[] mask = _session.Mask.Snapshot();
			var selected = new float[_session.VertexCount];
			foreach (int vertex in _session.SelectedVertices)
				if ((uint)vertex < (uint)selected.Length)
					selected[vertex] = 1f;

			_keepPanelOpen = true;
			var maps = new Dictionary<Renderer, IVertexRemap>();
			try
			{
				DoExitEditMode();
				foreach (Renderer renderer in renderers)
				{
					if (!renderer)
						continue;
					IVertexRemap map;
					try
					{
						map = change(renderer);
					}
					catch (Exception ex)
					{
						BSE.Logger.LogError($"Changing the mesh of '{renderer.name}' failed: {ex}");
						continue;
					}
					if (map == null)
						continue;
					maps[renderer] = map;
					renderer.TryGetOwningController(out Object controller);
					if (controller is BlendShapeEditorCharaController chara)
						chara.RemapLayers(renderer, map);
					else if (controller is BlendShapeEditorItemController item)
						item.RemapLayers(renderer, map);
				}

				EnterEditMode(new List<Renderer>(sessionRenderers));
			}
			finally
			{
				_keepPanelOpen = false;
			}
			if (!_session.HasTarget || _session.Parts.Count != sessionRenderers.Count)
				return maps;

			// The parts come back in the same (path) order; carry the mask and the gizmo selection part by part.
			for (var p = 0; p < _session.Parts.Count; p++)
			{
				EditPart part = _session.Parts[p];
				maps.TryGetValue(part.Renderer, out IVertexRemap map);
				float[] partMask = Slice(mask, oldOffsets[p], oldCounts[p], map);
				float[] partSelected = Slice(selected, oldOffsets[p], oldCounts[p], map);
				if (partMask == null || partMask.Length != part.VertexCount)
					continue;
				for (var i = 0; i < part.VertexCount; i++)
				{
					if (partMask[i] > 0f)
						_session.Mask.Set(part.Offset + i, partMask[i]);
					// a new vertex is selected when everything it was made from was
					if (partSelected != null && partSelected[i] >= 0.999f)
						_session.SelectedVertices.Add(part.Offset + i);
				}
			}
			_wireColorsDirty = true;
			return maps;
		}

		private static float[] Slice(float[] values, int offset, int count, IVertexRemap map)
		{
			if (values == null || offset + count > values.Length)
				return null;
			var slice = new float[count];
			Array.Copy(values, offset, slice, 0, count);
			return map == null ? slice : map.Remap(slice);
		}

		#endregion

		private EditorPanel _openPanel;
		private bool _panelTakesViewport;
		private EditorPanel _invokingPanel;
		private MaskPanel _maskPanel;
		private MirrorPanel _mirrorPanelTool;
		private ICollection<int> _panelDotHighlights;
		private bool _keepPanelOpen;
		private int _hoverFace = -1;
		private Vector3 _hoverPoint;
		private Vector3 _hoverNormal;
		private List<int>[] _facesOfVertex;
		private int[] _facesOfVertexSource;
		private readonly List<List<PanelFillPart>> _panelFills = new List<List<PanelFillPart>>();
		private int _panelFillCalls;

		private class PanelFillPart
		{
			public Mesh Mesh;
			public Vector3[] Verts;
			public Color32[] Colors;
			public long ColorsKey;
			public int[] IndexArray;
			public readonly List<int> Indices = new List<int>();
		}
	}
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Api
{
	/// What a panel sees of the edit session, and the editor services it may use.
	/// Vertices and faces are numbered across all edited renderers: a part's vertices are [Offset, Offset + VertexCount),
	/// its faces [FaceOffset, FaceOffset + FaceCount), each part's submeshes back to back.
	public interface IEditContext
	{
		#region Session

		/// The renderers being edited (empty outside edit mode).
		IList<EditPart> Parts { get; }

		int VertexCount { get; }
		int FaceCount { get; }

		/// The bind-pose triangles of all parts in global vertex indices (FaceCount * 3 entries).
		int[] Triangles { get; }

		/// Current (deformed, posed) positions in the space of <see cref="Space"/>.
		Vector3[] Positions { get; }

		Transform Space { get; }

		/// Vertices welded to `vertex` (a seam), including itself; null when it has none or welding is off.
		int[] WeldedTo(int vertex);

		/// How close vertices must be to count as one spot on a seam.
		float WeldRadius { get; }

		/// The faces using each vertex. Built on first use for the current session.
		IList<int>[] FacesOfVertex { get; }

		/// Whether a layer stack is being edited as an existing blendshape (it is tied to that shape's vertex layout).
		bool IsEditingExistingShape { get; }

		/// Frozen vertices: tools scale what they do to a vertex by 1 - its weight. Edit it through a VertexWeightBrush
		/// or Set; changes made outside an undo entry can't be undone.
		IVertexWeights Mask { get; }

		#endregion

		#region Brush settings

		/// The brush radius shared by all brushes, in world units.
		float BrushRadius { get; set; }

		/// The falloff shared by all brushes.
		FalloffMode BrushFalloff { get; set; }

		/// The shared falloff at a distance from the brush centre (0 centre, 1 rim): 1 down to 0.
		float BrushFalloffAt(float normalizedDistance);

		/// Whether symmetry is on, and the plane it mirrors across.
		bool SymmetryEnabled { get; }
		MirrorPlane Mirror { get; }

		/// How far from a mirrored position its partner vertex may be.
		float MirrorMatchTolerance { get; }

		/// Where linked selections stop (<see cref="MeshSelection"/>), shared by all tools.
		LinkDelimit LinkDelimit { get; set; }

		/// The bend in degrees a linked selection stops at with <see cref="Api.LinkDelimit.Angle"/>.
		float LinkMaxAngle { get; set; }

		#endregion

		#region Picking

		Camera Camera { get; }

		/// The surface under the mouse this frame (face -1 when there is none, or the mouse is over the window).
		int HoverFace { get; }
		Vector3 HoverPoint { get; }
		Vector3 HoverNormal { get; }

		/// The visible vertex nearest the mouse within a few pixels, or -1.
		int HoverVertex { get; }

		/// The face under a ray, or -1.
		int RaycastFace(Ray ray, out Vector3 point, out Vector3 normal);

		/// Faces drawn front-facing this frame, or null when the wireframe doesn't cull back faces.
		bool[] VisibleFaces { get; }

		/// Vertices shown this frame, or null when back-facing vertices are not hidden.
		bool[] VisibleVertices { get; }

		/// Centre of a face in the space of <see cref="Space"/>.
		Vector3 FaceCenter(int face);

		/// The face nearest a point in the space of <see cref="Space"/> within `maxDistance`, or -1.
		int NearestFace(Vector3 spacePoint, float maxDistance);

		/// The vertex nearest a point in the space of <see cref="Space"/> within `maxDistance`, or -1.
		int NearestVertex(Vector3 spacePoint, float maxDistance);

		/// The vertices under the brush at a ray: the connected surface around the hit, within the brush radius,
		/// with the brush falloff as value. False when the ray hits nothing.
		bool CollectBrushVertices(Ray ray, Dictionary<int, float> result, bool visibleOnly, out Vector3 hitPoint, out Vector3 hitNormal);

		/// The same around a world point, e.g. the mirrored hit point. No visibility filter.
		void CollectBrushVerticesAt(Vector3 worldPoint, Vector3 worldNormal, Dictionary<int, float> result);

		/// Vertices projected into a screen-space rectangle (Y up).
		void CollectVerticesInScreenRect(Camera camera, Rect screenRect, List<int> result, bool visibleOnly);

		#endregion

		#region Input and drawing

		/// Turns the game's camera control off while a drag of the panel's own is in progress.
		void SetCameraEnabled(bool enabled);

		bool IsCameraControlActive { get; }

		Vector2 MouseScrollDelta { get; }

		/// Draws a brush ring (call from OnRender).
		void DrawBrushCircle(Vector3 worldCenter, Vector3 worldNormal, float worldRadius, Color color);

		/// Draws a selection rectangle between two GUI-space points (call from OnRender).
		void DrawScreenRect(Vector2 guiStart, Vector2 guiEnd);

		/// Shades faces in one colour like the mask fill: through other geometry, back faces skipped when the
		/// wireframe culls them (call from OnRender).
		void DrawFaces(ICollection<int> faces, Color color);

		/// The same with a colour per vertex, blended across each face. `colorsVersion` tells when the colours changed;
		/// they are only asked for again then.
		void DrawFaces(ICollection<int> faces, Func<int, Color32> vertexColor, int colorsVersion);

		/// The editor's vertex dots (hover, weld and mask shading), with `highlighted` drawn larger in the pick colour.
		void DrawVertexDots(ICollection<int> highlighted = null);

		#endregion

		#region Gizmos

		/// A transform handle the calling panel places. It is active and drawn while that panel is open.
		/// Create it once (e.g. in OnSessionStarted or OnOpened), not every frame.
		IGizmo CreateGizmo();

		/// The editor's vertex gizmo, driving `target` instead of the active layer. Active while the calling panel is open.
		IVertexGizmo CreateVertexGizmo(IVertexDisplacementTarget target);

		#endregion

		/// Adds a step to the editor's undo history (Ctrl+Z, and Studio's undo).
		void PushUndo(IUndoEntry entry);

		/// Changes the mesh of some of the edited renderers. Leaves edit mode, calls `change` for every renderer, and
		/// comes back with the layers, the mask and the gizmo selection carried over by the returned maps (null: the
		/// renderer was not changed). Stored layer stacks of those renderers are carried over too. The undo history starts
		/// over. Call it from OnUpdate. Returns the maps by renderer, or null when the session could not be left.
		Dictionary<Renderer, IVertexRemap> ChangeTopology(IList<Renderer> renderers, Func<Renderer, IVertexRemap> change);
	}

	/// How the vertices of a mesh map onto the vertices of its changed version, for carrying per-vertex data over.
	public interface IVertexRemap
	{
		int SourceVertexCount { get; }
		int ResultVertexCount { get; }

		/// Per-vertex values of the source mesh, carried to the result. Null when the length does not match.
		Vector3[] Remap(Vector3[] source);

		float[] Remap(float[] source);
	}
}

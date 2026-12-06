using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Reads and replaces the mesh a renderer draws, for both skinned and static renderers.
	internal static class RendererMesh
	{
		public static Mesh Get(Renderer renderer)
		{
			var skinned = renderer as SkinnedMeshRenderer;
			if (skinned)
				return skinned.sharedMesh;
			var filter = renderer ? renderer.GetComponent<MeshFilter>() : null;
			return filter ? filter.sharedMesh : null;
		}

		public static void Set(Renderer renderer, Mesh mesh)
		{
			var skinned = renderer as SkinnedMeshRenderer;
			if (skinned)
			{
				// Detaching first makes the renderer drop its cached skinning buffers sized for the old mesh.
				skinned.sharedMesh = null;
				skinned.sharedMesh = mesh;
				return;
			}
			renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
		}
	}
}

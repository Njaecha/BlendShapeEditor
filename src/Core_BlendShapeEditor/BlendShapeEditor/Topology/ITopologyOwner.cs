using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// A character or studio item whose meshes can be subdivided and which stores the record of it.
	public interface ITopologyOwner
	{
		Transform RootTransform { get; }

		SubdivisionData Subdivisions { get; }

		/// Whether this owner's renderer may be subdivided, and why not if it may not.
		bool CanSubdivide(Renderer renderer, out string reason);

		/// Brings sculpt layers that were laid out for the old mesh up to the new vertex count. Returns how
		/// many multi-renderer layer stacks had to be dropped because their layout cannot be carried over.
		int RemapLayers(string rendererPath, SubdivisionResult result);
	}

	internal static class TopologyOwners
	{
		public static ITopologyOwner Find(Transform root)
		{
			if (!root)
				return null;
			ITopologyOwner owner = root.GetComponent<BlendShapeEditorCharaController>();
			return owner ?? root.GetComponent<BlendShapeEditorItemController>();
		}
	}
}

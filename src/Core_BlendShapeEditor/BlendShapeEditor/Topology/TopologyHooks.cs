using HarmonyLib;
using UnityEngine;
using BSC = BlendshapeCreator.BlendshapeCreator;

namespace BlendShapeEditor.Topology
{
	/// BlendshapeCreator loads every saved shape onto a renderer's mesh whenever a character or item is
	/// (re)loaded. Shapes only fit once the mesh has its saved subdivision, so the subdivision is replayed
	/// immediately before that happens, in every path BlendshapeCreator uses.
	[HarmonyPatch(typeof(BSC.OCIBlendShapeData), nameof(BSC.OCIBlendShapeData.ReloadBlendShapes))]
	internal static class TopologyHooks
	{
		[HarmonyPrefix]
		private static void ReplaySubdivisions(Transform rendererPathRootTransform)
		{
			ITopologyOwner owner = TopologyOwners.Find(rendererPathRootTransform);
			if (owner != null && !owner.Subdivisions.IsEmpty)
				TopologyReplay.Run(owner.RootTransform, owner.Subdivisions);
		}
	}
}

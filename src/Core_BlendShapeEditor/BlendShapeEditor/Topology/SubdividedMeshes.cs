using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Remembers which meshes this plugin built so that a replaced one can be destroyed instead of leaking,
	/// without ever destroying a mesh the game or another plugin still owns.
	internal static class SubdividedMeshes
	{
		public static void Register(Mesh mesh)
		{
			Owned.Add(mesh.GetInstanceID());
		}

		/// Destroys `mesh` if this plugin built it. Anything else is left alone.
		public static void Release(Mesh mesh)
		{
			if (!mesh || !Owned.Remove(mesh.GetInstanceID()))
				return;
			Object.Destroy(mesh);
		}

		private static readonly HashSet<int> Owned = new HashSet<int>();
	}
}

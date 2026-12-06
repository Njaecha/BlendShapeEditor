using System;
using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	public static class FaceSelector
	{
		/// Faces whose three corners are all flagged, in face order. `triangles` is the mesh's triangle list
		/// with all submeshes concatenated, which is the numbering FaceSelection uses.
		public static int[] FromVertices(int[] triangles, bool[] flaggedVertices)
		{
			return FromVertices(triangles, vertex => flaggedVertices[vertex]);
		}

		public static int[] FromVertices(int[] triangles, Func<int, bool> isFlagged)
		{
			var faces = new List<int>();
			for (int corner = 0, face = 0; corner + 2 < triangles.Length; corner += 3, face++)
			{
				if (isFlagged(triangles[corner]) && isFlagged(triangles[corner + 1]) && isFlagged(triangles[corner + 2]))
					faces.Add(face);
			}
			return faces.ToArray();
		}
	}
}

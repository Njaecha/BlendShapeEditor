using System.Collections.Generic;
using UnityEngine;
using BSC = BlendshapeCreator.BlendshapeCreator;

namespace BlendShapeEditor.Topology
{
	/// BlendshapeCreator stores each shape as one delta per vertex of the mesh it was made on and silently
	/// skips any shape whose length no longer matches. After a subdivision the stored shapes must therefore
	/// grow with the mesh, or they would stop loading.
	internal static class BscRecordMigrator
	{
		/// Returns how many shapes were widened.
		public static int Migrate(BSC.OCIBlendShapeData data, string rendererPath, SubdivisionResult result)
		{
			if (data == null)
				return 0;

			var migrated = 0;
			foreach (BSC.BlendShape shape in data.blendShapes)
			{
				if (shape.rendererPath != rendererPath)
					continue;
				shape.deltaVertices = Expand(shape.deltaVertices, result);
				shape.deltaNormals = Expand(shape.deltaNormals, result);
				shape.deltaTangents = Expand(shape.deltaTangents, result);
				shape.deltaVerticesOriginal = Expand(shape.deltaVerticesOriginal, result);
				shape.deltaNormalsOrignal = Expand(shape.deltaNormalsOrignal, result);
				shape.deltaTangentsOriginal = Expand(shape.deltaTangentsOriginal, result);
				migrated++;
			}

			if (migrated > 0)
				data.UpdateDataSize();
			return migrated;
		}

		/// A string that is absent, or does not match the old mesh, is left exactly as it was.
		private static string Expand(string encoded, SubdivisionResult result)
		{
			if (string.IsNullOrEmpty(encoded))
				return encoded;
			Vector3[] expanded = result.Expand(BSC.Vector3Array.FromString(encoded));
			return expanded == null ? encoded : BSC.Vector3Array.ToString(expanded);
		}
	}
}

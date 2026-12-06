using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Topology
{
	public struct SubdivisionPreviewResult
	{
		/// Vertices the mesh would have afterwards. When the ceiling is exceeded, how many the refused level needed.
		public int VertexCount;

		public bool WithinCeiling;
	}

	/// Predicts what a subdivision would do to the vertex count without touching the real mesh.
	public static class SubdivisionPreview
	{
		/// `positions` are the mesh's vertex positions: where seams are is part of what gets split.
		public static SubdivisionPreviewResult Measure(Vector3[] positions, int[] triangles, int[] faces, int levels,
			int ceiling, float weldTolerance)
		{
			var shape = new MeshData { Vertices = positions, Submeshes = new[] { triangles } };
			var plan = new List<FaceSelection>(levels) { FaceSelection.FromSortedUnique(faces) };
			for (var level = 1; level < levels; level++)
				plan.Add(FaceSelection.Inherited);

			SubdivisionResult result = SubdivisionPipeline.Run(shape, plan, ceiling, weldTolerance, out string _, out int resultCount);
			return new SubdivisionPreviewResult { VertexCount = resultCount, WithinCeiling = result != null };
		}
	}
}

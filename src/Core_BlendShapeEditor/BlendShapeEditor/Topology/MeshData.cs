using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Plain-array snapshot of a triangle mesh, free of any Unity object so the subdivision logic stays
	/// deterministic and testable. Optional attribute arrays are null when the source mesh lacks them.
	public sealed class MeshData
	{
		public const int UvChannelCount = 4;

		public Vector3[] Vertices;
		public Vector3[] Normals;
		public Vector4[] Tangents;
		public Color32[] Colors;
		public BoneWeight[] BoneWeights;
		public readonly Vector2[][] Uvs = new Vector2[UvChannelCount][];

		/// Triangle indices, one array per submesh. Faces are numbered across submeshes in this order.
		public int[][] Submeshes;

		public int VertexCount => Vertices.Length;

		public int TriangleCount
		{
			get
			{
				var total = 0;
				foreach (int[] indices in Submeshes)
					total += indices.Length / 3;
				return total;
			}
		}
	}
}

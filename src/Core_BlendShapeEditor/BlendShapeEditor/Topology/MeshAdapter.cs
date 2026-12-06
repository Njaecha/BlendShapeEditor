using UnityEngine;
#if KKS
using UnityEngine.Rendering;
#endif

namespace BlendShapeEditor.Topology
{
	/// Moves meshes in and out of MeshData and rebuilds them with their blendshapes carried across.
	public static class MeshAdapter
	{
		public static bool TryRead(Mesh mesh, out MeshData data, out string failure)
		{
			data = null;
			failure = null;
			if (!mesh)
			{
				failure = "The renderer has no mesh.";
				return false;
			}
			if (!mesh.isReadable)
			{
				failure = "The mesh '" + mesh.name + "' is not readable.";
				return false;
			}

			var submeshes = new int[mesh.subMeshCount][];
			for (var i = 0; i < submeshes.Length; i++)
			{
				if (mesh.GetTopology(i) != MeshTopology.Triangles)
				{
					failure = "Submesh " + i + " of '" + mesh.name + "' is not made of triangles.";
					return false;
				}
				submeshes[i] = mesh.GetTriangles(i);
			}

			int vertexCount = mesh.vertexCount;
			data = new MeshData
			{
				Vertices = mesh.vertices,
				Normals = SameLength(mesh.normals, vertexCount),
				Tangents = SameLength(mesh.tangents, vertexCount),
				Colors = SameLength(mesh.colors32, vertexCount),
				BoneWeights = SameLength(mesh.boneWeights, vertexCount),
				Submeshes = submeshes
			};
			data.Uvs[0] = SameLength(mesh.uv, vertexCount);
			data.Uvs[1] = SameLength(mesh.uv2, vertexCount);
			data.Uvs[2] = SameLength(mesh.uv3, vertexCount);
			data.Uvs[3] = SameLength(mesh.uv4, vertexCount);
			return true;
		}

		/// Builds the subdivided mesh. `source` supplies everything that is not per-vertex data: name, bounds,
		/// bind poses and the blendshapes, whose deltas are expanded to the new vertex count so existing
		/// shapes keep working on the denser mesh.
		public static Mesh Build(Mesh source, SubdivisionResult result)
		{
			MeshData data = result.Mesh;
			var mesh = new Mesh { name = source.name };
#if KKS
			mesh.indexFormat = data.VertexCount > TopologyLimits.KkVertexCeiling ? IndexFormat.UInt32 : IndexFormat.UInt16;
#else
			// Runtime meshes handed to a skinned renderer can come out shattered on Unity 5.6; BlendshapeCreator
			// hit this when converting meshes and fixed it with the same hint.
			mesh.MarkDynamic();
#endif
			mesh.vertices = data.Vertices;
			if (data.Normals != null) mesh.normals = data.Normals;
			if (data.Tangents != null) mesh.tangents = data.Tangents;
			if (data.Colors != null) mesh.colors32 = data.Colors;
			if (data.BoneWeights != null) mesh.boneWeights = data.BoneWeights;
			if (data.Uvs[0] != null) mesh.uv = data.Uvs[0];
			if (data.Uvs[1] != null) mesh.uv2 = data.Uvs[1];
			if (data.Uvs[2] != null) mesh.uv3 = data.Uvs[2];
			if (data.Uvs[3] != null) mesh.uv4 = data.Uvs[3];

			mesh.bindposes = source.bindposes;
			mesh.subMeshCount = data.Submeshes.Length;
			for (var i = 0; i < data.Submeshes.Length; i++)
				mesh.SetTriangles(data.Submeshes[i], i);
			mesh.bounds = source.bounds;

			CopyBlendShapes(source, mesh, result);
			return mesh;
		}

		private static void CopyBlendShapes(Mesh source, Mesh target, SubdivisionResult result)
		{
			if (source.blendShapeCount == 0)
				return;

			int vertexCount = source.vertexCount;
			var deltaVertices = new Vector3[vertexCount];
			var deltaNormals = new Vector3[vertexCount];
			var deltaTangents = new Vector3[vertexCount];
			for (var shape = 0; shape < source.blendShapeCount; shape++)
			{
				string name = source.GetBlendShapeName(shape);
				for (var frame = 0; frame < source.GetBlendShapeFrameCount(shape); frame++)
				{
					source.GetBlendShapeFrameVertices(shape, frame, deltaVertices, deltaNormals, deltaTangents);
					target.AddBlendShapeFrame(name, source.GetBlendShapeFrameWeight(shape, frame),
						result.Expand(deltaVertices), result.Expand(deltaNormals), result.Expand(deltaTangents));
				}
			}
		}

		private static T[] SameLength<T>(T[] array, int length)
		{
			return array != null && array.Length == length ? array : null;
		}
	}
}

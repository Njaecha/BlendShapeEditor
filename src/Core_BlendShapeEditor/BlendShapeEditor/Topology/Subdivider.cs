using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Midpoint subdivision: every selected triangle is split into four by joining its edge midpoints, and
	/// neighbouring triangles that share a split edge are split just enough to stay crack-free. Vertices are
	/// never moved, so the surface looks exactly as before and only gains resolution.
	///
	/// Both steps are pure functions of their inputs and depend on no hashing or iteration order beyond the
	/// mesh's own face order, which is what makes replaying a saved selection reproduce the same mesh.
	public static class Subdivider
	{
		private const int Edge01 = 1;
		private const int Edge12 = 2;
		private const int Edge20 = 4;

		/// Null `selectedFaces` selects every face. `weldIds` (from WeldMap) lets the split follow seams: an edge
		/// whose twin lies across a seam is split too, so the vertices created on either side land on the same
		/// spot and stay pairable. Pass null to split only the selected faces' own edges.
		public static SubdivisionPlan Plan(MeshData mesh, int[] selectedFaces, int[] weldIds = null)
		{
			int triangleCount = mesh.TriangleCount;
			bool[] selected = BuildSelectionMask(selectedFaces, triangleCount);

			int expectedMidpoints = CountSelected(selected) * 3 / 2 + 16;
			var midpoints = new Dictionary<long, int>(expectedMidpoints, EdgeKey.Comparer);
			var parentA = new List<int>(expectedMidpoints);
			var parentB = new List<int>(expectedMidpoints);
			CreateMidpoints(mesh, selected, midpoints, parentA, parentB);
			if (weldIds != null)
				SplitAcrossSeams(mesh, weldIds, midpoints, parentA, parentB);

			var childFaces = new List<int>();
			var resultCounts = new int[mesh.Submeshes.Length];
			var face = 0;
			var outputFace = 0;
			for (var s = 0; s < mesh.Submeshes.Length; s++)
			{
				int[] indices = mesh.Submeshes[s];
				for (var i = 0; i < indices.Length; i += 3)
				{
					int splitEdges = CountBits(SplitMask(midpoints, indices[i], indices[i + 1], indices[i + 2]));
					int produced = splitEdges + 1;
					if (selected[face])
						for (var child = 0; child < produced; child++)
							childFaces.Add(outputFace + child);

					resultCounts[s] += produced;
					outputFace += produced;
					face++;
				}
			}

			return new SubdivisionPlan(mesh.VertexCount, triangleCount, parentA.ToArray(), parentB.ToArray(),
				midpoints, resultCounts, childFaces.ToArray());
		}

		public static MeshData Apply(MeshData source, SubdivisionPlan plan)
		{
			if (source.VertexCount != plan.SourceVertexCount)
				throw new ArgumentException("The plan was made for a different mesh.", nameof(plan));

			var result = new MeshData
			{
				Vertices = Grow(source.Vertices, plan),
				Normals = Grow(source.Normals, plan),
				Tangents = Grow(source.Tangents, plan),
				Colors = Grow(source.Colors, plan),
				BoneWeights = Grow(source.BoneWeights, plan),
				Submeshes = new int[source.Submeshes.Length][]
			};
			for (var channel = 0; channel < MeshData.UvChannelCount; channel++)
				result.Uvs[channel] = Grow(source.Uvs[channel], plan);

			FillMidpoints(result, plan);
			EmitTriangles(source, plan, result);
			return result;
		}

		private static int CountSelected(bool[] selected)
		{
			var count = 0;
			foreach (bool face in selected)
				if (face)
					count++;
			return count;
		}

		private static bool[] BuildSelectionMask(int[] selectedFaces, int triangleCount)
		{
			var selected = new bool[triangleCount];
			if (selectedFaces == null)
			{
				for (var i = 0; i < selected.Length; i++)
					selected[i] = true;
				return selected;
			}

			foreach (int face in selectedFaces)
			{
				if (face < 0 || face >= triangleCount)
					throw new ArgumentOutOfRangeException(nameof(selectedFaces), "Face " + face + " is outside the mesh.");
				selected[face] = true;
			}
			return selected;
		}

		/// Midpoints are numbered by first appearance while walking the selected faces in order, so the
		/// numbering is fixed by the mesh and the selection alone.
		private static void CreateMidpoints(MeshData mesh, bool[] selected, Dictionary<long, int> midpoints,
			List<int> parentA, List<int> parentB)
		{
			var next = mesh.VertexCount;
			var face = 0;
			foreach (int[] indices in mesh.Submeshes)
			{
				for (var i = 0; i < indices.Length; i += 3, face++)
				{
					if (!selected[face]) continue;
					int v0 = indices[i], v1 = indices[i + 1], v2 = indices[i + 2];
					next = AddMidpoint(v0, v1, next, midpoints, parentA, parentB);
					next = AddMidpoint(v1, v2, next, midpoints, parentA, parentB);
					next = AddMidpoint(v2, v0, next, midpoints, parentA, parentB);
				}
			}
		}

		/// An edge split on one side of a seam leaves the matching edge on the other side without a midpoint, and
		/// the new vertex would have nothing to weld to. Every edge that connects the same two welded spots as a
		/// split edge is therefore split as well; the faces behind it are cut only along that one edge.
		private static void SplitAcrossSeams(MeshData mesh, int[] weldIds, Dictionary<long, int> midpoints,
			List<int> parentA, List<int> parentB)
		{
			var splitSpots = new HashSet<long>(EdgeKey.Comparer);
			for (var i = 0; i < parentA.Count; i++)
				splitSpots.Add(EdgeKey.Of(weldIds[parentA[i]], weldIds[parentB[i]]));

			var next = mesh.VertexCount + parentA.Count;
			foreach (int[] indices in mesh.Submeshes)
			{
				for (var i = 0; i < indices.Length; i += 3)
				{
					int v0 = indices[i], v1 = indices[i + 1], v2 = indices[i + 2];
					next = SplitIfTwin(v0, v1, next, weldIds, splitSpots, midpoints, parentA, parentB);
					next = SplitIfTwin(v1, v2, next, weldIds, splitSpots, midpoints, parentA, parentB);
					next = SplitIfTwin(v2, v0, next, weldIds, splitSpots, midpoints, parentA, parentB);
				}
			}
		}

		private static int SplitIfTwin(int a, int b, int next, int[] weldIds, HashSet<long> splitSpots,
			Dictionary<long, int> midpoints, List<int> parentA, List<int> parentB)
		{
			int spotA = weldIds[a], spotB = weldIds[b];
			if (spotA == spotB || !splitSpots.Contains(EdgeKey.Of(spotA, spotB)))
				return next;
			return AddMidpoint(a, b, next, midpoints, parentA, parentB);
		}

		private static int AddMidpoint(int a, int b, int next, Dictionary<long, int> midpoints, List<int> parentA,
			List<int> parentB)
		{
			long key = EdgeKey.Of(a, b);
			if (midpoints.ContainsKey(key))
				return next;

			midpoints.Add(key, next);
			parentA.Add(a < b ? a : b);
			parentB.Add(a < b ? b : a);
			return next + 1;
		}

		private static int SplitMask(Dictionary<long, int> midpoints, int v0, int v1, int v2)
		{
			var mask = 0;
			if (midpoints.ContainsKey(EdgeKey.Of(v0, v1))) mask |= Edge01;
			if (midpoints.ContainsKey(EdgeKey.Of(v1, v2))) mask |= Edge12;
			if (midpoints.ContainsKey(EdgeKey.Of(v2, v0))) mask |= Edge20;
			return mask;
		}

		private static int CountBits(int mask)
		{
			return (mask & Edge01) + ((mask & Edge12) >> 1) + ((mask & Edge20) >> 2);
		}

		private static void FillMidpoints(MeshData mesh, SubdivisionPlan plan)
		{
			int offset = plan.SourceVertexCount;
			for (var i = 0; i < plan.NewVertexCount; i++)
			{
				int a = plan.ParentA[i], b = plan.ParentB[i], target = offset + i;
				mesh.Vertices[target] = (mesh.Vertices[a] + mesh.Vertices[b]) * 0.5f;
				if (mesh.Normals != null)
					mesh.Normals[target] = VertexBlend.BlendNormal(mesh.Normals[a], mesh.Normals[b]);
				if (mesh.Tangents != null)
					mesh.Tangents[target] = VertexBlend.BlendTangent(mesh.Tangents[a], mesh.Tangents[b]);
				if (mesh.Colors != null)
					mesh.Colors[target] = VertexBlend.BlendColor(mesh.Colors[a], mesh.Colors[b]);
				if (mesh.BoneWeights != null)
					mesh.BoneWeights[target] = VertexBlend.BlendBoneWeight(mesh.BoneWeights[a], mesh.BoneWeights[b]);
				foreach (Vector2[] uv in mesh.Uvs)
					if (uv != null)
						uv[target] = (uv[a] + uv[b]) * 0.5f;
			}
		}

		private static void EmitTriangles(MeshData source, SubdivisionPlan plan, MeshData result)
		{
			for (var s = 0; s < source.Submeshes.Length; s++)
			{
				int[] from = source.Submeshes[s];
				var to = new int[plan.ResultSubmeshTriangleCounts[s] * 3];
				var write = 0;
				for (var i = 0; i < from.Length; i += 3)
				{
					int v0 = from[i], v1 = from[i + 1], v2 = from[i + 2];
					write = EmitFace(to, write, v0, v1, v2, plan.MidpointOf(v0, v1), plan.MidpointOf(v1, v2),
						plan.MidpointOf(v2, v0));
				}
				result.Submeshes[s] = to;
			}
		}

		/// Splits one triangle along whichever of its edges have a midpoint (m01, m12, m20; -1 if none),
		/// keeping the original winding. Every case is a fan or a quad cut that leaves no T-junction.
		private static int EmitFace(int[] to, int write, int v0, int v1, int v2, int m01, int m12, int m20)
		{
			int mask = (m01 >= 0 ? Edge01 : 0) | (m12 >= 0 ? Edge12 : 0) | (m20 >= 0 ? Edge20 : 0);
			switch (mask)
			{
				case 0:
					return Add(to, write, v0, v1, v2);
				case Edge01:
					write = Add(to, write, v0, m01, v2);
					return Add(to, write, m01, v1, v2);
				case Edge12:
					write = Add(to, write, v0, v1, m12);
					return Add(to, write, v0, m12, v2);
				case Edge20:
					write = Add(to, write, v0, v1, m20);
					return Add(to, write, m20, v1, v2);
				case Edge01 | Edge12:
					write = Add(to, write, v0, m01, m12);
					write = Add(to, write, v0, m12, v2);
					return Add(to, write, m01, v1, m12);
				case Edge12 | Edge20:
					write = Add(to, write, v0, v1, m12);
					write = Add(to, write, v0, m12, m20);
					return Add(to, write, m12, v2, m20);
				case Edge01 | Edge20:
					write = Add(to, write, v0, m01, m20);
					write = Add(to, write, m01, v1, v2);
					return Add(to, write, m01, v2, m20);
				default:
					write = Add(to, write, v0, m01, m20);
					write = Add(to, write, m01, v1, m12);
					write = Add(to, write, m20, m12, v2);
					return Add(to, write, m01, m12, m20);
			}
		}

		private static int Add(int[] to, int write, int a, int b, int c)
		{
			to[write] = a;
			to[write + 1] = b;
			to[write + 2] = c;
			return write + 3;
		}

		private static T[] Grow<T>(T[] source, SubdivisionPlan plan)
		{
			if (source == null)
				return null;
			var grown = new T[plan.ResultVertexCount];
			Array.Copy(source, grown, source.Length);
			return grown;
		}
	}
}

using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Finds vertices that sit at the same spot. Meshes split a point into several vertices wherever the UVs or
	/// the shading break, so one corner of the surface can be several vertices that must always be treated alike.
	public static class WeldMap
	{
		/// Used when no weld radius is configured. Seam duplicates are normally bit-identical.
		public const float MinimumTolerance = 1e-6f;

		private const int CellBits = 21;
		private const long CellMask = (1L << CellBits) - 1;

		/// For every vertex, the lowest index among the vertices within `tolerance` of it (chained, so a row of
		/// vertices each within tolerance of the next forms one class). A vertex with no twin maps to itself.
		public static int[] Build(Vector3[] vertices, float tolerance)
		{
			int count = vertices.Length;
			var parent = new int[count];
			for (var i = 0; i < count; i++)
				parent[i] = i;
			if (count == 0 || !(tolerance > 0f))
				return parent;

			// Cells are twice the tolerance wide, so a neighbour within tolerance is always in the point's own
			// cell or in the one adjacent cell on the side it is nearest to: eight cells to probe, not twenty-seven.
			float cellSize = tolerance * 2f;
			var head = new Dictionary<long, int>(count);
			var next = new int[count];
			var cells = new long[count];
			for (var i = 0; i < count; i++)
			{
				cells[i] = CellKey(Cell(vertices[i].x, cellSize), Cell(vertices[i].y, cellSize), Cell(vertices[i].z, cellSize));
				next[i] = head.TryGetValue(cells[i], out int previousHead) ? previousHead : -1;
				head[cells[i]] = i;
			}

			float sqrTolerance = tolerance * tolerance;
			for (var i = 0; i < count; i++)
			{
				Vector3 p = vertices[i];
				int cx = Cell(p.x, cellSize), cy = Cell(p.y, cellSize), cz = Cell(p.z, cellSize);
				int sx = NearSide(p.x, cx, cellSize), sy = NearSide(p.y, cy, cellSize), sz = NearSide(p.z, cz, cellSize);
				for (var ox = 0; ox <= 1; ox++)
				for (var oy = 0; oy <= 1; oy++)
				for (var oz = 0; oz <= 1; oz++)
				{
					long key = CellKey(cx + ox * sx, cy + oy * sy, cz + oz * sz);
					if (!head.TryGetValue(key, out int other))
						continue;
					for (; other >= 0; other = next[other])
						if (other != i && (vertices[other] - p).sqrMagnitude <= sqrTolerance)
							Union(parent, i, other);
				}
			}

			return LowestIndexPerClass(parent);
		}

		private static int Cell(float coordinate, float cellSize)
		{
			return (int)System.Math.Floor(coordinate / cellSize);
		}

		/// Which adjacent cell, -1 or +1, a point close to this cell's edge may have neighbours in.
		private static int NearSide(float coordinate, int cell, float cellSize)
		{
			return coordinate / cellSize - cell < 0.5f ? -1 : 1;
		}

		private static long CellKey(int x, int y, int z)
		{
			return ((long)x & CellMask) | (((long)y & CellMask) << CellBits) | (((long)z & CellMask) << (2 * CellBits));
		}

		private static int Find(int[] parent, int index)
		{
			while (parent[index] != index)
			{
				parent[index] = parent[parent[index]];
				index = parent[index];
			}
			return index;
		}

		private static void Union(int[] parent, int a, int b)
		{
			int rootA = Find(parent, a), rootB = Find(parent, b);
			if (rootA == rootB)
				return;
			// The lower index always becomes the root, so a class is named by its lowest member.
			if (rootA < rootB)
				parent[rootB] = rootA;
			else
				parent[rootA] = rootB;
		}

		private static int[] LowestIndexPerClass(int[] parent)
		{
			var ids = new int[parent.Length];
			for (var i = 0; i < ids.Length; i++)
				ids[i] = Find(parent, i);
			return ids;
		}
	}
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Hashed uniform grid over a vertex array. Stored flat: vertex indices sorted by cell in _cellItems, and
	/// _cellLookup maps a cell key to a slot whose run is _cellItems[_cellStart[slot] .. _cellStart[slot + 1]).
	/// Rebuilding reuses every buffer, so a grid rebuilt whenever the mesh moves produces no garbage once it has
	/// grown to the mesh size.
	public class SpatialHashGrid
	{
		private readonly Dictionary<long, int> _cellLookup = new Dictionary<long, int>();
		private int[] _cellStart;
		private int[] _cellItems;
		private int[] _slotOfVertex;
		private int[] _fillCursor;
		private Vector3[] _vertices;
		private float _invCell;
		private bool _built;

		public SpatialHashGrid(Vector3[] vertices, Bounds bounds)
		{
			Rebuild(vertices, bounds);
		}

		public void Rebuild(Vector3[] vertices, Bounds bounds)
		{
			_vertices = vertices;
			_cellLookup.Clear();
			_built = false;
			if (vertices == null || vertices.Length == 0)
				return;

			int vertexCount = vertices.Length;
			float cellSize = Mathf.Max(bounds.size.magnitude / Mathf.Sqrt((float)vertexCount), 0.0001f);
			_invCell = 1f / cellSize;

			EnsureLength(ref _slotOfVertex, vertexCount);
			EnsureLength(ref _cellItems, vertexCount);
			EnsureLength(ref _cellStart, vertexCount + 1);
			EnsureLength(ref _fillCursor, vertexCount);

			// Pass 1: assign each vertex its cell's slot and count the slot sizes (stored one slot ahead).
			var slotCount = 0;
			for (var i = 0; i < vertexCount; i++)
			{
				long key = HashKey(vertices[i], _invCell);
				if (!_cellLookup.TryGetValue(key, out int slot))
				{
					slot = slotCount++;
					_cellLookup.Add(key, slot);
					_cellStart[slot + 1] = 0;
				}
				_slotOfVertex[i] = slot;
				_cellStart[slot + 1]++;
			}

			// Prefix sum: _cellStart[s] becomes the start of slot s, _cellStart[slotCount] the total.
			_cellStart[0] = 0;
			for (var s = 1; s <= slotCount; s++)
				_cellStart[s] += _cellStart[s - 1];

			// Pass 2: scatter. Walking vertices in order keeps each cell's run ascending, as the lists were.
			Array.Copy(_cellStart, _fillCursor, slotCount);
			for (var i = 0; i < vertexCount; i++)
				_cellItems[_fillCursor[_slotOfVertex[i]]++] = i;

			_built = true;
		}

		public void FindVerticesInRadius(Vector3 queryPos, float radius, Action<int, float> callback)
		{
			if (!_built || _vertices == null)
				return;

			Vector3[] vertices = _vertices;
			float qx = queryPos.x, qy = queryPos.y, qz = queryPos.z;
			float radiusSq = radius * radius;
			int cellRadius = Mathf.CeilToInt(radius * _invCell);
			// If the grid is too small, just iterate over all vertices.
			int cellSpan = cellRadius * 2 + 1;
			if (cellSpan * cellSpan * cellSpan > vertices.Length)
			{
				for (var i = 0; i < vertices.Length; i++)
				{
					float dx = vertices[i].x - qx, dy = vertices[i].y - qy, dz = vertices[i].z - qz;
					float distSq = dx * dx + dy * dy + dz * dz;
					if (distSq <= radiusSq)
						callback(i, distSq);
				}
				return;
			}
			int cellX = Mathf.FloorToInt(qx * _invCell);
			int cellY = Mathf.FloorToInt(qy * _invCell);
			int cellZ = Mathf.FloorToInt(qz * _invCell);

			for (int i = -cellRadius; i <= cellRadius; i++)
			{
				for (int j = -cellRadius; j <= cellRadius; j++)
				{
					for (int k = -cellRadius; k <= cellRadius; k++)
					{
						if (!TryGetCell(CellKey(cellX + i, cellY + j, cellZ + k), out int start, out int end))
							continue;
						for (int c = start; c < end; c++)
						{
							int vertexIndex = _cellItems[c];
							float dx = vertices[vertexIndex].x - qx, dy = vertices[vertexIndex].y - qy, dz = vertices[vertexIndex].z - qz;
							float distSq = dx * dx + dy * dy + dz * dz;
							if (distSq <= radiusSq)
								callback(vertexIndex, distSq);
						}
					}
				}
			}
		}

		public int FindNearest(Vector3 queryPos)
		{
			if (!_built || _vertices == null)
				return -1;

			Vector3[] vertices = _vertices;
			float qx = queryPos.x, qy = queryPos.y, qz = queryPos.z;
			int result = -1;
			var bestDistSq = float.MaxValue;
			int cellX = Mathf.FloorToInt(qx * _invCell);
			int cellY = Mathf.FloorToInt(qy * _invCell);
			int cellZ = Mathf.FloorToInt(qz * _invCell);

			for (int i = -1; i <= 1; i++)
			{
				for (int j = -1; j <= 1; j++)
				{
					for (int k = -1; k <= 1; k++)
					{
						if (!TryGetCell(CellKey(cellX + i, cellY + j, cellZ + k), out int start, out int end))
							continue;
						for (int c = start; c < end; c++)
						{
							int vertexIndex = _cellItems[c];
							float dx = vertices[vertexIndex].x - qx, dy = vertices[vertexIndex].y - qy, dz = vertices[vertexIndex].z - qz;
							float distSq = dx * dx + dy * dy + dz * dz;
							if (!(distSq < bestDistSq)) continue;
							bestDistSq = distSq;
							result = vertexIndex;
						}
					}
				}
			}
			return result;
		}

		public void FindVerticesInBounds(Vector3 min, Vector3 max, Action<int> callback)
		{
			if (!_built || _vertices == null)
				return;

			int minCellX = Mathf.FloorToInt(min.x * _invCell);
			int minCellY = Mathf.FloorToInt(min.y * _invCell);
			int minCellZ = Mathf.FloorToInt(min.z * _invCell);
			int maxCellX = Mathf.FloorToInt(max.x * _invCell);
			int maxCellY = Mathf.FloorToInt(max.y * _invCell);
			int maxCellZ = Mathf.FloorToInt(max.z * _invCell);

			for (int i = minCellX; i <= maxCellX; i++)
			{
				for (int j = minCellY; j <= maxCellY; j++)
				{
					for (int k = minCellZ; k <= maxCellZ; k++)
					{
						if (!TryGetCell(CellKey(i, j, k), out int start, out int end))
							continue;
						for (int c = start; c < end; c++)
							callback(_cellItems[c]);
					}
				}
			}
		}

		private bool TryGetCell(long key, out int start, out int end)
		{
			if (!_cellLookup.TryGetValue(key, out int slot))
			{
				start = end = 0;
				return false;
			}
			start = _cellStart[slot];
			end = _cellStart[slot + 1];
			return true;
		}

		private static void EnsureLength(ref int[] buffer, int length)
		{
			if (buffer == null || buffer.Length < length)
				buffer = new int[length];
		}

		private static long CellKey(int x, int y, int z)
		{
			return x * 73856093L ^ y * 19349663L ^ z * 83492791L;
		}

		private static long HashKey(Vector3 pos, float invCell)
		{
			return CellKey(Mathf.FloorToInt(pos.x * invCell), Mathf.FloorToInt(pos.y * invCell), Mathf.FloorToInt(pos.z * invCell));
		}
	}
}

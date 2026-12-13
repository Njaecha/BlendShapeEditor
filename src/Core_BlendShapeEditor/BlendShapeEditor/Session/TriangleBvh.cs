using UnityEngine;

namespace BlendShapeEditor
{
	/// Bounding volume hierarchy over a fixed triangle list whose vertices move. The tree's structure is built once
	/// from the topology; when the vertices move, Refit recomputes the boxes bottom-up in one linear pass instead of
	/// rebuilding anything. That's what makes it cheaper than re-cooking a MeshCollider every time the mesh deforms.
	///
	/// Everything is stored in flat arrays and the math is written out by hand, because the game's Mono does not
	/// inline Vector3 operators.
	public class TriangleBvh
	{
		/// Triangles per leaf at most. Small leaves keep the boxes tight; the tree stays shallow either way.
		private const int LeafSize = 4;

		// Node n: box in _bounds[n*6 .. n*6+6) as minX,minY,minZ,maxX,maxY,maxZ.
		// _nodeCount[n] > 0: leaf over _order[_nodeStart[n] .. _nodeStart[n] + _nodeCount[n]).
		// _nodeCount[n] == 0: inner node with children _nodeStart[n] and _nodeStart[n] + 1.
		// Children are always created after their parent, so walking nodes backwards visits children first.
		private float[] _bounds;
		private int[] _nodeStart;
		private int[] _nodeCount;
		private int _nodes;

		// Triangle data in leaf order: _order[k] is the face index, _corners[k*3 ..] its vertex indices.
		private int[] _order;
		private int[] _corners;

		private bool _dirty = true;
		private int[] _stack = new int[64];   // grows if a degenerate tree runs deeper

		public int TriangleCount => _order?.Length ?? 0;

		/// Builds the tree for `triangles` (three vertex indices per face) at the current `positions`.
		public void Build(int[] triangles, Vector3[] positions)
		{
			int triCount = triangles == null ? 0 : triangles.Length / 3;
			_nodes = 0;
			if (triCount == 0 || positions == null)
			{
				_order = null;
				_corners = null;
				return;
			}

			_order = new int[triCount];
			for (var t = 0; t < triCount; t++)
				_order[t] = t;

			// Centroids (times 3, which doesn't change any split decision) drive the partitioning.
			var centroids = new float[triCount * 3];
			for (var t = 0; t < triCount; t++)
			{
				Vector3 a = positions[triangles[t * 3]];
				Vector3 b = positions[triangles[t * 3 + 1]];
				Vector3 c = positions[triangles[t * 3 + 2]];
				centroids[t * 3] = a.x + b.x + c.x;
				centroids[t * 3 + 1] = a.y + b.y + c.y;
				centroids[t * 3 + 2] = a.z + b.z + c.z;
			}

			int maxNodes = 2 * triCount;
			_bounds = new float[maxNodes * 6];
			_nodeStart = new int[maxNodes];
			_nodeCount = new int[maxNodes];

			// Iterative build with an explicit work list of (node, start, count).
			var work = new int[maxNodes * 3];
			var workTop = 0;
			_nodes = 1;
			work[workTop++] = 0;
			work[workTop++] = 0;
			work[workTop++] = triCount;
			while (workTop > 0)
			{
				int count = work[--workTop];
				int start = work[--workTop];
				int node = work[--workTop];
				if (count <= LeafSize)
				{
					MakeLeaf(node, start, count);
					continue;
				}

				// Split at the middle of the centroid bounds along their longest axis.
				float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
				float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
				for (int k = start; k < start + count; k++)
				{
					int t = _order[k] * 3;
					float x = centroids[t], y = centroids[t + 1], z = centroids[t + 2];
					if (x < minX) minX = x;
					if (x > maxX) maxX = x;
					if (y < minY) minY = y;
					if (y > maxY) maxY = y;
					if (z < minZ) minZ = z;
					if (z > maxZ) maxZ = z;
				}
				float ex = maxX - minX, ey = maxY - minY, ez = maxZ - minZ;
				int axis = ex >= ey && ex >= ez ? 0 : ey >= ez ? 1 : 2;
				float extent = axis == 0 ? ex : axis == 1 ? ey : ez;
				if (extent <= 0f)
				{
					// All centroids coincide; nothing to split on. Chunk it so leaves stay small.
					int half = count / 2;
					SplitInto(node, start, half, count, work, ref workTop);
					continue;
				}
				float mid = (axis == 0 ? minX : axis == 1 ? minY : minZ) + extent * 0.5f;

				int i = start, j = start + count - 1;
				while (i <= j)
				{
					if (centroids[_order[i] * 3 + axis] < mid)
						i++;
					else
					{
						int tmp = _order[i];
						_order[i] = _order[j];
						_order[j] = tmp;
						j--;
					}
				}
				int leftCount = i - start;
				if (leftCount == 0 || leftCount == count)
					leftCount = count / 2;
				SplitInto(node, start, leftCount, count, work, ref workTop);
			}

			_corners = new int[triCount * 3];
			for (var k = 0; k < triCount; k++)
			{
				int t = _order[k] * 3;
				_corners[k * 3] = triangles[t];
				_corners[k * 3 + 1] = triangles[t + 1];
				_corners[k * 3 + 2] = triangles[t + 2];
			}
			_dirty = true;
			Refit(positions);
		}

		private void MakeLeaf(int node, int start, int count)
		{
			_nodeStart[node] = start;
			_nodeCount[node] = count;
		}

		private void SplitInto(int node, int start, int leftCount, int count, int[] work, ref int workTop)
		{
			int left = _nodes;
			_nodes += 2;
			_nodeStart[node] = left;
			_nodeCount[node] = 0;
			work[workTop++] = left;
			work[workTop++] = start;
			work[workTop++] = leftCount;
			work[workTop++] = left + 1;
			work[workTop++] = start + leftCount;
			work[workTop++] = count - leftCount;
		}

		/// The vertices moved; the next query refits first.
		public void MarkDirty()
		{
			_dirty = true;
		}

		/// Recomputes every box from `positions`, children before parents. Linear in the triangle count.
		public void Refit(Vector3[] positions)
		{
			_dirty = false;
			if (_nodes == 0 || positions == null)
				return;

			float[] bounds = _bounds;
			for (int n = _nodes - 1; n >= 0; n--)
			{
				int b = n * 6;
				int count = _nodeCount[n];
				if (count == 0)
				{
					int l = _nodeStart[n] * 6;
					int r = l + 6;
					bounds[b] = bounds[l] < bounds[r] ? bounds[l] : bounds[r];
					bounds[b + 1] = bounds[l + 1] < bounds[r + 1] ? bounds[l + 1] : bounds[r + 1];
					bounds[b + 2] = bounds[l + 2] < bounds[r + 2] ? bounds[l + 2] : bounds[r + 2];
					bounds[b + 3] = bounds[l + 3] > bounds[r + 3] ? bounds[l + 3] : bounds[r + 3];
					bounds[b + 4] = bounds[l + 4] > bounds[r + 4] ? bounds[l + 4] : bounds[r + 4];
					bounds[b + 5] = bounds[l + 5] > bounds[r + 5] ? bounds[l + 5] : bounds[r + 5];
					continue;
				}

				float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
				float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
				int end = (_nodeStart[n] + count) * 3;
				for (int c = _nodeStart[n] * 3; c < end; c++)
				{
					Vector3 p = positions[_corners[c]];
					if (p.x < minX) minX = p.x;
					if (p.x > maxX) maxX = p.x;
					if (p.y < minY) minY = p.y;
					if (p.y > maxY) maxY = p.y;
					if (p.z < minZ) minZ = p.z;
					if (p.z > maxZ) maxZ = p.z;
				}
				bounds[b] = minX;
				bounds[b + 1] = minY;
				bounds[b + 2] = minZ;
				bounds[b + 3] = maxX;
				bounds[b + 4] = maxY;
				bounds[b + 5] = maxZ;
			}
		}

		/// Nearest triangle hit by the ray origin + dir * t, 0 <= t <= maxT. `dir` need not be normalized; t is in
		/// units of it. Only front faces count (cross(b - a, c - a) facing against the ray, as Unity's front faces
		/// do) unless `flipFacing` is set, which counts back faces instead for a mirrored (negative-determinant) space.
		public bool Raycast(Vector3[] positions, Vector3 origin, Vector3 dir, float maxT, bool flipFacing,
			out int face, out float t, out float u, out float v)
		{
			face = -1;
			t = maxT;
			u = v = 0f;
			if (_nodes == 0 || positions == null)
				return false;
			if (_dirty)
				Refit(positions);

			float ox = origin.x, oy = origin.y, oz = origin.z;
			float dx = dir.x, dy = dir.y, dz = dir.z;
			float ix = 1f / dx, iy = 1f / dy, iz = 1f / dz;
			float best = maxT;
			float[] bounds = _bounds;
			int[] stack = _stack;
			var top = 0;
			stack[top++] = 0;

			while (top > 0)
			{
				int n = stack[--top];
				int count = _nodeCount[n];
				if (count == 0)
				{
					int l = _nodeStart[n];
					float tl = BoxEntry(bounds, l * 6, ox, oy, oz, ix, iy, iz, best);
					float tr = BoxEntry(bounds, (l + 1) * 6, ox, oy, oz, ix, iy, iz, best);
					// Push the farther child first so the nearer one is searched first and shrinks `best`.
					if (top + 2 > stack.Length)
					{
						System.Array.Resize(ref _stack, stack.Length * 2);
						stack = _stack;
					}
					if (tl <= tr)
					{
						if (tr >= 0f) stack[top++] = l + 1;
						if (tl >= 0f) stack[top++] = l;
					}
					else
					{
						if (tl >= 0f) stack[top++] = l;
						if (tr >= 0f) stack[top++] = l + 1;
					}
					continue;
				}

				int end = _nodeStart[n] + count;
				for (int k = _nodeStart[n]; k < end; k++)
				{
					// Möller–Trumbore.
					Vector3 a = positions[_corners[k * 3]];
					Vector3 b = positions[_corners[k * 3 + 1]];
					Vector3 c = positions[_corners[k * 3 + 2]];
					float e1x = b.x - a.x, e1y = b.y - a.y, e1z = b.z - a.z;
					float e2x = c.x - a.x, e2y = c.y - a.y, e2z = c.z - a.z;
					float px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
					float det = e1x * px + e1y * py + e1z * pz;
					// det = -dot(dir, cross(e1, e2)): positive when the face looks back at the ray.
					if (flipFacing ? det > -1e-12f : det < 1e-12f)
						continue;
					float inv = 1f / det;
					float sx = ox - a.x, sy = oy - a.y, sz = oz - a.z;
					float bu = (sx * px + sy * py + sz * pz) * inv;
					if (bu < 0f || bu > 1f)
						continue;
					float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
					float bv = (dx * qx + dy * qy + dz * qz) * inv;
					if (bv < 0f || bu + bv > 1f)
						continue;
					float th = (e2x * qx + e2y * qy + e2z * qz) * inv;
					if (th < 0f || th >= best)
						continue;
					best = th;
					face = _order[k];
					u = bu;
					v = bv;
				}
			}

			t = best;
			return face >= 0;
		}

		/// Entry distance of the ray into box `b`, or -1 if it misses or enters beyond `maxT`.
		private static float BoxEntry(float[] bounds, int b, float ox, float oy, float oz, float ix, float iy, float iz, float maxT)
		{
			float t1 = (bounds[b] - ox) * ix, t2 = (bounds[b + 3] - ox) * ix;
			float tmin = t1 < t2 ? t1 : t2, tmax = t1 < t2 ? t2 : t1;
			t1 = (bounds[b + 1] - oy) * iy;
			t2 = (bounds[b + 4] - oy) * iy;
			float lo = t1 < t2 ? t1 : t2, hi = t1 < t2 ? t2 : t1;
			if (lo > tmin) tmin = lo;
			if (hi < tmax) tmax = hi;
			t1 = (bounds[b + 2] - oz) * iz;
			t2 = (bounds[b + 5] - oz) * iz;
			lo = t1 < t2 ? t1 : t2;
			hi = t1 < t2 ? t2 : t1;
			if (lo > tmin) tmin = lo;
			if (hi < tmax) tmax = hi;
			// NaN from 0 * inf (a ray lying in a box face plane) fails every comparison, so such a box is
			// treated as entered at 0 rather than missed.
			if (tmax < 0f || tmin > tmax || tmin > maxT)
				return -1f;
			return tmin > 0f ? tmin : 0f;
		}
	}
}

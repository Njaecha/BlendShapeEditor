using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	/// Order-independent identity of the edge between two vertices.
	internal static class EdgeKey
	{
		public static readonly IEqualityComparer<long> Comparer = new EdgeKeyComparer();

		public static long Of(int a, int b)
		{
			return a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;
		}

		/// The default long hash folds the high half onto the low half. Both halves of an edge key are vertex
		/// indices, which in a real mesh are close together, so that fold collapses nearly every edge into a
		/// handful of buckets and turns each lookup into a long scan. A multiplicative mix spreads them out.
		private sealed class EdgeKeyComparer : IEqualityComparer<long>
		{
			public bool Equals(long x, long y)
			{
				return x == y;
			}

			public int GetHashCode(long key)
			{
				unchecked
				{
					return (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 32);
				}
			}
		}
	}
}

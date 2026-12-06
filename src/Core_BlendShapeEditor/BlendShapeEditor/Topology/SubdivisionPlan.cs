using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	/// Everything one subdivision step will do, worked out without building any mesh: which edges receive a
	/// midpoint vertex and how the faces are renumbered afterwards. Cheap enough to run for a preview or a
	/// size check before committing to the real work.
	///
	/// New vertices are appended after the existing ones, so every existing vertex keeps its index. That is
	/// what lets per-vertex data (blendshape deltas, sculpt layers) be carried over by index.
	public sealed class SubdivisionPlan
	{
		public int SourceVertexCount { get; }
		public int SourceTriangleCount { get; }

		/// Parent vertices of every new vertex, in creation order. New vertex i has index SourceVertexCount + i
		/// and sits halfway between ParentA[i] and ParentB[i].
		public int[] ParentA { get; }
		public int[] ParentB { get; }

		/// Triangle count of each submesh after the split.
		public int[] ResultSubmeshTriangleCounts { get; }

		/// Faces that were split into four, numbered as they will be after the split. This is what an
		/// Inherited selection resolves to on the next level.
		public int[] ChildFaces { get; }

		public int NewVertexCount => ParentA.Length;
		public int ResultVertexCount => SourceVertexCount + ParentA.Length;

		public int ResultTriangleCount
		{
			get
			{
				var total = 0;
				foreach (int count in ResultSubmeshTriangleCounts)
					total += count;
				return total;
			}
		}

		internal SubdivisionPlan(int sourceVertexCount, int sourceTriangleCount, int[] parentA, int[] parentB,
			Dictionary<long, int> midpoints, int[] resultSubmeshTriangleCounts, int[] childFaces)
		{
			SourceVertexCount = sourceVertexCount;
			SourceTriangleCount = sourceTriangleCount;
			ParentA = parentA;
			ParentB = parentB;
			_midpoints = midpoints;
			ResultSubmeshTriangleCounts = resultSubmeshTriangleCounts;
			ChildFaces = childFaces;
		}

		/// Index of the midpoint vertex on the edge between two vertices, or -1 if the edge is not split.
		internal int MidpointOf(int a, int b)
		{
			return _midpoints.TryGetValue(EdgeKey.Of(a, b), out int index) ? index : -1;
		}

		private readonly Dictionary<long, int> _midpoints;
	}
}

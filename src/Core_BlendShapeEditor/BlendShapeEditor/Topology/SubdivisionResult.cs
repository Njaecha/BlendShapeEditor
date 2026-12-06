using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// The outcome of one or more chained subdivision steps: the new mesh, plus enough about how it was
	/// derived to carry per-vertex data from the old mesh across.
	public sealed class SubdivisionResult
	{
		public MeshData Mesh { get; }
		public int SourceVertexCount { get; }
		public int ResultVertexCount => Mesh.VertexCount;

		internal SubdivisionResult(MeshData mesh, int sourceVertexCount, SubdivisionPlan[] plans)
		{
			Mesh = mesh;
			SourceVertexCount = sourceVertexCount;
			_plans = plans;
		}

		/// Carries per-vertex vectors from the old mesh to the new one: existing vertices keep their value and
		/// each new vertex gets the average of its two parents. Because every new vertex sits exactly halfway
		/// between its parents, that average is precisely what a blendshape or sculpt delta would be there, so
		/// the deformed surface is identical before and after. Returns null if the array does not match the
		/// source mesh.
		public Vector3[] Expand(Vector3[] source)
		{
			if (source == null || source.Length != SourceVertexCount)
				return null;

			var expanded = new Vector3[ResultVertexCount];
			System.Array.Copy(source, expanded, source.Length);
			var filled = source.Length;
			foreach (SubdivisionPlan plan in _plans)
			{
				for (var i = 0; i < plan.NewVertexCount; i++)
					expanded[filled + i] = (expanded[plan.ParentA[i]] + expanded[plan.ParentB[i]]) * 0.5f;
				filled += plan.NewVertexCount;
			}
			return expanded;
		}

		/// Same as Expand for one value per vertex, such as a mask: each new vertex takes the average of its parents.
		public float[] ExpandScalars(float[] source)
		{
			if (source == null || source.Length != SourceVertexCount)
				return null;

			var expanded = new float[ResultVertexCount];
			System.Array.Copy(source, expanded, source.Length);
			var filled = source.Length;
			foreach (SubdivisionPlan plan in _plans)
			{
				for (var i = 0; i < plan.NewVertexCount; i++)
					expanded[filled + i] = (expanded[plan.ParentA[i]] + expanded[plan.ParentB[i]]) * 0.5f;
				filled += plan.NewVertexCount;
			}
			return expanded;
		}

		private readonly SubdivisionPlan[] _plans;
	}
}

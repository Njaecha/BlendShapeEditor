using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	/// Runs a sequence of selections against a mesh, one subdivision step each, stopping early rather than
	/// producing a mesh the game could not hold.
	public static class SubdivisionPipeline
	{
		/// `weldTolerance` is how close two vertices must be to count as the same spot on a seam; zero ignores seams.
		/// Returns null and sets `failure` if a level cannot be applied. Nothing is modified on failure.
		public static SubdivisionResult Run(MeshData source, IList<FaceSelection> levels, int vertexCeiling,
			float weldTolerance, out string failure)
		{
			return Run(source, levels, vertexCeiling, weldTolerance, out failure, out int _);
		}

		/// `vertexCount` is the size of the finished mesh, or, when a level was refused for exceeding the
		/// ceiling, the size that level would have produced, which lets callers say by how much it was missed.
		public static SubdivisionResult Run(MeshData source, IList<FaceSelection> levels, int vertexCeiling,
			float weldTolerance, out string failure, out int vertexCount)
		{
			failure = null;
			vertexCount = source.VertexCount;
			if (levels == null || levels.Count == 0)
			{
				failure = "No subdivision levels were requested.";
				return null;
			}

			var plans = new List<SubdivisionPlan>(levels.Count);
			MeshData current = source;
			int[] inherited = null;
			for (var level = 0; level < levels.Count; level++)
			{
				FaceSelection selection = levels[level];
				if (selection.Kind == FaceSelectionKind.Inherited && inherited == null)
				{
					failure = "Level " + (level + 1) + " inherits a selection but there is no previous level.";
					return null;
				}

				SubdivisionPlan plan;
				try
				{
					plan = Subdivider.Plan(current, ResolveFaces(selection, inherited), WeldIdsFor(current, weldTolerance));
				}
				catch (System.ArgumentOutOfRangeException exception)
				{
					failure = exception.Message;
					return null;
				}

				vertexCount = plan.ResultVertexCount;
				if (plan.ResultVertexCount > vertexCeiling)
				{
					failure = "Level " + (level + 1) + " would produce " + plan.ResultVertexCount +
					          " vertices; the limit is " + vertexCeiling + ".";
					return null;
				}

				current = Subdivider.Apply(current, plan);
				inherited = plan.ChildFaces;
				plans.Add(plan);
			}

			return new SubdivisionResult(current, source.VertexCount, plans.ToArray());
		}

		/// Seams are followed only when a tolerance is given; zero keeps the plain behaviour.
		private static int[] WeldIdsFor(MeshData mesh, float weldTolerance)
		{
			return weldTolerance > 0f ? WeldMap.Build(mesh.Vertices, weldTolerance) : null;
		}

		private static int[] ResolveFaces(FaceSelection selection, int[] inherited)
		{
			switch (selection.Kind)
			{
				case FaceSelectionKind.All:
					return null;
				case FaceSelectionKind.Inherited:
					return inherited;
				default:
					return selection.Faces;
			}
		}
	}
}

using System;

namespace BlendShapeEditor.Topology
{
	/// How much of the vertex allowance a mesh has used.
	public struct SubdivisionBudget
	{
		public readonly int Used;
		public readonly int Ceiling;

		public SubdivisionBudget(int used, int ceiling)
		{
			Used = used;
			Ceiling = ceiling;
		}

		public int Remaining => Math.Max(0, Ceiling - Used);

		public float Fraction => Ceiling <= 0 ? 1f : Math.Min(1f, (float)Used / Ceiling);

		/// Rounded down, so the figure only reads 100 when the allowance is actually spent.
		public int Percent => (int)(Fraction * 100f);

		public bool Fits(int vertexCount)
		{
			return vertexCount <= Ceiling;
		}
	}
}

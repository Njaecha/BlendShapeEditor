namespace BlendShapeEditor.Topology
{
	public static class TopologyLimits
	{
		/// Koikatsu's Unity 5.6 meshes only have 16-bit indices.
		public const int KkVertexCeiling = 65535;

		public const int MaxSubdivisionLevelsPerOperation = 3;

		/// Every blendshape saved on a subdivided mesh grows with its vertex count, so on Koikatsu Sunshine,
		/// where 32-bit indices lift the hard limit, the ceiling is a tunable guard rather than a format limit.
		public const int DefaultKksVertexCeiling = 250000;

		/// Largest mesh the game can hold at all. Replaying a saved subdivision is checked against this alone,
		/// so tightening the tunable guard below never breaks a card that was valid when it was made.
		public const int FormatCeiling =
#if KKS
			int.MaxValue;
#else
			KkVertexCeiling;
#endif

		/// Largest vertex count a newly requested subdivision may produce.
		public static int VertexCeiling
		{
			get
			{
#if KKS
				return BlendShapeEditorPlugin.MaxSubdividedVertices.Value;
#else
				return KkVertexCeiling;
#endif
			}
		}
	}
}

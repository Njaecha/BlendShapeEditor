using BlendShapeEditor.Topology;

namespace BlendShapeEditor
{
	public enum SubdivideAvailability
	{
		Unavailable,
		NoSelection,
		OverLimit,
		Ready
	}

	/// What the mesh tools panel shows. The overlay keeps it current; the panel only reads it.
	public sealed class MeshToolsStatus
	{
		public int UsedVertices;
		public int VertexCeiling = TopologyLimits.VertexCeiling;
		public int SelectedVertexCount;
		public int SelectedFaceCount;

		/// Vertices the mesh would have after the pending subdivision.
		public int PreviewVertexCount;

		public SubdivideAvailability Availability;
		public string UnavailableReason;

		/// Outcome of the last subdivision, kept until the next one.
		public string LastMessage;

		public bool LastMessageIsError;

		/// Set by the panel after the first click of the two-step subdivide button.
		public bool ConfirmPending;

		public bool CanSubdivide => Availability == SubdivideAvailability.Ready;

		public SubdivisionBudget Budget => new SubdivisionBudget(UsedVertices, VertexCeiling);

		public SubdivisionBudget PreviewBudget => new SubdivisionBudget(PreviewVertexCount, VertexCeiling);

		/// Called when there is nothing being edited. The last message survives so a failure stays readable.
		public void Reset()
		{
			UsedVertices = 0;
			SelectedVertexCount = 0;
			SelectedFaceCount = 0;
			PreviewVertexCount = 0;
			Availability = SubdivideAvailability.Unavailable;
			UnavailableReason = null;
			ConfirmPending = false;
		}
	}
}

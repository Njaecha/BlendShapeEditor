using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	/// What was done to one renderer's mesh, in enough detail to do it again on a freshly loaded copy.
	/// Replaying the levels in order against the original mesh reproduces the subdivided mesh exactly.
	public sealed class SubdivisionRecord
	{
		/// Path from the owning object's root transform to the renderer.
		public string RendererPath;

		/// Size of the mesh before any level was applied. Replay refuses to run on a mesh of a different
		/// size, so a card made with one body mesh never corrupts another.
		public int SourceVertexCount;
		public int SourceTriangleCount;

		public int ResultVertexCount;

		/// How close vertices had to be to count as one spot on a seam. Replay uses the recorded value, not the
		/// current setting, so changing the weld radius later never changes what a saved subdivision produces.
		public float WeldTolerance;

		public readonly List<FaceSelection> Levels = new List<FaceSelection>();
	}

	/// All subdivisions belonging to one character or studio item.
	public sealed class SubdivisionData
	{
		public readonly List<SubdivisionRecord> Records = new List<SubdivisionRecord>();

		public bool IsEmpty => Records.Count == 0;

		public SubdivisionRecord Find(string rendererPath)
		{
			foreach (SubdivisionRecord record in Records)
				if (record.RendererPath == rendererPath)
					return record;
			return null;
		}
	}
}

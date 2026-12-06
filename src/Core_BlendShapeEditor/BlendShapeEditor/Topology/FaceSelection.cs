using System;
using System.Collections.Generic;

namespace BlendShapeEditor.Topology
{
	public enum FaceSelectionKind : byte
	{
		/// Every face of the mesh.
		All = 0,

		/// An explicit set of face indices.
		Listed = 1,

		/// The faces created by splitting the previous level's selection, so repeated levels refine one region.
		Inherited = 2
	}

	/// Which faces one subdivision level splits. Face indices are numbered across submeshes in order.
	public sealed class FaceSelection
	{
		private static readonly int[] NoFaces = new int[0];

		public static readonly FaceSelection All = new FaceSelection(FaceSelectionKind.All, NoFaces);
		public static readonly FaceSelection Inherited = new FaceSelection(FaceSelectionKind.Inherited, NoFaces);

		public FaceSelectionKind Kind { get; }

		/// Sorted, duplicate-free face indices. Empty unless Kind is Listed.
		public int[] Faces { get; }

		private FaceSelection(FaceSelectionKind kind, int[] faces)
		{
			Kind = kind;
			Faces = faces;
		}

		public static FaceSelection Of(IEnumerable<int> faces)
		{
			var sorted = new List<int>(faces);
			sorted.Sort();
			var unique = new List<int>(sorted.Count);
			foreach (int face in sorted)
				if (unique.Count == 0 || unique[unique.Count - 1] != face)
					unique.Add(face);
			return new FaceSelection(FaceSelectionKind.Listed, unique.ToArray());
		}

		/// Wraps an array that is already sorted and duplicate-free, such as one read back from a save.
		internal static FaceSelection FromSortedUnique(int[] faces)
		{
			return new FaceSelection(FaceSelectionKind.Listed, faces);
		}

	}
}

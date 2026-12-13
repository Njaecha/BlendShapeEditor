using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Moves vertex data between Unity's list-based readers and the arrays the editor keeps, without allocating
	/// a new array on every read. Reading `Mesh.vertices` creates a fresh array each time, which at editing frame
	/// rates is a steady stream of garbage proportional to the mesh size.
	internal static class VertexBuffers
	{
		/// Copies `source` into `target`, allocating only if the size differs, and reports whether any vertex
		/// differed from what `target` already held. Comparison is exact, so a mesh that has not changed is
		/// recognised as such.
		public static bool Update(List<Vector3> source, ref Vector3[] target)
		{
			int count = source.Count;
			if (target == null || target.Length != count)
			{
				target = source.ToArray();
				return true;
			}

			var changed = false;
			for (var i = 0; i < count; i++)
			{
				Vector3 value = source[i];
				if (value.x == target[i].x && value.y == target[i].y && value.z == target[i].z)
					continue;
				target[i] = value;
				changed = true;
			}
			return changed;
		}

		/// Array form of Update(List, ref Vector3[]).
		public static bool Update(Vector3[] source, ref Vector3[] target)
		{
			int count = source.Length;
			if (target == null || target.Length != count)
			{
				target = (Vector3[])source.Clone();
				return true;
			}

			var changed = false;
			for (var i = 0; i < count; i++)
			{
				if (source[i].x == target[i].x && source[i].y == target[i].y && source[i].z == target[i].z)
					continue;
				target[i] = source[i];
				changed = true;
			}
			return changed;
		}

		/// Copies `source` into `target`, allocating only if the size differs.
		public static void CopyInto(List<Vector3> source, ref Vector3[] target)
		{
			int count = source.Count;
			if (target == null || target.Length != count)
				target = new Vector3[count];
			source.CopyTo(target);
		}

		/// Copies `source` into `target`, allocating only if the size differs.
		public static void CopyInto(Vector3[] source, ref Vector3[] target)
		{
			int count = source.Length;
			if (target == null || target.Length != count)
				target = new Vector3[count];
			System.Array.Copy(source, target, count);
		}
	}
}

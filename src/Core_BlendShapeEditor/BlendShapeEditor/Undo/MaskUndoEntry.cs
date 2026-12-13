using System.Collections.Generic;

namespace BlendShapeEditor
{
	/// A change to the vertex mask, stored as the weights it changed.
	public class MaskUndoEntry : IUndoEntry
	{
		private readonly VertexMask _mask;
		private readonly int[] _indices;
		private readonly float[] _before;
		private readonly float[] _after;

		private MaskUndoEntry(VertexMask mask, int[] indices, float[] before, float[] after)
		{
			_mask = mask;
			_indices = indices;
			_before = before;
			_after = after;
		}

		/// The entry for going from `before` (a snapshot of the mask) to its current state, or null if nothing
		/// changed.
		public static MaskUndoEntry FromSnapshot(VertexMask mask, float[] before)
		{
			if (mask == null || before == null || before.Length != mask.VertexCount)
				return null;
			var indices = new List<int>();
			var was = new List<float>();
			var now = new List<float>();
			for (var i = 0; i < before.Length; i++)
			{
				float current = mask.Get(i);
				if (current == before[i])
					continue;
				indices.Add(i);
				was.Add(before[i]);
				now.Add(current);
			}
			return indices.Count == 0 ? null : new MaskUndoEntry(mask, indices.ToArray(), was.ToArray(), now.ToArray());
		}

		public void Undo(UndoContext ctx)
		{
			Apply(_before);
		}

		public void Redo(UndoContext ctx)
		{
			Apply(_after);
		}

		private void Apply(float[] weights)
		{
			for (var i = 0; i < _indices.Length; i++)
				_mask.Set(_indices[i], weights[i]);
		}
	}
}

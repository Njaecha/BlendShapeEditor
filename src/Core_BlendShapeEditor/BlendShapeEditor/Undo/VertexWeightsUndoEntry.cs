using System.Collections.Generic;
using BlendShapeEditor.Api;

namespace BlendShapeEditor
{
	/// A change to per-vertex weights (e.g. the mask), stored as the weights it changed.
	public class VertexWeightsUndoEntry : IUndoEntry
	{
		private readonly IVertexWeights _weights;
		private readonly int[] _indices;
		private readonly float[] _before;
		private readonly float[] _after;

		private VertexWeightsUndoEntry(IVertexWeights weights, int[] indices, float[] before, float[] after)
		{
			_weights = weights;
			_indices = indices;
			_before = before;
			_after = after;
		}

		public static float[] Snapshot(IVertexWeights weights)
		{
			var snapshot = new float[weights.VertexCount];
			for (var i = 0; i < snapshot.Length; i++)
				snapshot[i] = weights.Get(i);
			return snapshot;
		}

		/// The entry for going from `before` (a Snapshot) to the current weights, or null if nothing changed.
		public static VertexWeightsUndoEntry FromSnapshot(IVertexWeights weights, float[] before)
		{
			if (weights == null || before == null || before.Length != weights.VertexCount)
				return null;
			var indices = new List<int>();
			var was = new List<float>();
			var now = new List<float>();
			for (var i = 0; i < before.Length; i++)
			{
				float current = weights.Get(i);
				if (current == before[i])
					continue;
				indices.Add(i);
				was.Add(before[i]);
				now.Add(current);
			}
			return indices.Count == 0 ? null : new VertexWeightsUndoEntry(weights, indices.ToArray(), was.ToArray(), now.ToArray());
		}

		public void Undo(UndoContext ctx) => Apply(_before);

		public void Redo(UndoContext ctx) => Apply(_after);

		private void Apply(float[] values)
		{
			for (var i = 0; i < _indices.Length; i++)
				_weights.Set(_indices[i], values[i]);
		}
	}
}

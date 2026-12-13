using System;
using BlendShapeEditor.Api;

namespace BlendShapeEditor
{
	/// Per-vertex mask weight in [0, 1]. A masked vertex is frozen: tools scale whatever they would do to it by
	/// `Freedom` (1 - weight), so 1 leaves it in place and anything in between moves it partially.
	public sealed class VertexMask : IVertexWeights
	{
		/// Changes whenever any weight does, so views can tell when they need to redraw.
		public int Version { get; private set; }

		/// Number of vertices with a weight above zero.
		public int MaskedCount { get; private set; }

		public bool IsEmpty => MaskedCount == 0;
		public int VertexCount => _weights.Length;

		public void Reset(int vertexCount)
		{
			_weights = new float[vertexCount];
			MaskedCount = 0;
			Version++;
		}

		public float Get(int vertex)
		{
			return (uint)vertex < (uint)_weights.Length ? _weights[vertex] : 0f;
		}

		/// How much a tool may move this vertex: 1 when unmasked, 0 when fully masked.
		public float Freedom(int vertex)
		{
			return 1f - Get(vertex);
		}

		public void Set(int vertex, float weight)
		{
			if ((uint)vertex >= (uint)_weights.Length)
				return;
			weight = weight <= 0f ? 0f : weight >= 1f ? 1f : weight;
			float old = _weights[vertex];
			if (old == weight)
				return;
			if (old > 0f) MaskedCount--;
			if (weight > 0f) MaskedCount++;
			_weights[vertex] = weight;
			Version++;
		}

		public void Invert()
		{
			var count = 0;
			for (var i = 0; i < _weights.Length; i++)
			{
				float weight = 1f - _weights[i];
				_weights[i] = weight;
				if (weight > 0f) count++;
			}
			MaskedCount = count;
			Version++;
		}

		public void Clear()
		{
			if (MaskedCount == 0)
				return;
			Array.Clear(_weights, 0, _weights.Length);
			MaskedCount = 0;
			Version++;
		}

		/// A copy of every weight, for diffing an edit into an undo entry.
		public float[] Snapshot()
		{
			return (float[])_weights.Clone();
		}

		private float[] _weights = new float[0];
	}
}

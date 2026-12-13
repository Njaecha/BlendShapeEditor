namespace BlendShapeEditor.Api
{
	/// A value in [0, 1] per session vertex, edited with a VertexWeightBrush. The mask is one.
	public interface IVertexWeights
	{
		int VertexCount { get; }

		/// Changes whenever any weight does.
		int Version { get; }

		float Get(int vertex);

		void Set(int vertex, float weight);
	}

	/// A plain weight array, for extensions that keep weights of their own.
	public sealed class VertexWeights : IVertexWeights
	{
		public VertexWeights(int vertexCount)
		{
			_weights = new float[vertexCount];
		}

		public int VertexCount => _weights.Length;
		public int Version { get; private set; }

		public float Get(int vertex) => (uint)vertex < (uint)_weights.Length ? _weights[vertex] : 0f;

		public void Set(int vertex, float weight)
		{
			if ((uint)vertex >= (uint)_weights.Length)
				return;
			weight = weight <= 0f ? 0f : weight >= 1f ? 1f : weight;
			if (_weights[vertex] == weight)
				return;
			_weights[vertex] = weight;
			Version++;
		}

		/// All weights, for carrying them over e.g. a topology change (IVertexRemap).
		public float[] ToArray() => (float[])_weights.Clone();

		private readonly float[] _weights;
	}
}

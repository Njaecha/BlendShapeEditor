using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Where the main gizmo's drags go: the active layer, each vertex's world displacement turned into its bind space.
	public sealed class LayerDisplacementTarget : IVertexDisplacementTarget
	{
		public LayerDisplacementTarget(EditSession session, DeformLayer layer)
		{
			_session = session;
			_layer = layer;
		}

		/// Deltas of the dragged vertices when the drag started, for the undo entry.
		public Dictionary<int, Vector3> StartDeltas { get; } = new Dictionary<int, Vector3>();

		public void BeginDisplacement(ICollection<int> vertices)
		{
			StartDeltas.Clear();
			Vector3[] deltas = _layer.Deltas;
			foreach (int vertex in vertices)
				if ((uint)vertex < (uint)deltas.Length)
					StartDeltas[vertex] = deltas[vertex];
		}

		public void SetDisplacement(int vertex, Vector3 worldDisplacement)
		{
			if (!StartDeltas.TryGetValue(vertex, out Vector3 start))
				return;
			_session.WorldDeltaToBindDelta(vertex, worldDisplacement, out Vector3 bindDelta);
			_layer.Deltas[vertex] = start + bindDelta;
			_layer.Dirty = true;
		}

		public void EndDisplacement() { }

		private readonly EditSession _session;
		private readonly DeformLayer _layer;
	}
}

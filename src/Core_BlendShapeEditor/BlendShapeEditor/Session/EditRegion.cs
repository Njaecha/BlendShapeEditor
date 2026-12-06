using System;
using System.Collections.Generic;

namespace BlendShapeEditor
{
	/// The part of the mesh the tools may change. With nothing selected that is the whole mesh; with a selection
	/// it is the selected vertices and the vertices welded to them, so a seam is never half inside.
	public sealed class EditRegion
	{
		/// Changes whenever the region does, so views can tell when they need to redraw.
		public int Version { get; private set; }

		/// True while a selection limits what tools may touch.
		public bool IsRestricted => Count > 0;

		public int Count { get; private set; }
		public int VertexCount => _inside.Length;

		public void Reset(int vertexCount)
		{
			_inside = new bool[vertexCount];
			Count = 0;
			Version++;
		}

		/// Whether a vertex is part of the selection or welded to it, regardless of whether anything is selected.
		public bool Includes(int vertex)
		{
			return (uint)vertex < (uint)_inside.Length && _inside[vertex];
		}

		/// Whether tools may change this vertex.
		public bool Contains(int vertex)
		{
			return !IsRestricted || ((uint)vertex < (uint)_inside.Length && _inside[vertex]);
		}

		/// Rebuilds the region from a selection. `twinsOf` returns the vertices welded to a vertex, or null.
		public void Rebuild(IEnumerable<int> selection, Func<int, int[]> twinsOf)
		{
			Array.Clear(_inside, 0, _inside.Length);
			var count = 0;
			foreach (int vertex in selection)
			{
				count += Include(vertex);
				int[] twins = twinsOf?.Invoke(vertex);
				if (twins == null)
					continue;
				foreach (int twin in twins)
					count += Include(twin);
			}
			Count = count;
			Version++;
		}

		/// Every vertex outside the region, which is what inverting a selection selects. With no selection that
		/// is the whole mesh.
		public List<int> Outside()
		{
			var outside = new List<int>(_inside.Length - Count);
			for (var i = 0; i < _inside.Length; i++)
				if (!_inside[i])
					outside.Add(i);
			return outside;
		}

		private int Include(int vertex)
		{
			if ((uint)vertex >= (uint)_inside.Length || _inside[vertex])
				return 0;
			_inside[vertex] = true;
			return 1;
		}

		private bool[] _inside = new bool[0];
	}
}

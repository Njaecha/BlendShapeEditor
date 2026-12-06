using System.Collections.Generic;

namespace BlendShapeEditor
{
	/// A change to the vertex selection, stored as what it added and what it removed.
	public class SelectionUndoEntry : IUndoEntry
	{
		private readonly HashSet<int> _selection;
		private readonly int[] _added;
		private readonly int[] _removed;

		public SelectionUndoEntry(HashSet<int> selection, int[] added, int[] removed)
		{
			_selection = selection;
			_added = added;
			_removed = removed;
		}

		public void Undo(UndoContext ctx)
		{
			Apply(_added, _removed);
		}

		public void Redo(UndoContext ctx)
		{
			Apply(_removed, _added);
		}

		private void Apply(int[] toRemove, int[] toAdd)
		{
			foreach (int vertex in toRemove)
				_selection.Remove(vertex);
			foreach (int vertex in toAdd)
				_selection.Add(vertex);
		}
	}
}

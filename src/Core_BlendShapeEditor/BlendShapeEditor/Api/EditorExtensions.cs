using System.Collections.Generic;

namespace BlendShapeEditor.Api
{
	/// Where other plugins add their tools to the editor.
	public static class EditorExtensions
	{
		/// Panels in the order they were registered.
		public static IList<EditorPanel> Panels => Registered.AsReadOnly();

		/// Adds a panel to edit mode. Registering the same panel twice does nothing.
		public static void Register(EditorPanel panel)
		{
			if (panel != null && !Registered.Contains(panel))
				Registered.Add(panel);
		}

		private static readonly List<EditorPanel> Registered = new List<EditorPanel>();
	}
}

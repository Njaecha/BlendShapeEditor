using UnityEngine;

namespace BlendShapeEditor.Api
{
	/// A tool added to edit mode. Its toggle sits below the Mask toggle; while it is open its panel takes the place of
	/// the layer list, it gets the viewport's mouse events instead of the brushes and the gizmo, can draw into the
	/// viewport, and the window's tool hotkeys are off. Register it with <see cref="EditorExtensions.Register"/>.
	/// Mask and the mirror configuration are panels too. Override what you need; everything has a do-nothing default.
	public abstract class EditorPanel
	{
		/// Name of the tool, used for the toggle and the panel header unless they are overridden.
		public abstract string Label { get; }

		public virtual string Tooltip => null;

		/// Tint of the toggle and the panel while open.
		public virtual Color Tint => Color.white;

		/// Text of the toggle, e.g. to show a state while closed ("Mask (120 vertices)").
		public virtual string ToggleLabel(IEditContext context) => Label;

		/// Text of the panel header.
		public virtual string Header => Label;

		/// Whether the panel takes the window's free height (e.g. for a list that should stretch); otherwise it sits
		/// above a flexible space.
		public virtual bool FillsHeight => false;

		/// True between OnOpened and OnClosed.
		public bool IsOpen { get; internal set; }

		/// Whether the panel can be used on the current session. When it can't, the toggle is disabled and shows
		/// `reason` as its tooltip; with a null reason the toggle is hidden.
		public virtual bool IsAvailable(IEditContext context, out string reason)
		{
			reason = null;
			return true;
		}

		/// Edit mode started on a set of renderers, whether the panel is open or not. Session data (vertex and face
		/// indices) from before is no longer valid. Also after IEditContext.ChangeTopology rebuilt the session.
		public virtual void OnSessionStarted(IEditContext context) { }

		/// Edit mode is about to end, whether the panel is open or not. The session can still be read.
		public virtual void OnSessionEnded(IEditContext context) { }

		public virtual void OnOpened(IEditContext context) { }

		/// Also called when edit mode ends while the panel is open.
		public virtual void OnClosed(IEditContext context) { }

		/// Every frame while open, before the viewport events. The place for work that changes the session.
		public virtual void OnUpdate(IEditContext context) { }

		/// IMGUI, inside the editor window, in place of the layer list.
		public virtual void DrawPanel(IEditContext context) { }

		/// Mouse and keyboard events over the viewport (not over the window), after the panel's gizmos had theirs.
		/// Use the event to keep it from the camera.
		public virtual void OnViewportEvent(IEditContext context, Event e, Camera camera) { }

		/// GL drawing in world space, after the wireframe and before the panel's gizmos.
		public virtual void OnRender(IEditContext context) { }
	}
}

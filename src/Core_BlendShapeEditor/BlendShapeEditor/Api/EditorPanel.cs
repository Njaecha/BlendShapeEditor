using UnityEngine;

namespace BlendShapeEditor.Api
{
	/// A tool added to edit mode. Its toggle sits in the tools window below the Mask toggle, and while it is open its
	/// panel is drawn there. One panel is open at a time. A panel that takes the viewport (see <see cref="TakesViewport"/>)
	/// gets the viewport's mouse events instead of the brushes and the gizmo, decides what the vertex dots show, and
	/// pauses sculpting in the main window. Register it with <see cref="EditorExtensions.Register"/>. Mask and the
	/// mirror configuration are panels too. Override what you need; everything has a do-nothing default.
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

		/// Whether the panel takes the tools window's free height (e.g. for a list that should stretch); otherwise it
		/// sits above a flexible space.
		public virtual bool FillsHeight => false;

		/// While open, the panel owns the viewport: it gets the mouse events and its gizmos work, the brush cursor,
		/// the gizmo and the brush/gizmo colouring of the vertex dots give way to its own drawing, and the brush and
		/// gizmo controls (with their hotkeys) are paused. A panel that only has settings and buttons returns false;
		/// it then gets no viewport events, and sculpting goes on while it is open.
		public virtual bool TakesViewport => true;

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

		/// IMGUI, inside the tools window.
		public virtual void DrawPanel(IEditContext context) { }

		/// Mouse and keyboard events over the viewport (not over the windows), after the panel's gizmos had theirs.
		/// Use the event to keep it from the camera. Only for a panel that takes the viewport.
		public virtual void OnViewportEvent(IEditContext context, Event e, Camera camera) { }

		/// GL drawing in world space: after the wireframe and before the panel's gizmos for a panel that takes the
		/// viewport, on top of the brush cursor and the gizmo for one that doesn't.
		public virtual void OnRender(IEditContext context) { }
	}
}

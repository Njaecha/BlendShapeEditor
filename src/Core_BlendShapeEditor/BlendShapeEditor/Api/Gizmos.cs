using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Api
{
	/// A transform gizmo a panel places (see IEditContext.CreateGizmo). The panel says where it is; BSE does hovering,
	/// the mouse, drawing and the drag math, and reports the drag so far as a GizmoDragDelta, measured from where it started.
	/// It is shown and active only while the panel that created it is open.
	public interface IGizmo
	{
		GizmoMode Mode { get; set; }

		/// World position and orientation of the handle. Set them every frame the target moves (not during a drag:
		/// deltas are measured from the drag's start).
		Vector3 Pivot { get; set; }
		Quaternion Orientation { get; set; }

		/// Hidden gizmos are neither drawn nor hit.
		bool Visible { get; set; }

		bool IsHovered { get; }
		bool IsDragging { get; }

		event Action DragStarted;

		/// The drag so far, from the start.
		event Action<GizmoDragDelta> Dragged;

		event Action DragEnded;
	}

	/// The vertex gizmo the editor uses for sculpting, for a panel's own purposes (see IEditContext.CreateVertexGizmo):
	/// it sits on a set of vertices and follows the window's gizmo settings (mode, space, size, soft selection), symmetry
	/// and the mask, but its drags go to the panel's target instead of the active layer.
	public interface IVertexGizmo
	{
		/// The vertices it moves (global indices). Welded twins are added while welding is on.
		void SetVertices(IEnumerable<int> vertices);

		ICollection<int> Vertices { get; }

		bool Visible { get; set; }
		bool IsHovered { get; }
		bool IsDragging { get; }
	}

	/// Receives a vertex gizmo's drags.
	public interface IVertexDisplacementTarget
	{
		/// A drag starts on these vertices (the selection, its soft surroundings and their mirror partners).
		void BeginDisplacement(ICollection<int> vertices);

		/// A vertex's world displacement since BeginDisplacement, soft weight and mask already applied.
		void SetDisplacement(int vertex, Vector3 worldDisplacement);

		void EndDisplacement();
	}
}

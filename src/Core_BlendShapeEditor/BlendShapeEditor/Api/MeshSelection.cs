using System;
using System.Collections.Generic;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor.Api
{
	/// Where a linked selection stops spreading.
	[Flags]
	public enum LinkDelimit
	{
		/// Spread across everything connected, seams included (vertices at the same spot count as one).
		None = 0,

		/// Stop at UV seams and hard edges: the mesh splits its vertices there.
		Seam = 1,

		/// Stop where one renderer ends and the next begins (when several are edited together).
		Renderer = 2,

		/// Stop where neighbouring faces turn by more than the maximum angle.
		Angle = 4
	}

	/// Selection helpers shared by the editor's tools and extension panels: linked ("select connected") faces and
	/// vertices, spreading across shared edges until a delimiter is hit.
	public static class MeshSelection
	{
		/// The faces connected to `seeds`, stopping at the context's <see cref="IEditContext.LinkDelimit"/>.
		/// Added to `result`, which keeps what it held.
		public static void LinkedFaces(IEditContext context, IEnumerable<int> seeds, HashSet<int> result)
		{
			LinkedFaces(context, seeds, context.LinkDelimit, context.LinkMaxAngle, result);
		}

		/// The faces connected to `seeds`, stopping at `delimit` (`maxAngle` in degrees, for <see cref="LinkDelimit.Angle"/>).
		public static void LinkedFaces(IEditContext context, IEnumerable<int> seeds, LinkDelimit delimit, float maxAngle,
			HashSet<int> result)
		{
			Topology topology = GetTopology(context, (delimit & LinkDelimit.Seam) == 0);
			if (topology == null)
				return;
			bool byRenderer = (delimit & LinkDelimit.Renderer) != 0;
			bool byAngle = (delimit & LinkDelimit.Angle) != 0;
			float minDot = Mathf.Cos(Mathf.Clamp(maxAngle, 0f, 180f) * Mathf.Deg2Rad);
			int[] triangles = context.Triangles;
			Vector3[] positions = context.Positions;
			if (positions == null || positions.Length != context.VertexCount)
				byAngle = false;

			var queue = new Queue<int>();
			var seen = new HashSet<int>();
			foreach (int seed in seeds)
				if ((uint)seed < (uint)topology.FaceCount && seen.Add(seed))
					queue.Enqueue(seed);
			while (queue.Count > 0)
			{
				int face = queue.Dequeue();
				result.Add(face);
				Vector3 normal = byAngle ? FaceNormal(triangles, positions, face) : Vector3.zero;
				for (int slot = face * 3, end = slot + 3; slot < end; slot++)
				{
					int edge = topology.FaceEdges[slot];
					if (edge < 0)
						continue;
					for (int i = topology.EdgeStart[edge], last = topology.EdgeStart[edge + 1]; i < last; i++)
					{
						int other = topology.EdgeFaces[i];
						if (other == face || seen.Contains(other))
							continue;
						if (byRenderer && topology.FacePart[other] != topology.FacePart[face])
							continue;
						if (byAngle && normal != Vector3.zero)
						{
							Vector3 otherNormal = FaceNormal(triangles, positions, other);
							if (otherNormal != Vector3.zero && Vector3.Dot(normal, otherNormal) < minDot)
								continue;
						}
						seen.Add(other);
						queue.Enqueue(other);
					}
				}
			}
		}

		/// The vertices connected to `seeds` (the corners of the linked faces of their faces), with the context's delimiters.
		public static void LinkedVertices(IEditContext context, IEnumerable<int> seeds, HashSet<int> result)
		{
			LinkedVertices(context, seeds, context.LinkDelimit, context.LinkMaxAngle, result);
		}

		public static void LinkedVertices(IEditContext context, IEnumerable<int> seeds, LinkDelimit delimit, float maxAngle,
			HashSet<int> result)
		{
			IList<int>[] facesOfVertex = context.FacesOfVertex;
			var seedFaces = new HashSet<int>();
			foreach (int vertex in seeds)
			{
				if ((uint)vertex >= (uint)facesOfVertex.Length)
					continue;
				result.Add(vertex);
				foreach (int face in facesOfVertex[vertex])
					seedFaces.Add(face);
			}
			FaceVertices(context, Linked(context, seedFaces, delimit, maxAngle), result);
		}

		/// The vertices connected to the faces `seeds`, e.g. the face under the cursor.
		public static void LinkedVerticesOfFaces(IEditContext context, IEnumerable<int> seeds, HashSet<int> result)
		{
			FaceVertices(context, Linked(context, seeds, context.LinkDelimit, context.LinkMaxAngle), result);
		}

		/// The face at the mirrored centre of `face` while symmetry is on, or -1.
		public static int MirrorFace(IEditContext context, int face)
		{
			Transform space = context.Space;
			if (!context.SymmetryEnabled || context.Mirror == null || !space || (uint)face >= (uint)context.FaceCount)
				return -1;
			Vector3 world = space.TransformPoint(context.FaceCenter(face));
			return context.NearestFace(space.InverseTransformPoint(context.Mirror.ReflectPoint(world)), context.MirrorMatchTolerance);
		}

		/// `face` and, with symmetry on, its mirrored face: seeds for a linked selection from the face under the cursor.
		public static int[] WithMirror(IEditContext context, int face)
		{
			int mirrored = MirrorFace(context, face);
			return mirrored >= 0 && mirrored != face ? new[] { face, mirrored } : new[] { face };
		}

		/// Whether `e` is the select-linked key going down (Ctrl held: deselect). Use it on the face under the cursor.
		public static bool IsSelectLinkedKey(Event e, out bool deselect)
		{
			deselect = e.control;
			BepInEx.Configuration.KeyboardShortcut key = BSE.KeySelectLinked.Value;
			if (e.type != EventType.KeyDown || key.MainKey == KeyCode.None || e.keyCode != key.MainKey)
				return false;
			foreach (KeyCode modifier in key.Modifiers)
				if (!UnityEngine.Input.GetKey(modifier))
					return false;
			return true;
		}

		/// The linked-selection settings (delimiters, maximum angle) as a block of controls. True when its
		/// "Select linked" button was clicked: grow the current selection to everything linked to it.
		public static bool DrawLinkedControls(IEditContext context)
		{
			GUILayout.BeginHorizontal();
			bool clicked = GUILayout.Button(new GUIContent(string.Format(i18n.SelectLinkedFmt, BSE.KeySelectLinked.S()),
				i18n.SelectLinkedTooltip));
			LinkDelimit delimit = context.LinkDelimit;
			delimit = Flag(delimit, LinkDelimit.Seam, i18n.LinkDelimitSeam, i18n.LinkDelimitSeamTooltip);
			delimit = Flag(delimit, LinkDelimit.Renderer, i18n.LinkDelimitRenderer, i18n.LinkDelimitRendererTooltip);
			delimit = Flag(delimit, LinkDelimit.Angle, i18n.LinkDelimitAngle, i18n.LinkDelimitAngleTooltip);
			context.LinkDelimit = delimit;
			GUILayout.EndHorizontal();
			if ((delimit & LinkDelimit.Angle) != 0)
			{
				GUILayout.Label(string.Format(i18n.LinkMaxAngleFmt, context.LinkMaxAngle.ToString("F0")));
				context.LinkMaxAngle = Mathf.Round(GUILayout.HorizontalSlider(context.LinkMaxAngle, 1f, 90f));
			}
			return clicked;
		}

		private static LinkDelimit Flag(LinkDelimit delimit, LinkDelimit flag, string label, string tooltip)
		{
			bool on = GUILayout.Toggle((delimit & flag) != 0, new GUIContent(label, tooltip), "Button", GUILayout.ExpandWidth(false));
			return on ? delimit | flag : delimit & ~flag;
		}

		private static HashSet<int> Linked(IEditContext context, IEnumerable<int> seeds, LinkDelimit delimit, float maxAngle)
		{
			var faces = new HashSet<int>();
			LinkedFaces(context, seeds, delimit, maxAngle, faces);
			return faces;
		}

		private static void FaceVertices(IEditContext context, IEnumerable<int> faces, HashSet<int> result)
		{
			int[] triangles = context.Triangles;
			foreach (int face in faces)
				for (var c = 0; c < 3; c++)
					result.Add(triangles[face * 3 + c]);
		}

		private static Vector3 FaceNormal(int[] triangles, Vector3[] positions, int face)
		{
			int b = face * 3;
			Vector3 a = positions[triangles[b]];
			return Vector3.Cross(positions[triangles[b + 1]] - a, positions[triangles[b + 2]] - a).normalized;
		}

		#region Topology

		/// Which faces share each edge, edges keyed by their two corner vertices: as they are (stops at seams) or with
		/// vertices at the same spot taken as one.
		private sealed class Topology
		{
			public int FaceCount;

			/// Edge of each face corner pair (face * 3 + corner), -1 for a collapsed edge.
			public int[] FaceEdges;

			/// Faces of edge e: EdgeFaces[EdgeStart[e] .. EdgeStart[e + 1]).
			public int[] EdgeStart;
			public int[] EdgeFaces;

			/// The part (renderer) of each face.
			public int[] FacePart;
		}

		private static Topology GetTopology(IEditContext context, bool acrossSeams)
		{
			int[] triangles = context.Triangles;
			if (triangles == null || context.FaceCount == 0)
				return null;
			if (triangles != _cacheTriangles)
			{
				_cacheTriangles = triangles;
				_split = null;
				_joined = null;
			}
			if (!acrossSeams)
				return _split ?? (_split = Build(context, null));
			float radius = context.WeldRadius;
			if (_joined == null || _joinedRadius != radius)
			{
				int[] representative = CoincidentVertices(context.Positions, context.VertexCount, radius);
				_joined = Build(context, representative);
				_joinedRadius = radius;
			}
			return _joined;
		}

		private static Topology Build(IEditContext context, int[] representative)
		{
			int[] triangles = context.Triangles;
			int faceCount = context.FaceCount;
			var topology = new Topology { FaceCount = faceCount, FaceEdges = new int[faceCount * 3] };
			var edgeIds = new Dictionary<long, int>(faceCount * 2);
			for (var face = 0; face < faceCount; face++)
				for (var c = 0; c < 3; c++)
				{
					int a = triangles[face * 3 + c];
					int b = triangles[face * 3 + (c + 1) % 3];
					if (representative != null)
					{
						a = representative[a];
						b = representative[b];
					}
					if (a == b)
					{
						topology.FaceEdges[face * 3 + c] = -1;
						continue;
					}
					long key = a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;
					if (!edgeIds.TryGetValue(key, out int id))
						edgeIds[key] = id = edgeIds.Count;
					topology.FaceEdges[face * 3 + c] = id;
				}

			var start = new int[edgeIds.Count + 1];
			foreach (int edge in topology.FaceEdges)
				if (edge >= 0)
					start[edge + 1]++;
			for (var i = 0; i < edgeIds.Count; i++)
				start[i + 1] += start[i];
			var fill = new int[edgeIds.Count];
			var faces = new int[start[edgeIds.Count]];
			for (var slot = 0; slot < topology.FaceEdges.Length; slot++)
			{
				int edge = topology.FaceEdges[slot];
				if (edge >= 0)
					faces[start[edge] + fill[edge]++] = slot / 3;
			}
			topology.EdgeStart = start;
			topology.EdgeFaces = faces;

			topology.FacePart = new int[faceCount];
			IList<EditPart> parts = context.Parts;
			for (var p = 0; p < parts.Count; p++)
				for (int face = parts[p].FaceOffset, end = Mathf.Min(face + parts[p].FaceCount, faceCount); face < end; face++)
					topology.FacePart[face] = p;
			return topology;
		}

		/// For each vertex, the lowest index of the vertices within `radius` of it (chained), so seams join up.
		private static int[] CoincidentVertices(Vector3[] positions, int vertexCount, float radius)
		{
			var parent = new int[vertexCount];
			for (var i = 0; i < vertexCount; i++)
				parent[i] = i;
			if (positions == null || positions.Length != vertexCount || radius <= 0f)
				return parent;

			float radiusSq = radius * radius;
			float inverseCell = 1f / radius;
			var cells = new Dictionary<long, List<int>>();
			for (var v = 0; v < vertexCount; v++)
			{
				Vector3 p = positions[v];
				int cx = Mathf.FloorToInt(p.x * inverseCell);
				int cy = Mathf.FloorToInt(p.y * inverseCell);
				int cz = Mathf.FloorToInt(p.z * inverseCell);
				for (int dx = -1; dx <= 1; dx++)
					for (int dy = -1; dy <= 1; dy++)
						for (int dz = -1; dz <= 1; dz++)
						{
							if (!cells.TryGetValue(CellKey(cx + dx, cy + dy, cz + dz), out List<int> others))
								continue;
							foreach (int other in others)
								if ((positions[other] - p).sqrMagnitude <= radiusSq)
									Union(parent, v, other);
						}
				long key = CellKey(cx, cy, cz);
				if (!cells.TryGetValue(key, out List<int> list))
					cells[key] = list = new List<int>(2);
				list.Add(v);
			}
			for (var v = 0; v < vertexCount; v++)
				parent[v] = Find(parent, v);
			return parent;
		}

		private static long CellKey(int x, int y, int z) =>
			((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

		private static int Find(int[] parent, int v)
		{
			while (parent[v] != v)
			{
				parent[v] = parent[parent[v]];
				v = parent[v];
			}
			return v;
		}

		private static void Union(int[] parent, int a, int b)
		{
			a = Find(parent, a);
			b = Find(parent, b);
			if (a < b)
				parent[b] = a;
			else if (b < a)
				parent[a] = b;
		}

		private static int[] _cacheTriangles;
		private static Topology _split;
		private static Topology _joined;
		private static float _joinedRadius;

		#endregion
	}
}

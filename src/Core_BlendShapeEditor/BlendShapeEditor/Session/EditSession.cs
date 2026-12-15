using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Everything being edited at once, presented as ONE vertex set. Each part's vertices occupy the global
	/// range [part.Offset, part.Offset + part.VertexCount); selection, brush hits, the spatial grid, weld
	/// groups and adjacency all use these global indices, so tools never need to know how many renderers
	/// are involved.
	///
	/// Positions and Normals are expressed in the local space of `Space`: the renderer's own transform when
	/// editing a single renderer (identical to the pre-session behaviour, including mirror axes), and the
	/// owning object's root when editing several, since that's the only frame they all share.
	public class EditSession
	{
		public float Radius { get; set; } = BlendShapeEditorPlugin.DefaultBrushRadius != null ? BlendShapeEditorPlugin.DefaultBrushRadius.Value : 0.05f;
		public float Strength { get; set; } = BlendShapeEditorPlugin.DefaultBrushStrength != null ? BlendShapeEditorPlugin.DefaultBrushStrength.Value : 0.5f;
		public FalloffMode Falloff { get; set; } = FalloffMode.Smooth;
		public float SharpExponent { get; set; } = 3f;

		public IList<EditPart> Parts => _parts;
		public bool HasTarget => _parts.Count > 0;
		public int VertexCount { get; private set; }
		public Transform Space { get; private set; }

		public Vector3[] Positions => _positions;
		public Vector3[] Normals => _normals;
		public SpatialHashGrid Grid => _grid;
		public HashSet<int> SelectedVertices => _selectedVertices;

		/// Frozen vertices: brushes and the gizmo scale what they do to a vertex by how unmasked it is.
		public VertexMask Mask { get; } = new VertexMask();

		/// Combined bind-pose topology (triangles offset into global indices) and the matching bind-pose
		/// positions, used to build adjacency. RestPositions is null if any part's mesh isn't readable, so
		/// adjacency skips position-based linking rather than treating every vertex as coincident.
		public int[] RestTriangles { get; private set; }
		public Vector3[] RestPositions { get; private set; }

		/// Index into Parts for every global vertex.
		public int[] PartIndexOfVertex { get; private set; }

		/// Faces in RestTriangles (all parts, each part's submeshes back to back). Global face = part.FaceOffset + local face.
		public int FaceCount => RestTriangles == null ? 0 : RestTriangles.Length / 3;

		public bool AllPartsLive
		{
			get
			{
				foreach (EditPart part in _parts)
					if (!part.HasLiveDisplayMesh)
						return false;
				return _parts.Count > 0;
			}
		}

		/// Builds the session from already-initialised parts. `objectRoot` is the shared space used when
		/// there is more than one part.
		public void Begin(IEnumerable<EditPart> parts, Transform objectRoot)
		{
			Clear();
			var offset = 0;
			foreach (EditPart part in parts)
			{
				if (part == null)
					continue;
				part.Offset = offset;
				offset += part.VertexCount;
				_parts.Add(part);
			}
			VertexCount = offset;
			if (_parts.Count == 0)
				return;
			Space = _parts.Count == 1 ? _parts[0].Transform : objectRoot;
			PartIndexOfVertex = new int[VertexCount];
			for (var p = 0; p < _parts.Count; p++)
				for (var i = 0; i < _parts[p].VertexCount; i++)
					PartIndexOfVertex[_parts[p].Offset + i] = p;
			Mask.Reset(VertexCount);
			BuildRestTopology();
			RebuildCombined();
			_usePhysicsPicking = true;
			foreach (EditPart part in _parts)
				_usePhysicsPicking &= part.UsesCollider;
			if (!_usePhysicsPicking)
				_bvh.Build(TrianglesWithinRange(RestTriangles, VertexCount), _positions);
		}

		/// `triangles` if every index is a valid vertex, otherwise null (nothing to pick rather than a crash).
		private static int[] TrianglesWithinRange(int[] triangles, int vertexCount)
		{
			if (triangles == null)
				return null;
			foreach (int index in triangles)
				if (index < 0 || index >= vertexCount)
				{
					BlendShapeEditorPlugin.Logger.LogWarning("EditSession: triangle indices exceed the vertex count; picking disabled");
					return null;
				}
			return triangles;
		}

		public void RefreshFromDisplayMeshes()
		{
			var changed = false;
			foreach (EditPart part in _parts)
				changed |= part.RefreshFromDisplayMesh();

			// A lone part in the session's own space is copied into the combined arrays verbatim, so only its
			// vertices can change the result. With several parts the transforms between them can move too.
			if (changed || _positions == null || (!CombinedDependsOnVerticesOnly && PartPlacementChanged()))
				RebuildCombined();
		}

		private bool CombinedDependsOnVerticesOnly => _parts.Count == 1 && _parts[0].Transform == Space;

		/// Whether any part moved relative to Space since RebuildCombined last ran.
		private bool PartPlacementChanged()
		{
			if (_partToSpace == null || _partToSpace.Length != _parts.Count)
				return true;
			Matrix4x4 worldToSpace = Space ? Space.worldToLocalMatrix : Matrix4x4.identity;
			for (var p = 0; p < _parts.Count; p++)
			{
				Transform t = _parts[p].Transform;
				if (!t)
					continue;
				Matrix4x4 a = worldToSpace * t.localToWorldMatrix;
				Matrix4x4 b = _partToSpace[p];
				if (a.m00 != b.m00 || a.m01 != b.m01 || a.m02 != b.m02 || a.m03 != b.m03
				    || a.m10 != b.m10 || a.m11 != b.m11 || a.m12 != b.m12 || a.m13 != b.m13
				    || a.m20 != b.m20 || a.m21 != b.m21 || a.m22 != b.m22 || a.m23 != b.m23)
					return true;
			}
			return false;
		}

		public void RefreshByBaking()
		{
			foreach (EditPart part in _parts)
				part.RefreshByBaking();
			RebuildCombined();
		}

		public void InvalidateDeltaCaches()
		{
			foreach (EditPart part in _parts)
				if (part.Deformer)
					part.Deformer.InvalidateDeltaCache();
		}

		public EditPart GetPart(int globalIndex, out int localIndex)
		{
			for (var i = _parts.Count - 1; i >= 0; i--)
			{
				EditPart part = _parts[i];
				if (globalIndex < part.Offset)
					continue;
				localIndex = globalIndex - part.Offset;
				return localIndex < part.VertexCount ? part : null;
			}
			localIndex = -1;
			return null;
		}

		public bool WorldDeltaToBindDelta(int globalIndex, Vector3 worldDisp, out Vector3 bindDelta)
		{
			EditPart part = GetPart(globalIndex, out int local);
			if (part == null)
			{
				bindDelta = worldDisp;
				return false;
			}
			if (part.Deformer)
				return part.Deformer.WorldDeltaToBindDelta(local, worldDisp, out bindDelta);
			bindDelta = part.Transform ? part.Transform.InverseTransformVector(worldDisp) : worldDisp;
			return false;
		}

		public bool BindDeltaToWorldDelta(int globalIndex, Vector3 bindDelta, out Vector3 worldDisp)
		{
			EditPart part = GetPart(globalIndex, out int local);
			if (part == null)
			{
				worldDisp = bindDelta;
				return false;
			}
			if (part.Deformer)
				return part.Deformer.BindDeltaToWorldDelta(local, bindDelta, out worldDisp);
			worldDisp = part.Transform ? part.Transform.TransformVector(bindDelta) : bindDelta;
			return false;
		}

		public bool Raycast(Ray ray, out Vector3 hitPoint, out Vector3 hitNormal)
		{
			return RaycastNearest(ray, out hitPoint, out hitNormal, out _);
		}

		public BrushResult BrushSelect(Ray mouseRay)
		{
			if (!HasTarget || !Space || !RaycastNearest(mouseRay, out Vector3 hitPoint, out Vector3 hitNormal, out _))
				return null;

			Dictionary<int, float> affected = _brushResultCache.AffectedVertices;
			affected.Clear();
			_brushResultCache.HitPoint = hitPoint;
			_brushResultCache.HitNormal = hitNormal;
			CollectInRadius(Space.InverseTransformPoint(hitPoint), affected);
			return _brushResultCache;
		}

		public BrushResult BrushSelectAtPoint(Vector3 spacePoint, Vector3 worldPoint, Vector3 worldNormal)
		{
			if (_grid == null || _positions == null || !Space)
				return null;

			var affected = new Dictionary<int, float>();
			CollectInRadius(spacePoint, affected);
			if (affected.Count == 0)
				return null;

			return new BrushResult
			{
				HitPoint = worldPoint,
				HitNormal = worldNormal,
				AffectedVertices = affected
			};
		}

		public BrushResult BrushSelectProjected(Ray worldRay)
		{
			if (_grid == null || _positions == null || !Space)
				return null;

			Vector3 origin = Space.InverseTransformPoint(worldRay.origin);
			Vector3 dir = Space.InverseTransformDirection(worldRay.direction).normalized;
			float localRadius = Space.InverseTransformVector(new Vector3(Radius, 0, 0)).magnitude;
			float radiusSq = localRadius * localRadius;
			float strength = Strength;
			var affected = new Dictionary<int, float>();
			float alongSum = 0f;
			float depthSum = 0f;
			float weightSum = 0f;
			for (int i = 0; i < _positions.Length; i++)
			{
				Vector3 toVertex = _positions[i] - origin;
				float along = Vector3.Dot(toVertex, dir);
				if (along <= 0f)
					continue;
				float distSq = (toVertex - dir * along).sqrMagnitude;
				if (distSq > radiusSq)
					continue;
				float falloff = CalculateFalloff(Mathf.Sqrt(distSq) / localRadius);
				affected[i] = falloff * strength;
				alongSum += along;
				depthSum += along * falloff;
				weightSum += falloff;
			}
			if (affected.Count == 0)
				return null;

			if (!RaycastNearest(worldRay, out Vector3 hitPoint, out Vector3 hitNormal, out _))
			{
				float depth = weightSum > 0.0001f ? depthSum / weightSum : alongSum / affected.Count;
				hitPoint = Space.TransformPoint(origin + dir * depth);
				hitNormal = -worldRay.direction.normalized;
			}

			return new BrushResult
			{
				HitPoint = hitPoint,
				HitNormal = hitNormal,
				AffectedVertices = affected
			};
		}

		public bool AnyVertexInProjectedRadius(Ray worldRay)
		{
			if (_grid == null || _positions == null || !Space)
				return false;

			Vector3 origin = Space.InverseTransformPoint(worldRay.origin);
			Vector3 dir = Space.InverseTransformDirection(worldRay.direction).normalized;
			float localRadius = Space.InverseTransformVector(new Vector3(Radius, 0, 0)).magnitude;
			float radiusSq = localRadius * localRadius;
			// Runs over every vertex each frame the cursor misses the mesh, so the math is written out
			// (Mono doesn't inline Vector3 operators).
			Vector3[] positions = _positions;
			float ox = origin.x, oy = origin.y, oz = origin.z;
			float dx = dir.x, dy = dir.y, dz = dir.z;
			for (var i = 0; i < positions.Length; i++)
			{
				float tx = positions[i].x - ox, ty = positions[i].y - oy, tz = positions[i].z - oz;
				float along = tx * dx + ty * dy + tz * dz;
				if (along <= 0f)
					continue;
				float px = tx - dx * along, py = ty - dy * along, pz = tz - dz * along;
				if (px * px + py * py + pz * pz <= radiusSq)
					return true;
			}
			return false;
		}

		public void SelectBox(Camera cam, Rect screenRect, bool additive, bool[] vertexVisible = null)
		{
			if (_positions == null || !Space)
				return;

			if (!additive)
				_selectedVertices.Clear();

			Matrix4x4 l2w = Space.localToWorldMatrix;
			var projector = new ScreenProjector(cam);
			bool useMask = vertexVisible != null && vertexVisible.Length == _positions.Length;
			for (int i = 0; i < _positions.Length; i++)
			{
				if (useMask && !vertexVisible[i]) continue;
				if (projector.Project(l2w.MultiplyPoint3x4(_positions[i]), out float x, out float y)
				    && screenRect.Contains(new Vector2(x, y)))
					_selectedVertices.Add(i);
			}
		}

		public void DeselectBox(Camera cam, Rect screenRect, bool[] vertexVisible = null)
		{
			if (_positions == null || !Space || _selectedVertices.Count == 0)
				return;

			Matrix4x4 l2w = Space.localToWorldMatrix;
			var projector = new ScreenProjector(cam);
			bool useMask = vertexVisible != null && vertexVisible.Length == _positions.Length;
			for (int i = 0; i < _positions.Length; i++)
			{
				if (!_selectedVertices.Contains(i)) continue;
				if (useMask && !vertexVisible[i]) continue;
				if (projector.Project(l2w.MultiplyPoint3x4(_positions[i]), out float x, out float y)
				    && screenRect.Contains(new Vector2(x, y)))
					_selectedVertices.Remove(i);
			}
		}

		/// Every vertex whose screen position lies in `screenRect`, optionally only those marked visible.
		public void CollectInScreenRect(Camera cam, Rect screenRect, List<int> result, bool[] vertexVisible = null)
		{
			result.Clear();
			if (_positions == null || !Space)
				return;

			Matrix4x4 l2w = Space.localToWorldMatrix;
			var projector = new ScreenProjector(cam);
			bool useMask = vertexVisible != null && vertexVisible.Length == _positions.Length;
			for (var i = 0; i < _positions.Length; i++)
			{
				if (useMask && !vertexVisible[i]) continue;
				if (projector.Project(l2w.MultiplyPoint3x4(_positions[i]), out float x, out float y)
				    && screenRect.Contains(new Vector2(x, y)))
					result.Add(i);
			}
		}

		public void ClearSelection()
		{
			_selectedVertices.Clear();
		}

		public float CalculateFalloff(float normalizedDist)
		{
			normalizedDist = Mathf.Clamp01(normalizedDist);
			switch (Falloff)
			{
				case FalloffMode.Linear:
					return 1f - normalizedDist;
				case FalloffMode.Smooth:
				{
					float t = 1f - normalizedDist;
					return t * t * (3f - 2f * t);
				}
				case FalloffMode.Sharp:
					return Mathf.Pow(1f - normalizedDist, SharpExponent);
				default:
					return 1f - normalizedDist;
			}
		}

		public void Clear()
		{
			foreach (EditPart part in _parts)
				part.Cleanup();
			_parts.Clear();
			VertexCount = 0;
			Space = null;
			_positions = null;
			_normals = null;
			_partToSpace = null;
			_bvh.Build(null, null);
			_grid = null;
			RestTriangles = null;
			RestPositions = null;
			PartIndexOfVertex = null;
			_selectedVertices.Clear();
			Mask.Reset(0);
		}

		/// The face under `ray` as a global face index (see FaceCount), or -1.
		public int RaycastFace(Ray ray, out Vector3 hitPoint, out Vector3 hitNormal)
		{
			RaycastNearest(ray, out hitPoint, out hitNormal, out int face);
			return face;
		}

		/// Nearest front face hit by `ray`: world-space point and face normal, and the global face index
		/// (-1 when there's no hit, or when the physics path can't map its triangle to one).
		private bool RaycastNearest(Ray ray, out Vector3 point, out Vector3 normal, out int face)
		{
			point = Vector3.zero;
			normal = Vector3.up;
			face = -1;
			return _usePhysicsPicking
				? RaycastColliders(ray, ref point, ref normal, ref face)
				: RaycastTree(ray, ref point, ref normal, ref face);
		}

		private bool RaycastTree(Ray ray, ref Vector3 point, ref Vector3 normal, ref int face)
		{
			if (!Space || _positions == null || RestTriangles == null)
				return false;
			// Cast in Space's local frame. The direction is left unnormalized there, so the hit parameter is
			// still a world distance along the (unit) world ray.
			Matrix4x4 worldToSpace = Space.worldToLocalMatrix;
			Vector3 origin = worldToSpace.MultiplyPoint3x4(ray.origin);
			Vector3 dir = worldToSpace.MultiplyVector(ray.direction);
			Matrix4x4 spaceToWorld = Space.localToWorldMatrix;
			// A mirroring transform flips the winding as seen in world space, so front faces flip too.
			bool mirrored = spaceToWorld.determinant < 0f;
			if (!_bvh.Raycast(_positions, origin, dir, MaxPickDistance, mirrored, out int hitFace, out float t, out _, out _))
				return false;

			face = hitFace;
			point = ray.origin + ray.direction * t;
			int i = hitFace * 3;
			Vector3 a = spaceToWorld.MultiplyPoint3x4(_positions[RestTriangles[i]]);
			Vector3 b = spaceToWorld.MultiplyPoint3x4(_positions[RestTriangles[i + 1]]);
			Vector3 c = spaceToWorld.MultiplyPoint3x4(_positions[RestTriangles[i + 2]]);
			Vector3 n = MeshHelper.FaceNormal(a, b, c);
			if (n == Vector3.zero) // degenerate triangle: face the camera rather than fall back to world up
				normal = -ray.direction.normalized;
			else
				normal = mirrored ? -n : n;
			return true;
		}

		private bool RaycastColliders(Ray ray, ref Vector3 point, ref Vector3 normal, ref int face)
		{
			RaycastHit best = default(RaycastHit);
			EditPart bestPart = null;
			foreach (EditPart part in _parts)
			{
				if (!part.Raycast(ray, out RaycastHit hit))
					continue;
				if (bestPart != null && hit.distance >= best.distance)
					continue;
				best = hit;
				bestPart = part;
			}
			if (bestPart == null)
				return false;
			point = best.point;
			normal = best.normal;
			if (best.triangleIndex >= 0 && best.triangleIndex < bestPart.FaceCount)
				face = bestPart.FaceOffset + best.triangleIndex;
			return true;
		}

		private void CollectInRadius(Vector3 spacePoint, Dictionary<int, float> affected)
		{
			if (_grid == null || _positions == null)
				return;
			float strength = Strength;
			float localRadius = Space.InverseTransformVector(new Vector3(Radius, 0, 0)).magnitude;
			_grid.FindVerticesInRadius(spacePoint, localRadius, (i, distSq) =>
			{
				float falloff = CalculateFalloff(Mathf.Sqrt(distSq) / localRadius);
				affected[i] = falloff * strength;
			});
		}

		private void RebuildCombined()
		{
			if (_parts.Count == 0)
				return;

			if (_positions == null || _positions.Length != VertexCount)
				_positions = new Vector3[VertexCount];
			bool anyNormals = false;
			foreach (EditPart part in _parts)
				anyNormals |= part.LocalNormals != null && part.LocalNormals.Length == part.VertexCount;
			if (!anyNormals)
				_normals = null;
			else if (_normals == null || _normals.Length != VertexCount)
				_normals = new Vector3[VertexCount];

			Matrix4x4 worldToSpace = Space ? Space.worldToLocalMatrix : Matrix4x4.identity;
			if (_partToSpace == null || _partToSpace.Length != _parts.Count)
				_partToSpace = new Matrix4x4[_parts.Count];
			for (var p = 0; p < _parts.Count; p++)
			{
				Transform t = _parts[p].Transform;
				if (t)
					_partToSpace[p] = worldToSpace * t.localToWorldMatrix;
			}
			foreach (EditPart part in _parts)
			{
				Vector3[] verts = part.LocalVertices;
				Vector3[] norms = part.LocalNormals;
				if (verts == null)
					continue;
				int offset = part.Offset;
				int count = Mathf.Min(verts.Length, part.VertexCount);
				bool hasNormals = _normals != null && norms != null && norms.Length == verts.Length;
				// Single-part sessions use the renderer's own space, so copy verbatim (no float drift).
				if (part.Transform == Space)
				{
					System.Array.Copy(verts, 0, _positions, offset, count);
					if (hasNormals)
						System.Array.Copy(norms, 0, _normals, offset, count);
					continue;
				}
				Matrix4x4 m = worldToSpace * part.Transform.localToWorldMatrix;
				for (var i = 0; i < count; i++)
				{
					_positions[offset + i] = m.MultiplyPoint3x4(verts[i]);
					if (hasNormals)
						_normals[offset + i] = m.MultiplyVector(norms[i]).normalized;
				}
			}

			_bvh.MarkDirty();
			if (VertexCount == 0)
			{
				_grid = null;
				return;
			}
			Bounds bounds = ComputeBounds(_positions);
			if (_grid != null)
				_grid.Rebuild(_positions, bounds);
			else
				_grid = new SpatialHashGrid(_positions, bounds);
		}

		private void BuildRestTopology()
		{
			var triangles = new List<int>();
			var rest = new Vector3[VertexCount];
			var restComplete = true;
			using (MeshHelper.ForceReadable())
				foreach (EditPart part in _parts)
				{
					Mesh mesh = MeshHelper.GetMesh(part.Renderer);
					if (!mesh)
					{
						restComplete = false;
						continue;
					}
					int offset = part.Offset;
					part.TopologyMeshId = mesh.GetInstanceID();
					part.FaceOffset = triangles.Count / 3;
					int[] partTriangles = mesh.triangles;
					part.FaceCount = partTriangles.Length / 3;
					foreach (int t in partTriangles)
						triangles.Add(t + offset);
					Vector3[] verts = mesh.vertices;
					if (verts == null || verts.Length != part.VertexCount)
					{
						restComplete = false;
						continue;
					}
					System.Array.Copy(verts, 0, rest, offset, verts.Length);
				}
			RestTriangles = triangles.ToArray();
			RestPositions = restComplete ? rest : null;
		}

		private static Bounds ComputeBounds(Vector3[] points)
		{
			Vector3 min = points[0];
			Vector3 max = points[0];
			for (var i = 1; i < points.Length; i++)
			{
				min = Vector3.Min(min, points[i]);
				max = Vector3.Max(max, points[i]);
			}
			var b = new Bounds();
			b.SetMinMax(min, max);
			return b;
		}

		private readonly List<EditPart> _parts = new List<EditPart>();
		private readonly HashSet<int> _selectedVertices = new HashSet<int>();
		private Vector3[] _positions;
		private Vector3[] _normals;
		private Matrix4x4[] _partToSpace;  // each part's renderer-to-Space matrix as of the last RebuildCombined
		private readonly TriangleBvh _bvh = new TriangleBvh();  // over RestTriangles at _positions; picking unless _usePhysicsPicking
		private bool _usePhysicsPicking;
		private const float MaxPickDistance = 1000f;
		private SpatialHashGrid _grid;
		private readonly BrushResult _brushResultCache = new BrushResult
		{
			AffectedVertices = new Dictionary<int, float>()
		};
	}
}

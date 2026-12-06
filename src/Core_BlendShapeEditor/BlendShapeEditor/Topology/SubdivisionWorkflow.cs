using System.Collections.Generic;
using UnityEngine;
using BSC = BlendshapeCreator.BlendshapeCreator;

namespace BlendShapeEditor.Topology
{
	public struct SubdivisionOutcome
	{
		public bool Succeeded;
		public string Message;
		public int ResultVertexCount;
		public SubdivisionResult Result;
		public int ShapesMigrated;
		public int LayerStacksDropped;

		public static SubdivisionOutcome Failure(string message)
		{
			return new SubdivisionOutcome { Message = message };
		}
	}

	/// The user-facing operation: subdivide part of one renderer and bring everything that depends on its
	/// vertex layout along. Everything that can fail is checked before anything is changed, so a refused
	/// request leaves the mesh, the saved record and all shapes untouched.
	public static class SubdivisionWorkflow
	{
		/// The weld tolerance a subdivision of this renderer must use: the one its first subdivision was made
		/// with, so replay stays consistent, or otherwise the requested radius, never below the minimum.
		public static float ResolveWeldTolerance(ITopologyOwner owner, Renderer renderer, float requestedRadius)
		{
			string path = owner.RootTransform.GetPathToChild(renderer.transform);
			SubdivisionRecord earlier = owner.Subdivisions.Find(path);
			return earlier != null ? earlier.WeldTolerance : Mathf.Max(requestedRadius, WeldMap.MinimumTolerance);
		}

		/// The caller must leave edit mode first: the renderer's old mesh is destroyed if this plugin built it.
		/// `weldRadius` is how close vertices must be to count as one spot on a seam.
		public static SubdivisionOutcome Subdivide(ITopologyOwner owner, Renderer renderer, FaceSelection selection,
			int levels, float weldRadius)
		{
			if (!renderer || !renderer.transform.IsChildOf(owner.RootTransform))
				return SubdivisionOutcome.Failure("The renderer does not belong to this object.");
			if (!owner.CanSubdivide(renderer, out string reason))
				return SubdivisionOutcome.Failure(reason);
			if (!TryPrepare(renderer, selection, levels, out MeshData source, out List<FaceSelection> plan, out string failure))
				return SubdivisionOutcome.Failure(failure);

			string path = owner.RootTransform.GetPathToChild(renderer.transform);
			float tolerance = ResolveWeldTolerance(owner, renderer, weldRadius);

			SubdivisionResult result = SubdivisionPipeline.Run(source, plan, TopologyLimits.VertexCeiling, tolerance,
				out failure);
			if (result == null)
				return SubdivisionOutcome.Failure(failure);

			Mesh previous = RendererMesh.Get(renderer);
			Mesh subdivided = MeshAdapter.Build(previous, result);

			Record(owner.Subdivisions, path, source, plan, result, tolerance);
			SubdividedMeshes.Register(subdivided);
			RendererMesh.Set(renderer, subdivided);
			SubdividedMeshes.Release(previous);

			return new SubdivisionOutcome
			{
				Succeeded = true,
				ResultVertexCount = result.ResultVertexCount,
				Result = result,
				ShapesMigrated = BscRecordMigrator.Migrate(BlendShapeCreatorBridge.GetBlendShapeData(owner.RootTransform),
					path, result),
				LayerStacksDropped = owner.RemapLayers(path, result)
			};
		}

		private static bool TryPrepare(Renderer renderer, FaceSelection selection, int levels, out MeshData source,
			out List<FaceSelection> plan, out string failure)
		{
			plan = null;
			if (selection.Kind == FaceSelectionKind.Inherited)
			{
				source = null;
				failure = "The first level needs an explicit selection.";
				return false;
			}
			if (!MeshAdapter.TryRead(RendererMesh.Get(renderer), out source, out failure))
				return false;

			int count = Mathf.Clamp(levels, 1, TopologyLimits.MaxSubdivisionLevelsPerOperation);
			plan = new List<FaceSelection>(count) { selection };
			for (var level = 1; level < count; level++)
				plan.Add(FaceSelection.Inherited);
			return true;
		}

		/// A renderer subdivided again extends its existing record: new levels refer to faces of the mesh as it
		/// stands, which is exactly where replay of the earlier levels leaves off.
		private static void Record(SubdivisionData data, string path, MeshData source, List<FaceSelection> levels,
			SubdivisionResult result, float weldTolerance)
		{
			SubdivisionRecord record = data.Find(path);
			if (record == null)
			{
				record = new SubdivisionRecord
				{
					RendererPath = path,
					SourceVertexCount = source.VertexCount,
					SourceTriangleCount = source.TriangleCount,
					WeldTolerance = weldTolerance
				};
				data.Records.Add(record);
			}
			record.Levels.AddRange(levels);
			record.ResultVertexCount = result.ResultVertexCount;
		}
	}
}

using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Re-applies saved subdivisions to freshly loaded meshes. Safe to call any number of times: a renderer
	/// whose mesh already has the recorded size is skipped, and one whose mesh does not match the record's
	/// source is left alone with a warning instead of being corrupted.
	public static class TopologyReplay
	{
		public static void Run(Transform root, SubdivisionData data)
		{
			foreach (SubdivisionRecord record in data.Records)
				Replay(root, record);
		}

		private static void Replay(Transform root, SubdivisionRecord record)
		{
			Renderer renderer = BlendShapeEditorCharaController.FindRendererByPath(root, record.RendererPath);
			Mesh current = renderer ? RendererMesh.Get(renderer) : null;
			if (!current || current.vertexCount == record.ResultVertexCount)
				return;

			if (!MeshAdapter.TryRead(current, out MeshData source, out string failure))
			{
				BlendShapeEditorPlugin.Logger.LogWarning($"Cannot replay subdivision of '{record.RendererPath}': {failure}");
				return;
			}
			if (source.VertexCount != record.SourceVertexCount || source.TriangleCount != record.SourceTriangleCount)
			{
				BlendShapeEditorPlugin.Logger.LogWarning(
					$"Skipped subdivision of '{record.RendererPath}': the mesh has {source.VertexCount} vertices but the " +
					$"card was made with {record.SourceVertexCount}.");
				return;
			}

			SubdivisionResult result = SubdivisionPipeline.Run(source, record.Levels, TopologyLimits.FormatCeiling, record.WeldTolerance,
				out failure);
			if (result == null || result.ResultVertexCount != record.ResultVertexCount)
			{
				BlendShapeEditorPlugin.Logger.LogWarning(
					$"Cannot replay subdivision of '{record.RendererPath}': {failure ?? "the result does not match the record"}.");
				return;
			}

			Mesh subdivided = MeshAdapter.Build(current, result);
			SubdividedMeshes.Register(subdivided);
			RendererMesh.Set(renderer, subdivided);
			SubdividedMeshes.Release(current);
		}
	}
}

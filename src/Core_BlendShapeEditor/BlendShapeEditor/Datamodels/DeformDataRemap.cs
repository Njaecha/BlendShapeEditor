using System;
using System.Collections.Generic;
using BlendShapeEditor.Api;
using UnityEngine;
using BSE = BlendShapeEditor.BlendShapeEditorPlugin;

namespace BlendShapeEditor
{
	/// Carries layer stacks over a change of a renderer's mesh (see IEditContext.ChangeTopology).
	public static class DeformDataRemap
	{
		/// Remaps every stack in `stacks` that covers `renderer`. A stack shared by several renderers has its deltas laid
		/// out part after part in key order; only the changed renderer's slice is remapped. A stack whose layers don't fit
		/// the old layout is cleared rather than left misaligned.
		public static void Remap(IEnumerable<DeformData> stacks, Transform root, Renderer renderer, IVertexRemap remap)
		{
			if (!root || !renderer || remap == null)
				return;
			string path = root.GetPathToChild(renderer.transform);
			foreach (DeformData data in stacks)
			{
				if (data == null || !data.HasLayers)
					continue;
				string[] keys = data.Key.Split('|');
				int changed = Array.IndexOf(keys, path);
				if (changed < 0)
					continue;

				var counts = new int[keys.Length];
				var total = 0;
				for (var k = 0; k < keys.Length; k++)
				{
					counts[k] = k == changed ? remap.SourceVertexCount : VertexCountAt(root, keys[k]);
					total += counts[k];
				}

				var fits = true;
				foreach (DeformLayer layer in data.Layers)
					fits &= layer.Deltas.Length == total;
				if (!fits)
				{
					BSE.Logger.LogWarning($"Layers of '{data.Key}' don't match the mesh they were made on; cleared after its mesh changed");
					data.ClearLayers();
					continue;
				}

				foreach (DeformLayer layer in data.Layers)
					layer.Deltas = RemapSlice(layer.Deltas, counts, changed, remap);
				data.InvalidateDisplayDelta();
			}
		}

		private static Vector3[] RemapSlice(Vector3[] deltas, int[] counts, int changed, IVertexRemap remap)
		{
			var result = new List<Vector3>(deltas.Length - counts[changed] + remap.ResultVertexCount);
			var offset = 0;
			for (var k = 0; k < counts.Length; k++)
			{
				var slice = new Vector3[counts[k]];
				Array.Copy(deltas, offset, slice, 0, slice.Length);
				offset += slice.Length;
				result.AddRange(k == changed ? remap.Remap(slice) ?? new Vector3[remap.ResultVertexCount] : slice);
			}
			return result.ToArray();
		}

		private static int VertexCountAt(Transform root, string path)
		{
			Transform t = string.IsNullOrEmpty(path) ? root : root.Find(path);
			Renderer renderer = t ? t.GetComponent<Renderer>() : null;
			Mesh mesh = renderer ? MeshHelper.GetMesh(renderer) : null;
			return mesh ? mesh.vertexCount : 0;
		}
	}
}

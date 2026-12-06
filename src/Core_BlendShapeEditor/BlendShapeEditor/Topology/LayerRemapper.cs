using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// Keeps unbaked sculpt layers consistent with a mesh that just gained vertices.
	internal static class LayerRemapper
	{
		private const char KeySeparator = '|';

		/// Layer stacks for the renderer itself are expanded in place. A stack shared with other renderers
		/// stores its parts back to back, so it cannot be widened without knowing the other parts' sizes;
		/// those are dropped and counted so the caller can tell the user.
		public static int Remap(Dictionary<string, DeformData> stacks, string rendererPath, SubdivisionResult result)
		{
			List<string> shared = null;
			foreach (KeyValuePair<string, DeformData> stack in stacks)
			{
				if (stack.Key == rendererPath)
					Expand(stack.Value, result);
				else if (IsPartOf(stack.Key, rendererPath))
					(shared ?? (shared = new List<string>())).Add(stack.Key);
			}

			if (shared == null)
				return 0;
			foreach (string key in shared)
				stacks.Remove(key);
			return shared.Count;
		}

		private static void Expand(DeformData data, SubdivisionResult result)
		{
			foreach (DeformLayer layer in data.Layers)
			{
				Vector3[] expanded = result.Expand(layer.Deltas);
				if (expanded != null)
				{
					layer.Deltas = expanded;
					layer.Dirty = true;
				}
				else
					layer.Reset(result.ResultVertexCount);
			}
			data.InvalidateDisplayDelta();
		}

		private static bool IsPartOf(string stackKey, string rendererPath)
		{
			foreach (string part in stackKey.Split(KeySeparator))
				if (part == rendererPath)
					return true;
			return false;
		}
	}
}

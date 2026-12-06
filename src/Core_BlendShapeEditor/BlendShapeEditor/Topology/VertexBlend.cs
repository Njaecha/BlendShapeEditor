using UnityEngine;

namespace BlendShapeEditor.Topology
{
	/// How each vertex attribute is derived for a vertex created halfway along an edge. None of these allocate.
	internal static class VertexBlend
	{
		private const float DegenerateSqrMagnitude = 1e-12f;
		private const int BoneSlotCount = 4;

		public static Vector3 BlendNormal(Vector3 a, Vector3 b)
		{
			Vector3 sum = a + b;
			return sum.sqrMagnitude > DegenerateSqrMagnitude ? sum.normalized : a;
		}

		public static Vector4 BlendTangent(Vector4 a, Vector4 b)
		{
			Vector3 direction = BlendNormal(new Vector3(a.x, a.y, a.z), new Vector3(b.x, b.y, b.z));
			return new Vector4(direction.x, direction.y, direction.z, a.w);
		}

		public static Color32 BlendColor(Color32 a, Color32 b)
		{
			return new Color32((byte)((a.r + b.r) >> 1), (byte)((a.g + b.g) >> 1), (byte)((a.b + b.b) >> 1),
				(byte)((a.a + b.a) >> 1));
		}

		/// Averages the influences of both vertices and keeps the four strongest. Ties resolve to the lower
		/// scratch slot, so the result never depends on anything but the two inputs.
		public static BoneWeight BlendBoneWeight(BoneWeight a, BoneWeight b)
		{
			var count = 0;
			count = Accumulate(a.boneIndex0, a.weight0, count);
			count = Accumulate(a.boneIndex1, a.weight1, count);
			count = Accumulate(a.boneIndex2, a.weight2, count);
			count = Accumulate(a.boneIndex3, a.weight3, count);
			count = Accumulate(b.boneIndex0, b.weight0, count);
			count = Accumulate(b.boneIndex1, b.weight1, count);
			count = Accumulate(b.boneIndex2, b.weight2, count);
			count = Accumulate(b.boneIndex3, b.weight3, count);

			int kept = count < BoneSlotCount ? count : BoneSlotCount;
			for (var slot = 0; slot < kept; slot++)
				MoveStrongestTo(slot, count);

			var total = 0f;
			for (var slot = 0; slot < kept; slot++)
				total += _weights[slot];

			var result = default(BoneWeight);
			if (!(total > 0f))
				return result;

			float scale = 1f / total;
			if (kept > 0) { result.boneIndex0 = _bones[0]; result.weight0 = _weights[0] * scale; }
			if (kept > 1) { result.boneIndex1 = _bones[1]; result.weight1 = _weights[1] * scale; }
			if (kept > 2) { result.boneIndex2 = _bones[2]; result.weight2 = _weights[2] * scale; }
			if (kept > 3) { result.boneIndex3 = _bones[3]; result.weight3 = _weights[3] * scale; }
			return result;
		}

		private static int Accumulate(int bone, float weight, int count)
		{
			if (!(weight > 0f))
				return count;
			weight *= 0.5f;
			for (var i = 0; i < count; i++)
			{
				if (_bones[i] != bone) continue;
				_weights[i] += weight;
				return count;
			}
			_bones[count] = bone;
			_weights[count] = weight;
			return count + 1;
		}

		private static void MoveStrongestTo(int slot, int count)
		{
			int strongest = slot;
			for (int i = slot + 1; i < count; i++)
				if (_weights[i] > _weights[strongest])
					strongest = i;
			if (strongest == slot) return;

			int bone = _bones[slot];
			float weight = _weights[slot];
			_bones[slot] = _bones[strongest];
			_weights[slot] = _weights[strongest];
			_bones[strongest] = bone;
			_weights[strongest] = weight;
		}

		// Scratch space for one blend: two vertices contribute at most eight influences. Main thread only.
		private static readonly int[] _bones = new int[2 * BoneSlotCount];
		private static readonly float[] _weights = new float[2 * BoneSlotCount];
	}
}

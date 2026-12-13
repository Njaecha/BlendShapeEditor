using UnityEngine;

namespace BlendShapeEditor
{
	/// Projects world points to screen pixels the way Camera.WorldToScreenPoint does (camera pixel rect, Y up),
	/// but with the camera's matrices fetched once instead of on every call. Meant for loops over every vertex,
	/// where WorldToScreenPoint's per-call engine round trip dominates. Capture a new one per frame / per query.
	internal struct ScreenProjector
	{
		private readonly Matrix4x4 _viewProj;
		private readonly Matrix4x4 _view;
		private readonly float _centerX, _centerY, _halfWidth, _halfHeight;

		public ScreenProjector(Camera camera)
		{
			_view = camera.worldToCameraMatrix;
			_viewProj = camera.projectionMatrix * _view;
			Rect rect = camera.pixelRect;
			_halfWidth = rect.width * 0.5f;
			_halfHeight = rect.height * 0.5f;
			_centerX = rect.x + _halfWidth;
			_centerY = rect.y + _halfHeight;
		}

		/// The view-projection matrix this projector was built with, for telling whether the camera changed.
		public Matrix4x4 ViewProjection => _viewProj;

		/// Screen position of world point `p`. False (and nothing useful in x/y) when `p` is not in front of
		/// the camera, i.e. where WorldToScreenPoint's z would be <= 0.
		public bool Project(Vector3 p, out float x, out float y)
		{
			// Camera space looks down -Z, so the depth WorldToScreenPoint reports as z is minus the view z.
			float depth = -(_view.m20 * p.x + _view.m21 * p.y + _view.m22 * p.z + _view.m23);
			if (depth <= 0f)
			{
				x = y = 0f;
				return false;
			}
			Matrix4x4 m = _viewProj;
			float w = m.m30 * p.x + m.m31 * p.y + m.m32 * p.z + m.m33;
			float invW = 1f / w;
			x = _centerX + (m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03) * invW * _halfWidth;
			y = _centerY + (m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13) * invW * _halfHeight;
			return true;
		}
	}
}

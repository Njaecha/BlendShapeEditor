using System.Collections.Generic;
using UnityEngine;

namespace BlendShapeEditor
{
	/// Smooths the visible surface (every layer plus the original mesh), keeping its overall shape: each dab fits a
	/// quadratic height field h(x, y) = a·x² + b·xy + c·y² + d·x + e·y + f to the vertices under the brush, over the
	/// brush's average plane, and pulls them along the plane normal toward it. A quadratic can follow the broad
	/// roundness of e.g. a cheek but not ripples smaller than the brush, so those are what get removed.
	public class SurfaceSmoothTool : IDeformTool
	{
		public float Direction { get; set; } = 1f;

		/// Vertices whose normal faces further away from the brush's average normal than this (dot product) are
		/// neither fitted nor moved: they belong to geometry folding back under the brush (inside of a lip, eyelid),
		/// which a height field over the brush plane can't describe.
		private const float MinNormalAlignment = 0f;

		private const int Terms = 6;
		private readonly double[,] _ata = new double[Terms, Terms];
		private readonly double[] _atb = new double[Terms];
		private readonly double[] _basis = new double[Terms];
		private readonly double[] _coeffs = new double[Terms];
		private readonly List<int> _indices = new List<int>();
		private readonly List<Vector3> _local = new List<Vector3>();

		public void Apply(DeformSurface surface, BrushResult brushResult, Camera camera, Dictionary<int, Vector3> displacements)
		{
			if (surface == null || brushResult == null || brushResult.AffectedVertices.Count == 0)
				return;

			// Brush frame: average position and normal of the vertices under the brush (unweighted, so the rim,
			// which defines the overall shape, counts as much as the centre).
			Vector3 centre = Vector3.zero;
			Vector3 normal = Vector3.zero;
			var count = 0;
			foreach (int idx in brushResult.AffectedVertices.Keys)
			{
				if (!surface.IsValid(idx))
					continue;
				centre += surface.GetPosition(idx);
				normal += surface.GetNormal(idx);
				count++;
			}
			if (count == 0)
				return;
			centre /= count;
			normal = normal.sqrMagnitude > 1e-12f ? normal.normalized : brushResult.HitNormal.normalized;
			if (normal.sqrMagnitude < 0.5f)
				return;

			Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
			Vector3 bitangent = Vector3.Cross(normal, tangent);

			// Vertices in (x, y, height) relative to the frame; x/y normalized by the largest in-plane distance so
			// the normal equations stay well conditioned regardless of mesh scale.
			_indices.Clear();
			_local.Clear();
			var extent = 0f;
			foreach (int idx in brushResult.AffectedVertices.Keys)
			{
				if (!surface.IsValid(idx))
					continue;
				if (surface.HasNormals && Vector3.Dot(surface.GetNormal(idx), normal) < MinNormalAlignment)
					continue;
				Vector3 d = surface.GetPosition(idx) - centre;
				var p = new Vector3(Vector3.Dot(d, tangent), Vector3.Dot(d, bitangent), Vector3.Dot(d, normal));
				extent = Mathf.Max(extent, Mathf.Abs(p.x), Mathf.Abs(p.y));
				_indices.Add(idx);
				_local.Add(p);
			}
			if (_indices.Count < 3 || extent < 1e-9f)
				return;
			float invExtent = 1f / extent;

			if (!FitQuadric(invExtent))
				return;

			for (var i = 0; i < _indices.Count; i++)
			{
				int idx = _indices[i];
				Vector3 p = _local[i];
				double fitted = Evaluate(p.x * invExtent, p.y * invExtent);
				float falloff = brushResult.AffectedVertices[idx];
				displacements.AddDisplacement(idx, normal * ((float)fitted - p.z) * falloff);
			}
		}

		/// Least-squares fit of the height field via the normal equations. A small ridge term on the non-constant
		/// coefficients keeps the system solvable when the vertices don't pin down a full quadric (few vertices, or
		/// all along one line); it pulls those coefficients toward a flat plane, i.e. degrades to Flatten.
		private bool FitQuadric(float invExtent)
		{
			System.Array.Clear(_ata, 0, _ata.Length);
			System.Array.Clear(_atb, 0, _atb.Length);
			for (var i = 0; i < _local.Count; i++)
			{
				Vector3 p = _local[i];
				FillBasis(p.x * invExtent, p.y * invExtent);
				for (var r = 0; r < Terms; r++)
				{
					_atb[r] += _basis[r] * p.z;
					for (var c = 0; c < Terms; c++)
						_ata[r, c] += _basis[r] * _basis[c];
				}
			}
			double ridge = 1e-4 * _local.Count;
			for (var r = 0; r < Terms - 1; r++)
				_ata[r, r] += ridge;
			return Solve();
		}

		private void FillBasis(double x, double y)
		{
			_basis[0] = x * x;
			_basis[1] = x * y;
			_basis[2] = y * y;
			_basis[3] = x;
			_basis[4] = y;
			_basis[5] = 1.0;
		}

		private double Evaluate(double x, double y)
		{
			FillBasis(x, y);
			double h = 0.0;
			for (var i = 0; i < Terms; i++)
				h += _coeffs[i] * _basis[i];
			return h;
		}

		/// Gaussian elimination with partial pivoting on _ata · _coeffs = _atb (both are consumed).
		private bool Solve()
		{
			for (var col = 0; col < Terms; col++)
			{
				int pivot = col;
				for (int r = col + 1; r < Terms; r++)
					if (System.Math.Abs(_ata[r, col]) > System.Math.Abs(_ata[pivot, col]))
						pivot = r;
				if (System.Math.Abs(_ata[pivot, col]) < 1e-12)
					return false;
				if (pivot != col)
				{
					for (var c = 0; c < Terms; c++)
					{
						double t = _ata[col, c];
						_ata[col, c] = _ata[pivot, c];
						_ata[pivot, c] = t;
					}
					double tb = _atb[col];
					_atb[col] = _atb[pivot];
					_atb[pivot] = tb;
				}
				for (int r = col + 1; r < Terms; r++)
				{
					double f = _ata[r, col] / _ata[col, col];
					if (f == 0.0)
						continue;
					for (int c = col; c < Terms; c++)
						_ata[r, c] -= f * _ata[col, c];
					_atb[r] -= f * _atb[col];
				}
			}
			for (int r = Terms - 1; r >= 0; r--)
			{
				double sum = _atb[r];
				for (int c = r + 1; c < Terms; c++)
					sum -= _ata[r, c] * _coeffs[c];
				_coeffs[r] = sum / _ata[r, r];
			}
			return true;
		}
	}
}

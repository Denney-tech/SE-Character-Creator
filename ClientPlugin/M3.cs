using System;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// A rotation matrix in column convention (world = parent × local, a point turns as M × p), as the
	/// groundwork's offline tool wrote it. The game's matrices are row-vector (XNA): its rotation part is the
	/// transpose of this one, and a quaternion gives the same rotation either way.
	/// </summary>
	public struct M3
	{
		public static readonly M3 Identity = new M3 { A = 1, E = 1, I = 1 };

		// rows: (A B C) (D E F) (G H I)
		public double A;
		public double B;
		public double C;
		public double D;
		public double E;
		public double F;
		public double G;
		public double H;
		public double I;

		public M3 T => new M3 { A = A, B = D, C = G, D = B, E = E, F = H, G = C, H = F, I = I };

		public static M3 operator *(M3 m, M3 n) => new M3
		{
			A = (m.A * n.A) + (m.B * n.D) + (m.C * n.G),
			B = (m.A * n.B) + (m.B * n.E) + (m.C * n.H),
			C = (m.A * n.C) + (m.B * n.F) + (m.C * n.I),
			D = (m.D * n.A) + (m.E * n.D) + (m.F * n.G),
			E = (m.D * n.B) + (m.E * n.E) + (m.F * n.H),
			F = (m.D * n.C) + (m.E * n.F) + (m.F * n.I),
			G = (m.G * n.A) + (m.H * n.D) + (m.I * n.G),
			H = (m.G * n.B) + (m.H * n.E) + (m.I * n.H),
			I = (m.G * n.C) + (m.H * n.F) + (m.I * n.I),
		};

		public static V3 operator *(M3 m, V3 v) => new V3(
			(m.A * v.X) + (m.B * v.Y) + (m.C * v.Z),
			(m.D * v.X) + (m.E * v.Y) + (m.F * v.Z),
			(m.G * v.X) + (m.H * v.Y) + (m.I * v.Z));

		/// <summary>The rotation of quaternion q (x, y, z, w), the standard active rotation.</summary>
		public static M3 FromQuat(Quaternion q)
		{
			double x = q.X, y = q.Y, z = q.Z, w = q.W;
			double n = (x * x) + (y * y) + (z * z) + (w * w);
			double s = n > 1e-12 ? 2.0 / n : 0.0;
			return new M3
			{
				A = 1 - (s * ((y * y) + (z * z))),
				B = s * ((x * y) - (z * w)),
				C = s * ((x * z) + (y * w)),
				D = s * ((x * y) + (z * w)),
				E = 1 - (s * ((x * x) + (z * z))),
				F = s * ((y * z) - (x * w)),
				G = s * ((x * z) - (y * w)),
				H = s * ((y * z) + (x * w)),
				I = 1 - (s * ((x * x) + (y * y))),
			};
		}

		/// <summary>The rotation of rotation vector v (axis × angle in radians).</summary>
		public static M3 FromRotVec(V3 v)
		{
			double th = v.Length;
			if (th < 1e-12)
				return Identity;
			V3 a = v * (1.0 / th);
			double c = Math.Cos(th), s = Math.Sin(th), t = 1 - c;
			return new M3
			{
				A = (t * a.X * a.X) + c,
				B = (t * a.X * a.Y) - (s * a.Z),
				C = (t * a.X * a.Z) + (s * a.Y),
				D = (t * a.X * a.Y) + (s * a.Z),
				E = (t * a.Y * a.Y) + c,
				F = (t * a.Y * a.Z) - (s * a.X),
				G = (t * a.X * a.Z) - (s * a.Y),
				H = (t * a.Y * a.Z) + (s * a.X),
				I = (t * a.Z * a.Z) + c,
			};
		}

		/// <summary>The shortest rotation turning direction a onto direction b.</summary>
		public static M3 Between(V3 a, V3 b)
		{
			a = a.Normalized;
			b = b.Normalized;
			V3 v = V3.Cross(a, b);
			double s = v.Length, c = V3.Dot(a, b);
			if (s < 1e-9)
				return c < 0 ? FromRotVec(V3.Across(a) * Math.PI) : Identity;
			return FromRotVec(v * (Math.Atan2(s, c) / s));
		}

		/// <summary>The quaternion of this rotation (Shepperd's method), w kept non-negative.</summary>
		public Quaternion ToQuat()
		{
			double x, y, z, w;
			double tr = A + E + I;
			if (tr > 0)
			{
				double s = Math.Sqrt(tr + 1.0) * 2;
				w = 0.25 * s;
				x = (H - F) / s;
				y = (C - G) / s;
				z = (D - B) / s;
			}
			else if (A > E && A > I)
			{
				double s = Math.Sqrt(1.0 + A - E - I) * 2;
				w = (H - F) / s;
				x = 0.25 * s;
				y = (B + D) / s;
				z = (C + G) / s;
			}
			else if (E > I)
			{
				double s = Math.Sqrt(1.0 + E - A - I) * 2;
				w = (C - G) / s;
				x = (B + D) / s;
				y = 0.25 * s;
				z = (F + H) / s;
			}
			else
			{
				double s = Math.Sqrt(1.0 + I - A - E) * 2;
				w = (D - B) / s;
				x = (C + G) / s;
				y = (F + H) / s;
				z = 0.25 * s;
			}
			if (w < 0)
			{
				x = -x;
				y = -y;
				z = -z;
				w = -w;
			}
			double n = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
			return new Quaternion((float)(x / n), (float)(y / n), (float)(z / n), (float)(w / n));
		}

		/// <summary>This rotation as a rotation vector (axis × angle, the angle in [0, π]).</summary>
		public V3 ToRotVec()
		{
			Quaternion q = ToQuat();
			double sn = Math.Sqrt((q.X * (double)q.X) + (q.Y * (double)q.Y) + (q.Z * (double)q.Z));
			if (sn < 1e-12)
				return V3.Zero;
			double th = 2 * Math.Atan2(sn, q.W);
			return new V3(q.X, q.Y, q.Z) * (th / sn);
		}

		/// <summary>The share f of this rotation: the same axis, f times the angle.</summary>
		public M3 Frac(double f) => FromRotVec(ToRotVec() * f);
	}
}

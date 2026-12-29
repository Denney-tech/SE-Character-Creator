using System;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>A double-precision 3-vector for the pose maths.</summary>
	public struct V3
	{
		public static readonly V3 Zero;

		public double X;
		public double Y;
		public double Z;

		public V3(double x, double y, double z)
		{
			X = x;
			Y = y;
			Z = z;
		}

		public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

		public V3 Normalized
		{
			get
			{
				double l = Length;
				return l > 1e-12 ? this * (1.0 / l) : Zero;
			}
		}

		public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

		public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

		public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);

		public static V3 operator *(V3 a, double s) => new V3(a.X * s, a.Y * s, a.Z * s);

		public static V3 operator *(double s, V3 a) => new V3(a.X * s, a.Y * s, a.Z * s);

		public static double Dot(V3 a, V3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

		public static V3 Cross(V3 a, V3 b) => new V3((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

		/// <summary>A direction at right angles to v, always the same for the same v.</summary>
		public static V3 Across(V3 v) => Cross(v, Math.Abs(v.X) < 0.6 * v.Length ? new V3(1, 0, 0) : new V3(0, 1, 0)).Normalized;

		public static V3 From(Vector3 v) => new V3(v.X, v.Y, v.Z);

		public Vector3 ToVector3() => new Vector3((float)X, (float)Y, (float)Z);
	}
}

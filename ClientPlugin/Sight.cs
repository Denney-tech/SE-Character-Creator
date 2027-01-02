using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Finds what a piece of clothing hides by looking out from the skin. Many pieces are sewn from separate panels, so the
	/// edges of their faces do not tell where they are open: a seam looks like a hem. What can be seen from outside does.
	/// </summary>
	sealed class Sight
	{
		const float Cell = 0.025f;
		const float Far = 0.4f;             // m a look goes: from one thigh through the other
		const float Below = 0.004f;         // m under the skin the look starts, as skin may come through cloth that far
		const int Slits = 1;                // looks that may get out where panels do not quite meet

		const float Group = 0.015f;         // m: open points this close belong to one opening
		const float Opening = 0.0015f;      // m2 of skin seen through it that make one

		static readonly Vector3[] Looks = Spread();

		readonly Vector3[] m_corners;       // three to a face
		readonly Vector3 m_low;
		readonly int m_wide;
		readonly int m_high;
		readonly int m_deep;
		readonly int[] m_first;             // of each cell, into m_faces
		readonly int[] m_faces;

		Sight(IList<int> cloth, Vector3[] at)
		{
			m_corners = new Vector3[cloth.Count];
			m_low = new Vector3(float.MaxValue);
			var top = new Vector3(float.MinValue);
			for (int i = 0; i < m_corners.Length; i++)
			{
				m_corners[i] = at[cloth[i]];
				m_low = Vector3.Min(m_low, m_corners[i]);
				top = Vector3.Max(top, m_corners[i]);
			}
			m_wide = (int)((top.X - m_low.X) / Cell) + 1;
			m_high = (int)((top.Y - m_low.Y) / Cell) + 1;
			m_deep = (int)((top.Z - m_low.Z) / Cell) + 1;
			m_first = new int[(m_wide * m_high * m_deep) + 1];
			Fill((cell, face) => m_first[cell + 1]++);
			for (int i = 1; i < m_first.Length; i++)
				m_first[i] += m_first[i - 1];
			m_faces = new int[m_first[m_first.Length - 1]];
			var next = (int[])m_first.Clone();
			Fill((cell, face) => m_faces[next[cell]++] = face);
		}

		/// <summary>
		/// The points of skin that nobody can see from outside the cloth, and how far each lies from the nearest one that can be
		/// seen (at most far). Openings as small as those between two panels that do not quite meet are none.
		/// </summary>
		public static Dictionary<int, float> Inside(IList<int> skin, IList<int> cloth, Vector3[] at, float far)
		{
			var inside = new Dictionary<int, float>();
			if (cloth.Count < 3)
				return inside;
			var sight = new Sight(cloth, at);
			var normals = new Dictionary<Vector3, Vector3>();       // by place: the body's parts meet in points of their own
			for (int i = 0; i + 2 < skin.Count; i += 3)
			{
				Vector3 a = at[skin[i]];
				Vector3 face = Vector3.Cross(at[skin[i + 2]] - a, at[skin[i + 1]] - a);     // outward: the game's faces run clockwise
				for (int k = i; k < i + 3; k++)
				{
					normals.TryGetValue(at[skin[k]], out Vector3 sum);
					normals[at[skin[k]]] = sum + face;
				}
			}
			var points = new List<Vector3>(normals.Keys);
			var open = new bool[points.Count];
			Parallel.For(0, open.Length, i => open[i] = sight.IsSeen(points[i], normals[points[i]]));
			Dictionary<Vector3I, List<Vector3>> seen = Openings(points, open, normals, far);
			var deep = new Dictionary<Vector3, float>();
			for (int i = 0; i < open.Length; i++)
				deep[points[i]] = Nearest(seen, points[i], far);
			foreach (int s in skin)
			{
				if (deep[at[s]] > 0)
					inside[s] = deep[at[s]];
			}
			return inside;
		}

		/// <summary>The open points in cells as wide as cell, without small groups of them.</summary>
		static Dictionary<Vector3I, List<Vector3>> Openings(List<Vector3> points, bool[] open, Dictionary<Vector3, Vector3> normals, float cell)
		{
			var near = new Dictionary<Vector3I, List<Vector3>>();
			for (int i = 0; i < open.Length; i++)
			{
				if (open[i])
					Put(near, points[i], Group);
			}
			var seen = new Dictionary<Vector3I, List<Vector3>>();
			var done = new HashSet<Vector3I>();
			foreach (Vector3I start in near.Keys)
			{
				if (!done.Add(start))
					continue;
				var group = new List<Vector3I> { start };
				float area = 0;
				for (int k = 0; k < group.Count; k++)
				{
					foreach (Vector3 p in near[group[k]])
						area += normals[p].Length() / 6;        // twice each face's area, given to three corners
					foreach (Vector3I beside in Around(group[k]))
					{
						if (near.ContainsKey(beside) && done.Add(beside))
							group.Add(beside);
					}
				}
				if (area < Opening)
					continue;
				foreach (Vector3I c in group)
				{
					foreach (Vector3 p in near[c])
						Put(seen, p, cell);
				}
			}
			return seen;
		}

		static void Put(Dictionary<Vector3I, List<Vector3>> cells, Vector3 p, float wide)
		{
			Vector3I cell = Vector3I.Floor(p / wide);
			if (!cells.TryGetValue(cell, out List<Vector3> list))
				cells.Add(cell, list = new List<Vector3>());
			list.Add(p);
		}

		static IEnumerable<Vector3I> Around(Vector3I cell)
		{
			for (int x = -1; x <= 1; x++)
			{
				for (int y = -1; y <= 1; y++)
				{
					for (int z = -1; z <= 1; z++)
						yield return cell + new Vector3I(x, y, z);
				}
			}
		}

		static float Nearest(Dictionary<Vector3I, List<Vector3>> seen, Vector3 p, float far)
		{
			float best = far * far;
			foreach (Vector3I cell in Around(Vector3I.Floor(p / far)))
			{
				if (!seen.TryGetValue(cell, out List<Vector3> list))
					continue;
				foreach (Vector3 q in list)
					best = Math.Min(best, (q - p).LengthSquared());
			}
			return (float)Math.Sqrt(best);
		}

		/// <summary>Directions over half a ball around Z, down to 15 degrees over its rim.</summary>
		static Vector3[] Spread()
		{
			var looks = new List<Vector3> { Vector3.UnitZ };
			for (int ring = 1; ring <= 3; ring++)
			{
				double down = ring * 25 * Math.PI / 180;
				for (int i = 0; i < 6; i++)
				{
					double around = (i + (ring * 0.5)) * Math.PI / 3;
					looks.Add(new Vector3(Math.Sin(down) * Math.Cos(around), Math.Sin(down) * Math.Sin(around), Math.Cos(down)));
				}
			}
			return looks.ToArray();
		}

		/// <summary>How far (m) a line goes along one axis until it leaves the cell it starts in; at is in cells.</summary>
		static float ToSide(float at, float way)
		{
			if (way == 0)
				return float.MaxValue;
			float into = at - (float)Math.Floor(at);
			return (way > 0 ? 1 - into : into) * Cell / Math.Abs(way);
		}

		bool IsSeen(Vector3 p, Vector3 normal)
		{
			if (normal.LengthSquared() < 1e-20f)
				return true;
			normal.Normalize();
			Vector3 side = Vector3.Normalize(Vector3.Cross(normal, Math.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
			Vector3 up = Vector3.Cross(side, normal);
			p -= normal * Below;
			int free = 0;
			foreach (Vector3 look in Looks)
			{
				if (!IsStopped(p, (side * look.X) + (up * look.Y) + (normal * look.Z)) && ++free > Slits)
					return true;
			}
			return false;
		}

		bool IsStopped(Vector3 from, Vector3 way)
		{
			// every cell the line goes through, in turn: a face met near a cell's corner may lie in that cell only
			Vector3 p = (from - m_low) / Cell;
			Vector3I cell = Vector3I.Floor(p);
			float nextX = ToSide(p.X, way.X), nextY = ToSide(p.Y, way.Y), nextZ = ToSide(p.Z, way.Z);
			while (true)
			{
				if (cell.X >= 0 && cell.Y >= 0 && cell.Z >= 0 && cell.X < m_wide && cell.Y < m_high && cell.Z < m_deep)
				{
					int c = (((cell.Y * m_deep) + cell.Z) * m_wide) + cell.X;
					for (int i = m_first[c]; i < m_first[c + 1]; i++)
					{
						if (Meets(from, way, 3 * m_faces[i]))
							return true;
					}
				}
				float next = Math.Min(nextX, Math.Min(nextY, nextZ));
				if (next > Far)
					return false;
				if (next == nextX)
				{
					cell.X += Math.Sign(way.X);
					nextX += Cell / Math.Abs(way.X);
				}
				else if (next == nextY)
				{
					cell.Y += Math.Sign(way.Y);
					nextY += Cell / Math.Abs(way.Y);
				}
				else
				{
					cell.Z += Math.Sign(way.Z);
					nextZ += Cell / Math.Abs(way.Z);
				}
			}
		}

		/// <summary>Whether a face lies across a line, by the signs of the three volumes its sides span with the line.</summary>
		bool Meets(Vector3 from, Vector3 way, int face)
		{
			Vector3 a = m_corners[face] - from, b = m_corners[face + 1] - from, c = m_corners[face + 2] - from;
			float u = Vector3.Dot(way, Vector3.Cross(c, b)), v = Vector3.Dot(way, Vector3.Cross(a, c)), w = Vector3.Dot(way, Vector3.Cross(b, a));
			if ((u < 0 || v < 0 || w < 0) && (u > 0 || v > 0 || w > 0))
				return false;
			float sum = u + v + w;
			if (sum == 0)
				return false;
			float t = Vector3.Dot(way, (a * u) + (b * v) + (c * w)) / sum;
			return t >= 0 && t <= Far;
		}

		void Fill(Action<int, int> put)
		{
			for (int f = 0; f < m_corners.Length / 3; f++)
			{
				Vector3 a = m_corners[3 * f], b = m_corners[(3 * f) + 1], c = m_corners[(3 * f) + 2];
				Vector3I low = Vector3I.Floor((Vector3.Min(a, Vector3.Min(b, c)) - m_low) / Cell);
				Vector3I high = Vector3I.Floor((Vector3.Max(a, Vector3.Max(b, c)) - m_low) / Cell);
				for (int y = low.Y; y <= high.Y; y++)
				{
					for (int z = low.Z; z <= high.Z; z++)
					{
						for (int x = low.X; x <= high.X; x++)
							put((((y * m_deep) + z) * m_wide) + x, f);
					}
				}
			}
		}
	}
}

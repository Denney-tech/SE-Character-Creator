using System;
using System.Collections.Generic;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// The chest as cloth lies over it. Cloth doesn't follow the hollows between and under the breasts: it spans from one to the other
	/// and falls from there. Both the skin and that surface are kept as distances from an upright axis through the trunk, by height
	/// and angle (0 to the front), so a piece moves out by the difference and keeps its own distance to what it lies on.
	/// </summary>
	sealed class Drape
	{
		const int Angles = 90;                  // bins over 2 * Widest
		const float Widest = 1.95f;             // radians to either side
		const float FadeFrom = 1.4f;            // from here to Widest the skin's own shape comes back
		const float RowHeight = 0.004f;
		const float Above = 0.13f;              // m over the fullest height: as far as cloth spans in full ...
		const float AboveFade = 0.05f;          // ... and over what height that ends
		const float Below = 0.30f;
		const float BelowFade = 0.05f;
		const float Across = 0.92f;             // of the hollow between the breasts, what cloth spans: it gives in a little
		const float Slope = 1.1f;               // how fast cloth comes in under the fullest point, per m down
		const float LooseSlope = 0.35f;         // the same for what hangs loose
		const float Room = 0.004f;              // m between the surface and cloth that the hollows held
		const float Slack = 0.003f;             // m: cloth further off than it was made, by more than this, comes in by Drawn of the rest: a big chest pushes it too far out
		const float Drawn = 0.8f;
		const float Fitted = 0.006f;            // m from the chest: a fitted piece comes in to this
		const float Pouch = 0.3f;               // m: a sheet up to this size, as a pouch, keeps its own shape
		const float Most = 0.025f;              // m: as deep as one sheet stays under another
		const float SideTo = 1.35f;             // radians: cloth is spread out in full in front, not under the arms
		const float SideFade = 0.35f;
		const float Spread = 0.005f;             // m: cloth moved out by this much is spread out again in full
		const int Passes = 12;
		const int Rounds = 6;
		const int RimWidth = 3;                 // points from an edge: a trim there keeps its width

		readonly float m_axis;                  // the axis' z; its x is 0
		readonly float m_low;                   // the lowest row's height
		readonly float m_full;                  // the fullest height
		readonly int m_rows;
		readonly float[] m_skin;
		readonly float[] m_loose;
		readonly float[] m_tight;

		Drape(float axis, float low, float full, float[] skin)
		{
			m_axis = axis;
			m_low = low;
			m_full = full;
			m_rows = skin.Length / Angles;
			m_skin = skin;
			float[] span = Span(skin);
			bool[] all = Array.ConvertAll(skin, r => true);
			m_loose = Fall(span, LooseSlope, span, all);
			m_tight = Fall(span, Slope, span, all);
		}

		/// <summary>The chest of a trunk (faces, without the arms), whose fullest height is between low and high; null when there is none.</summary>
		public static Drape Over(IList<int> trunk, Vector3[] at, float low, float high)
		{
			float front = float.MaxValue, back = float.MinValue, full = 0;
			foreach (int i in trunk)
			{
				Vector3 p = at[i];
				if (p.Y < low || p.Y > high)
					continue;
				if (p.Z < front)
				{
					front = p.Z;
					full = p.Y;
				}
				back = Math.Max(back, p.Z);
			}
			if (front > back)
				return null;
			float axis = (front * 0.35f) + (back * 0.65f);
			low = full - Below - BelowFade;
			int rows = (int)((Below + BelowFade + Above + AboveFade) / RowHeight) + 1;
			float[] skin = Outline(trunk, at, 0, axis, low, rows);
			return Fill(skin) ? new Drape(axis, low, full, skin) : null;
		}

		/// <summary>The faces' sides (both points in one number), each with how many faces share it.</summary>
		public static Dictionary<long, int> Sides(List<int> faces)
		{
			var sides = new Dictionary<long, int>();
			for (int i = 0; i < faces.Count; i++)
			{
				int a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
				long side = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
				sides.TryGetValue(side, out int n);
				sides[side] = n + 1;
			}
			return sides;
		}

		/// <summary>The points at an edge, or fewer than width points from one.</summary>
		public static HashSet<int> Rim(List<int> faces, int width)
		{
			var rim = new HashSet<int>();
			foreach (KeyValuePair<long, int> s in Sides(faces))
			{
				if (s.Value == 1)
				{
					rim.Add((int)(s.Key >> 32));
					rim.Add((int)s.Key);
				}
			}
			for (int ring = 1; ring < width; ring++)
			{
				var more = new HashSet<int>();
				for (int i = 0; i < faces.Count; i += 3)
				{
					if (rim.Contains(faces[i]) || rim.Contains(faces[i + 1]) || rim.Contains(faces[i + 2]))
						more.UnionWith(new[] { faces[i], faces[i + 1], faces[i + 2] });
				}
				rim.UnionWith(more);
			}
			return rim;
		}

		/// <summary>
		/// Lays cloth over this chest: its points are those from first on in at, its sheets (innermost first) are faces that count from 0. share tells how much of a
		/// point goes with the trunk, not with an arm. What was drawn into a hollow is spread out again over the span.
		/// off is each point's distance to the skin it was made for, deep how far it lies under the piece's outermost layer. fitted: it is drawn in to the chest
		/// and beneath it, however wide it was made.
		/// </summary>
		public void Lay(List<List<int>> sheets, Vector3[] at, int first, Func<int, float> share, Func<int, float> off, Func<int, float> deep, bool loose, bool fitted)
		{
			var faces = new List<int>();
			sheets.ForEach(faces.AddRange);
			var trunk = new List<int>();
			var sheet = new Dictionary<int, int>();
			bool[] thick = sheets.ConvertAll(s => Suit.Size(at, new HashSet<int>(s.ConvertAll(i => first + i))) < Pouch).ToArray();
			for (int i = 0, s = 0, end = 0; i < faces.Count; i += 3)
			{
				for (; i >= end; s++)
					end += sheets[s].Count;
				for (int k = i; k < i + 3; k++)
					sheet[faces[k]] = s - 1;
				if (Math.Min(share(faces[i]), Math.Min(share(faces[i + 1]), share(faces[i + 2]))) > 0.5f)
					trunk.AddRange(new[] { faces[i], faces[i + 1], faces[i + 2] });
			}
			var points = new List<int>(new HashSet<int>(faces));
			foreach (int i in points)
			{
				Vector3 p = at[first + i];
				float r = Radius(p), more = r - At(fitted ? m_tight : m_loose, p.Y, Around(p)) - (fitted ? Math.Min(off(i), Fitted) : off(i) + Slack);
				if (more > 0)
					at[first + i] = To(p, r - (more * (fitted ? 1 : Drawn) * Weight(p) * share(i)));
			}
			float[] outer = Outline(trunk, at, first, m_axis, m_low, m_rows);
			bool[] cloth = Array.ConvertAll(outer, r => r > 0);
			var least = new float[outer.Length];
			for (int i = 0; i < outer.Length; i++)
			{
				least[i] = m_skin[i] + Room;
				outer[i] = Math.Max(outer[i], least[i]);
			}
			float[] map = Fall(Span(outer), loose && !fitted ? LooseSlope : Slope, Span(least), cloth);
			HashSet<int> rim = Rim(faces, RimWidth);

			var under = new Dictionary<int, float>();       // by point: how far it lies under what is outermost there ...
			var part = new Dictionary<int, float>();        // ... how far it goes to its place in the surface ...
			var spread = new Dictionary<int, float>();      // ... and how much it is spread out
			foreach (int i in points)
			{
				Vector3 p = at[first + i];
				float w = Weight(p) * share(i), r = Radius(p);
				if (w <= 0 || r < 1e-3f)
					continue;
				float beneath = Math.Max(0, outer[Cell(p)] - r);
				under[i] = thick[sheet[i]] ? beneath : sheets.Count > 1 ? Math.Max(deep(i), Math.Min(Most, beneath)) : deep(i);
				float by = At(map, p.Y, Around(p)) - under[i] - r;
				bool free = !rim.Contains(i);
				if (by <= (free ? -Slack : 0))
					continue;
				part.Add(i, w);
				spread.Add(i, thick[sheet[i]] ? 0 : w * 0.5f * (free ? Fade(SideTo - (float)Math.Abs(Around(p)), SideFade) : Fade(by, Spread)));
				at[first + i] = To(p, r + (w * by));
			}
			Dictionary<int, HashSet<int>> beside = Beside(faces, part);
			for (int pass = 0; pass < Passes; pass++)
			{
				var next = new List<KeyValuePair<int, Vector3>>(beside.Count);
				foreach (KeyValuePair<int, HashSet<int>> b in beside)
				{
					Vector3 mean = Vector3.Zero;
					foreach (int o in b.Value)
						mean += at[first + o];
					Vector3 p = at[first + b.Key];
					float w = part[b.Key];
					p += ((mean / b.Value.Count) - p) * spread[b.Key];
					float r = Radius(p);
					next.Add(new KeyValuePair<int, Vector3>(b.Key, To(p, MathHelper.Lerp(r, At(map, p.Y, Around(p)) - under[b.Key], w))));
				}
				foreach (KeyValuePair<int, Vector3> n in next)
					at[first + n.Key] = n.Value;
			}
		}

		/// <summary>What each of these points is joined to; one at an edge only to its neighbours there, so an edge keeps its line.</summary>
		static Dictionary<int, HashSet<int>> Beside(List<int> faces, Dictionary<int, float> own)
		{
			Dictionary<long, int> sides = Sides(faces);
			var edge = new HashSet<int>();
			foreach (KeyValuePair<long, int> s in sides)
			{
				if (s.Value == 1)
				{
					edge.Add((int)(s.Key >> 32));
					edge.Add((int)s.Key);
				}
			}
			var beside = new Dictionary<int, HashSet<int>>();
			foreach (KeyValuePair<long, int> s in sides)
			{
				Join((int)(s.Key >> 32), (int)s.Key, s.Value == 1);
				Join((int)s.Key, (int)(s.Key >> 32), s.Value == 1);
			}
			return beside;

			void Join(int a, int b, bool open)
			{
				if (!own.ContainsKey(a) || (edge.Contains(a) && !open))
					return;
				if (!beside.TryGetValue(a, out HashSet<int> to))
					beside.Add(a, to = new HashSet<int>());
				to.Add(b);
			}
		}

		/// <summary>How far out these faces reach, by height and angle; 0 where there are none.</summary>
		static float[] Outline(IList<int> faces, Vector3[] at, int first, float axis, float low, int rows)
		{
			var map = new float[rows * Angles];
			for (int i = 0; i + 2 < faces.Count; i += 3)
			{
				Vector3 a = at[first + faces[i]], b = at[first + faces[i + 1]], c = at[first + faces[i + 2]];
				if (Math.Max(a.Y, Math.Max(b.Y, c.Y)) < low || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > low + (rows * RowHeight))
					continue;
				int n = 1 + (int)(Math.Sqrt(Math.Max((b - a).LengthSquared(), Math.Max((c - a).LengthSquared(), (c - b).LengthSquared()))) / (RowHeight * 0.7f));
				for (int u = 0; u <= n; u++)
				{
					for (int v = 0; v <= n - u; v++)
					{
						Vector3 p = a + ((b - a) * ((float)u / n)) + ((c - a) * ((float)v / n));
						int row = (int)Math.Round((p.Y - low) / RowHeight);
						int bin = (int)Math.Round(Bin(Math.Atan2(p.X, axis - p.Z)));
						if (row < 0 || row >= rows || bin < 0 || bin >= Angles)
							continue;
						float r = (float)Math.Sqrt((p.X * p.X) + ((axis - p.Z) * (axis - p.Z)));
						map[(row * Angles) + bin] = Math.Max(map[(row * Angles) + bin], r);
					}
				}
			}
			return map;
		}

		static float Fade(float past, float over) => MathHelper.Clamp(past / over, 0, 1);

		static double Bin(double angle) => (angle + Widest) / (2 * Widest) * (Angles - 1);

		static double Angle(int bin) => ((double)bin / (Angles - 1) * 2 * Widest) - Widest;

		/// <summary>Gives the bins no skin fell into their neighbours' distance; false when a whole row has none.</summary>
		static bool Fill(float[] map)
		{
			for (int row = 0; row < map.Length; row += Angles)
			{
				int last = -1;
				for (int i = 0; i < Angles; i++)
				{
					if (map[row + i] <= 0)
						continue;
					for (int j = last + 1; j < i; j++)
						map[row + j] = last < 0 ? map[row + i] : MathHelper.Lerp(map[row + last], map[row + i], (float)(j - last) / (i - last));
					last = i;
				}
				if (last < 0)
					return false;
				for (int j = last + 1; j < Angles; j++)
					map[row + j] = map[row + last];
			}
			return true;
		}

		/// <summary>Each row as a band round it would lie: straight over every hollow.</summary>
		static float[] Span(float[] skin)
		{
			var span = new float[skin.Length];
			var x = new double[Angles];
			var z = new double[Angles];
			var hull = new List<int>();
			for (int row = 0; row < skin.Length; row += Angles)
			{
				hull.Clear();
				for (int i = 0; i < Angles; i++)
				{
					x[i] = Math.Sin(Angle(i)) * skin[row + i];
					z[i] = Math.Cos(Angle(i)) * skin[row + i];
					while (hull.Count > 1 && Inside(hull[hull.Count - 2], hull[hull.Count - 1], i))
						hull.RemoveAt(hull.Count - 1);
					hull.Add(i);
				}
				for (int h = 1; h < hull.Count; h++)
				{
					int a = hull[h - 1], b = hull[h];
					double nx = z[b] - z[a], nz = x[a] - x[b];
					double far = (nx * x[a]) + (nz * z[a]);
					for (int i = a; i <= b; i++)
					{
						double along = (nx * Math.Sin(Angle(i))) + (nz * Math.Cos(Angle(i)));
						float r = Math.Abs(along) < 1e-9 ? skin[row + i] : (float)(far / along);
						span[row + i] = skin[row + i] + (Across * Math.Max(0, r - skin[row + i]));
					}
				}
			}
			return span;

			// whether b lies on the axis' side of the line from a to c
			bool Inside(int a, int b, int c) => ((x[c] - x[a]) * (z[b] - z[a])) - ((z[c] - z[a]) * (x[b] - x[a])) <= 0;
		}

		/// <summary>Lets cloth come in no faster than slope on its way down, and rounds the surface where there is any; it never goes under least.</summary>
		static float[] Fall(float[] span, float slope, float[] least, bool[] cloth)
		{
			var map = (float[])span.Clone();
			for (int i = map.Length - Angles - 1; i >= 0; i--)
				map[i] = Math.Max(map[i], map[i + Angles] - (slope * RowHeight));
			for (int pass = 0; pass < Rounds; pass++)
			{
				var old = (float[])map.Clone();
				for (int i = 0; i < map.Length; i++)
				{
					int bin = i % Angles;
					if (cloth[i])
						map[i] = Math.Max(least[i], ((2 * old[i]) + Of(bin > 0, i - 1) + Of(bin < Angles - 1, i + 1) + Of(i >= Angles, i - Angles) + Of(i + Angles < old.Length, i + Angles)) / 6);

					float Of(bool inside, int o) => inside && cloth[o] ? old[o] : old[i];
				}
			}
			return map;
		}

		/// <summary>How much of the chest is at p: it ends softly above, below and towards the back.</summary>
		float Weight(Vector3 p) => Fade(m_full + Above + AboveFade - p.Y, AboveFade) * Fade(p.Y - (m_full - Below - BelowFade), BelowFade) * Fade(Widest - (float)Math.Abs(Around(p)), Widest - FadeFrom);

		double Around(Vector3 p) => Math.Atan2(p.X, m_axis - p.Z);

		float Radius(Vector3 p) => (float)Math.Sqrt((p.X * p.X) + ((m_axis - p.Z) * (m_axis - p.Z)));

		Vector3 To(Vector3 p, float r)
		{
			float k = r / Math.Max(1e-4f, Radius(p));
			return new Vector3(p.X * k, p.Y, m_axis - ((m_axis - p.Z) * k));
		}

		int Cell(Vector3 p) => ((int)MathHelper.Clamp(((p.Y - m_low) / RowHeight) + 0.5f, 0, m_rows - 1) * Angles) + (int)Math.Max(0, Math.Min(Angles - 1, Bin(Around(p)) + 0.5));

		float At(float[] map, float y, double angle)
		{
			float row = MathHelper.Clamp((y - m_low) / RowHeight, 0, m_rows - 1.001f);
			var bin = (float)Math.Max(0, Math.Min(Angles - 1.001, Bin(angle)));
			int i = ((int)row * Angles) + (int)bin;
			float a = MathHelper.Lerp(map[i], map[i + 1], bin % 1), b = MathHelper.Lerp(map[i + Angles], map[i + Angles + 1], bin % 1);
			return MathHelper.Lerp(a, b, row % 1);
		}
	}
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Keeps a body's garments on the outside of its skin. The mixed shapes only add up near the values they were
	/// sampled at, so at the far ends of several controls a garment can sink into the skin. Every garment vertex is
	/// moved out to the gap it had on the template (at most Gap), and faces are lifted off skin vertices that come
	/// through them. The neighbours share each push, so no spikes appear.
	/// </summary>
	public static class Garments
	{
		const float Gap = 0.002f;           // m: the gap a pushed vertex gets, or its own on the template if smaller
		const float Reach = 0.04f;          // m: skin further away than this has nothing to do with a garment vertex
		const float FaceReach = 0.015f;     // m: the same for a skin vertex and a garment face
		const float FaceGap = 0.0005f;      // m: how far a face is lifted off a skin vertex
		const float Least = 1e-5f;          // m: smaller pushes don't count
		const int Rounds = 4;
		const int Spread = 6;

		/// <summary>Moves the garments' vertices in pos (per source vertex); basePos holds the template's.</summary>
		public static void PushOut(Shapes.Garment[] garments, List<int> indices, int[] source, Vector3[] basePos, Vector3[] pos)
		{
			// Each garment writes only its own vertices and reads only those and the skin's.
			Parallel.ForEach(garments, g => new Fitting(g, indices, source).Run(basePos, pos));
		}

		/// <summary>
		/// Moves the points of cloth (faces, in the numbers of pos) out until each has its room to the skin; skin further away than reach
		/// doesn't count. The neighbours share each push, so no spikes appear.
		/// </summary>
		public static void KeepOff(List<int> cloth, IList<int> skin, Vector3[] pos, Func<int, float> room, float reach)
		{
			new Fitting(cloth, skin).Push(pos, room, reach);
		}

		/// <summary>Tells how far outside the skin each point of cloth lies, where the skin is within reach.</summary>
		public static void Heights(List<int> cloth, IList<int> skin, Vector3[] pos, float reach, Action<int, float> tell)
		{
			new Fitting(cloth, skin).Heights(pos, reach, tell);
		}

		/// <summary>The nearest point of a surface: its face, weights of the face's corners, outward normal, and how far
		/// outside the surface the asked point lies (negative: inside).</summary>
		struct Hit
		{
			public int Face;
			public Vector3 Weights;
			public Vector3 Normal;
			public float Height;
		}

		sealed class Fitting
		{
			readonly Surface m_cloth;
			readonly Surface m_skin;
			readonly List<int>[] m_near;

			public Fitting(Shapes.Garment garment, List<int> indices, int[] source)
			{
				var own = new HashSet<int>(garment.Vertices);
				var faces = new List<int>();
				for (int i = 0; i + 2 < indices.Count; i += 3)
				{
					int a = source[indices[i]];
					int b = source[indices[i + 1]];
					int c = source[indices[i + 2]];
					if (own.Contains(a) && own.Contains(b) && own.Contains(c))
					{
						faces.Add(a);
						faces.Add(b);
						faces.Add(c);
					}
				}
				m_cloth = new Surface(faces);
				m_skin = new Surface(garment.Skin);
				m_near = Neighbours();
			}

			public Fitting(List<int> cloth, IList<int> skin)
			{
				m_cloth = new Surface(cloth);
				m_skin = new Surface(skin);
				m_near = Neighbours();
			}

			public void Heights(Vector3[] pos, float reach, Action<int, float> tell)
			{
				m_cloth.Take(pos);
				m_skin.Take(pos);
				for (int i = 0; i < m_cloth.Points.Length; i++)
				{
					if (m_skin.Nearest(m_cloth.Points[i], reach, out Hit hit))
						tell(m_cloth.From(i), hit.Height);
				}
			}

			public void Push(Vector3[] pos, Func<int, float> room, float reach)
			{
				int count = m_cloth.Points.Length;
				m_cloth.Take(pos);
				m_skin.Take(pos);
				var gap = new float[count];
				for (int i = 0; i < count; i++)
					gap[i] = room(m_cloth.From(i));
				Push(gap, reach);
				m_cloth.Give(pos);
			}

			public void Run(Vector3[] basePos, Vector3[] pos)
			{
				int count = m_cloth.Points.Length;
				var gap = new float[count];
				m_cloth.Take(basePos);
				m_skin.Take(basePos);
				for (int i = 0; i < count; i++)
					gap[i] = m_skin.Nearest(m_cloth.Points[i], Reach, out Hit hit) ? Math.Min(hit.Height, Gap) : float.MinValue;

				m_cloth.Take(pos);
				m_skin.Take(pos);
				Push(gap, Reach);
				m_cloth.Give(pos);
			}

			static void Raise(Vector3[] push, int i, Vector3 by)
			{
				if (by.LengthSquared() > push[i].LengthSquared())
					push[i] = by;
			}

			void Push(float[] gap, float reach)
			{
				int count = gap.Length;
				var push = new Vector3[count];
				for (int round = 0; round < Rounds; round++)
				{
					int pushed = 0;
					Array.Clear(push, 0, count);
					Parallel.For(0, count, i =>
					{
						if (m_skin.Nearest(m_cloth.Points[i], reach, out Hit hit) && gap[i] - hit.Height > Least)
						{
							push[i] = (gap[i] - hit.Height) * hit.Normal;
							Interlocked.Exchange(ref pushed, 1);
						}
					});
					bool any = LiftFaces(push) || pushed != 0;
					if (!any)
						break;
					Share(push);
					for (int i = 0; i < count; i++)
						m_cloth.Points[i] += push[i];
					m_cloth.Update();
				}
			}

			List<int>[] Neighbours()
			{
				var near = new List<int>[m_cloth.Points.Length];
				for (int i = 0; i < near.Length; i++)
					near[i] = new List<int>();
				int[] t = m_cloth.Faces;
				for (int i = 0; i < t.Length; i++)
				{
					int next = i % 3 == 2 ? t[i - 2] : t[i + 1];
					if (!near[t[i]].Contains(next))
						near[t[i]].Add(next);
					if (!near[next].Contains(t[i]))
						near[next].Add(t[i]);
				}
				return near;
			}

			/// <summary>Pushes for the corners of every face a skin vertex comes through.</summary>
			bool LiftFaces(Vector3[] push)
			{
				bool any = false;
				for (int s = 0; s < m_skin.Points.Length; s++)
				{
					if (!m_cloth.Nearest(m_skin.Points[s], FaceReach, out Hit hit))
						continue;
					Vector3 w = hit.Weights;
					float amount = hit.Height + FaceGap;
					Vector3 up = m_skin.Normals[s];
					if (amount <= Least || Math.Min(w.X, Math.Min(w.Y, w.Z)) <= 1e-3f || Vector3.Dot(hit.Normal, up) <= 0.5f)
						continue; // under the face, beside it, or skin that faces another way
					float scale = amount / w.LengthSquared();
					Raise(push, m_cloth.Faces[hit.Face], Math.Min(w.X * scale, amount) * up);
					Raise(push, m_cloth.Faces[hit.Face + 1], Math.Min(w.Y * scale, amount) * up);
					Raise(push, m_cloth.Faces[hit.Face + 2], Math.Min(w.Z * scale, amount) * up);
					any = true;
				}
				return any;
			}

			/// <summary>Spreads the pushes over the neighbours; no vertex gets less than it needs.</summary>
			void Share(Vector3[] push)
			{
				var needed = (Vector3[])push.Clone();
				var next = new Vector3[push.Length];
				for (int pass = 0; pass < Spread; pass++)
				{
					for (int i = 0; i < push.Length; i++)
					{
						Vector3 sum = Vector3.Zero;
						foreach (int k in m_near[i])
							sum += push[k];
						next[i] = (0.5f * push[i]) + (0.5f / Math.Max(1, m_near[i].Count) * sum);
						if (next[i].LengthSquared() < needed[i].LengthSquared())
							next[i] = needed[i];
					}
					Array.Copy(next, push, push.Length);
				}
			}
		}

		/// <summary>Some of the model's triangles, on their own vertex numbers, sorted by height for the search.</summary>
		sealed class Surface
		{
			public readonly int[] Faces;
			public readonly Vector3[] Points;
			public readonly Vector3[] Normals;
			readonly int[] m_from;              // each point's source vertex
			readonly int[] m_order;             // first corner of each face, by centre height
			readonly float[] m_height;
			readonly Vector3[] m_centre;        // in m_order's order, as is m_radius
			readonly float[] m_radius;
			float m_widest;

			public Surface(IList<int> faces)
			{
				var local = new Dictionary<int, int>();
				var from = new List<int>();
				Faces = new int[faces.Count];
				for (int i = 0; i < Faces.Length; i++)
				{
					if (!local.TryGetValue(faces[i], out int k))
					{
						k = from.Count;
						local.Add(faces[i], k);
						from.Add(faces[i]);
					}
					Faces[i] = k;
				}
				m_from = from.ToArray();
				Points = new Vector3[m_from.Length];
				Normals = new Vector3[m_from.Length];
				m_order = new int[Faces.Length / 3];
				m_height = new float[m_order.Length];
				m_centre = new Vector3[m_order.Length];
				m_radius = new float[m_order.Length];
			}

			/// <summary>A point's number in the array it was taken from.</summary>
			public int From(int point) => m_from[point];

			public void Take(Vector3[] pos)
			{
				for (int i = 0; i < Points.Length; i++)
					Points[i] = pos[m_from[i]];
				Update();
			}

			public void Give(Vector3[] pos)
			{
				for (int i = 0; i < Points.Length; i++)
					pos[m_from[i]] = Points[i];
			}

			/// <summary>Works out the normals and the search order after the points moved.</summary>
			public void Update()
			{
				Array.Clear(Normals, 0, Normals.Length);
				for (int f = 0; f < m_order.Length; f++)
				{
					Vector3 a = Points[Faces[3 * f]];
					Vector3 b = Points[Faces[(3 * f) + 1]];
					Vector3 c = Points[Faces[(3 * f) + 2]];
					Vector3 face = Vector3.Cross(c - a, b - a); // outward: the game's faces run clockwise
					Normals[Faces[3 * f]] += face;
					Normals[Faces[(3 * f) + 1]] += face;
					Normals[Faces[(3 * f) + 2]] += face;
					m_order[f] = 3 * f;
					m_height[f] = (a.Y + b.Y + c.Y) / 3;
				}
				for (int i = 0; i < Normals.Length; i++)
					Normals[i] = Unit(Normals[i]);
				Array.Sort(m_height, m_order);
				m_widest = 0;
				for (int k = 0; k < m_order.Length; k++)
				{
					Vector3 a = Points[Faces[m_order[k]]];
					Vector3 b = Points[Faces[m_order[k] + 1]];
					Vector3 c = Points[Faces[m_order[k] + 2]];
					Vector3 m = (a + b + c) / 3;
					m_centre[k] = m;
					m_radius[k] = (float)Math.Sqrt(Math.Max((a - m).LengthSquared(), Math.Max((b - m).LengthSquared(), (c - m).LengthSquared())));
					m_widest = Math.Max(m_widest, m_radius[k]);
				}
			}

			/// <summary>The surface's nearest point to p, if it lies within reach.</summary>
			public bool Nearest(Vector3 p, float reach, out Hit hit)
			{
				hit = default(Hit);
				float best = reach;
				Vector3 at = Vector3.Zero;
				bool found = false;
				int k = Array.BinarySearch(m_height, p.Y - reach - m_widest);
				if (k < 0)
					k = ~k;
				while (k > 0 && m_height[k - 1] >= p.Y - reach - m_widest)
					k--; // the binary search may land on any of several equal heights
				for (; k < m_order.Length && m_height[k] <= p.Y + best + m_widest; k++)
				{
					float far = best + m_radius[k];
					if ((m_centre[k] - p).LengthSquared() > far * far)
						continue;
					int f = m_order[k];
					Vector3 a = Points[Faces[f]];
					Vector3 b = Points[Faces[f + 1]];
					Vector3 c = Points[Faces[f + 2]];
					Vector3 w = Closest(p, a, b, c);
					Vector3 q = (w.X * a) + (w.Y * b) + (w.Z * c);
					float d = (p - q).Length();
					if (d >= best)
						continue;
					best = d;
					at = q;
					hit.Face = f;
					hit.Weights = w;
					found = true;
				}
				if (!found)
					return false;
				hit.Normal = Unit((hit.Weights.X * Normals[Faces[hit.Face]]) + (hit.Weights.Y * Normals[Faces[hit.Face + 1]])
					+ (hit.Weights.Z * Normals[Faces[hit.Face + 2]]));
				hit.Height = Vector3.Dot(p - at, hit.Normal);
				return true;
			}

			static Vector3 Unit(Vector3 v)
			{
				float l = v.Length();
				return l > 1e-12f ? v / l : Vector3.Zero;
			}

			/// <summary>
			/// The weights of a, b and c at the triangle's nearest point to p: the usual test of the triangle's corner,
			/// edge and face regions (Christer Ericson, Real-Time Collision Detection, 2005, section 5.1.5).
			/// </summary>
			static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
			{
				Vector3 ab = b - a;
				Vector3 ac = c - a;
				float d1 = Vector3.Dot(ab, p - a);
				float d2 = Vector3.Dot(ac, p - a);
				if (d1 <= 0 && d2 <= 0)
					return new Vector3(1, 0, 0);
				float d3 = Vector3.Dot(ab, p - b);
				float d4 = Vector3.Dot(ac, p - b);
				if (d3 >= 0 && d4 <= d3)
					return new Vector3(0, 1, 0);
				float d5 = Vector3.Dot(ab, p - c);
				float d6 = Vector3.Dot(ac, p - c);
				if (d6 >= 0 && d5 <= d6)
					return new Vector3(0, 0, 1);
				float vc = (d1 * d4) - (d3 * d2);
				if (vc <= 0 && d1 >= 0 && d3 <= 0)
				{
					float t = d1 / (d1 - d3);
					return new Vector3(1 - t, t, 0);
				}
				float vb = (d5 * d2) - (d1 * d6);
				if (vb <= 0 && d2 >= 0 && d6 <= 0)
				{
					float t = d2 / (d2 - d6);
					return new Vector3(1 - t, 0, t);
				}
				float va = (d3 * d6) - (d5 * d4);
				if (va <= 0 && d4 >= d3 && d5 >= d6)
				{
					float t = (d4 - d3) / ((d4 - d3) + (d5 - d6));
					return new Vector3(0, 1 - t, t);
				}
				float sum = va + vb + vc;
				return new Vector3(va / sum, vb / sum, vc / sum);
			}
		}
	}
}

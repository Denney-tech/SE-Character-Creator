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
		const float Touching = 0.004f;      // m: skin that comes through a piece by no more than this is still beneath it
		const float Least = 1e-5f;          // m: smaller pushes don't count
		const float Slant = 0.7f;           // a hard thing is lifted clear of cloth that faces its way by this much (cosine), about 45 degrees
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
		/// doesn't count. The neighbours share each push, so no spikes appear. ends: the skin is another piece of cloth, and what is
		/// beside its edge, not over it, stays where it is. twins: for each point those of the cloth's other layers there, which are
		/// pushed as far as it is. gives: how much of a push each point takes, 0 for what is stiff.
		/// </summary>
		public static void KeepOff(List<int> cloth, IList<int> skin, Vector3[] pos, Func<int, float> room, float reach, bool ends = false, Func<int, int[]> twins = null, Func<int, float> gives = null)
		{
			new Fitting(cloth, skin) { Ends = ends, Twins = twins, Gives = gives }.Push(pos, room, reach);
		}

		/// <summary>Draws the points of cloth in until each is beneath what goes over it, as trousers are tucked into a boot. The neighbours share each move.</summary>
		public static void Tuck(List<int> cloth, IList<int> over, Vector3[] pos, float room, float reach)
		{
			new Fitting(cloth, over) { Ends = true, Beneath = true }.Push(pos, p => -room, reach);
		}

		/// <summary>Tells how far outside the skin each point of cloth lies, where the skin is within reach.</summary>
		public static void Heights(List<int> cloth, IList<int> skin, Vector3[] pos, float reach, Action<int, float> tell)
		{
			new Fitting(cloth, skin).Heights(pos, reach, (p, height, up) => tell(p, height));
		}

		/// <summary>The same, and which way is out of the skin there.</summary>
		public static void Heights(List<int> cloth, IList<int> skin, Vector3[] pos, float reach, Action<int, float, Vector3> tell)
		{
			new Fitting(cloth, skin).Heights(pos, reach, tell);
		}

		/// <summary>
		/// How far, and which way, each point of hard things must go to be as far out of the cloth under them as it was made: own is
		/// how far off it that was, for the points from first on. What was made to lie in the cloth may,
		/// and none needs more than most.
		/// </summary>
		public static Dictionary<int, Vector3> Lacks(List<int> things, IList<int> cloth, Vector3[] pos, float reach, IDictionary<int, float> own, float most = 0, int first = 0)
		{
			var lack = new Dictionary<int, Vector3>();
			Heights(things, cloth, pos, reach, (p, height, up) =>
			{
				float least = own.TryGetValue(p - first, out float was) ? Math.Min(was, most) : float.MinValue;
				lack[p] = height < least ? (least - height) * up : Vector3.Zero;
			});
			return lack;
		}

		/// <summary>
		/// The one move that lifts a hard thing out of the cloth, most at most. None when it goes round something, and sank in on both sides;
		/// with a little on the other side it isn't lifted clear, as it would sink in deeper there.
		/// </summary>
		public static Vector3 Lift(int[] points, Dictionary<int, Vector3> lack, float most)
		{
			Vector3 way = Vector3.Zero;
			float all = 0;
			foreach (int p in points)
			{
				if (!lack.TryGetValue(p, out Vector3 l))
					continue;
				way += l;
				all += l.Length();
			}
			if (all <= 0 || way.Length() < 0.5f * all)
				return Vector3.Zero;
			way.Normalize();
			float by = 0;       // as far as each lacks the way it goes ...
			float clear = 0;    // ... and as far as it takes to get out of cloth that slants to that way
			bool between = false;
			foreach (int p in points)
			{
				if (!lack.TryGetValue(p, out Vector3 l) || l == Vector3.Zero)
					continue;
				float along = Vector3.Dot(l, way);
				between |= along < 0;
				by = Math.Max(by, along);
				clear = Math.Max(clear, along / Math.Max(along * along / l.LengthSquared(), Slant * Slant));
			}
			return Math.Min(between ? by : clear, most) * way;
		}

		/// <summary>The faces with a corner within reach of a surface.</summary>
		public static List<int> Near(IList<int> faces, IList<int> to, Vector3[] at, float reach)
		{
			var all = new Surface(faces);
			var other = new Surface(to);
			all.Take(at);
			other.Take(at);
			var near = new bool[all.Points.Length];
			Parallel.For(0, near.Length, i => near[i] = other.Nearest(all.Points[i], reach, out _));
			var some = new List<int>();
			for (int i = 0; i + 2 < faces.Count; i += 3)
			{
				if (near[all.Faces[i]] || near[all.Faces[i + 1]] || near[all.Faces[i + 2]])
					some.AddRange(new[] { faces[i], faces[i + 1], faces[i + 2] });
			}
			return some;
		}

		/// <summary>A piece of cloth without the faces of its inner side, which look at the skin.</summary>
		public static List<int> Outside(IList<int> cloth, IList<int> skin, Vector3[] at, float reach)
		{
			var below = new Surface(skin);
			below.Take(at);
			var outside = new List<int>();
			for (int i = 0; i + 2 < cloth.Count; i += 3)
			{
				Vector3 a = at[cloth[i]], b = at[cloth[i + 1]], c = at[cloth[i + 2]];
				if (!below.Nearest((a + b + c) / 3, reach, out Hit hit) || Vector3.Dot(Vector3.Cross(c - a, b - a), hit.Normal) > 0)
					outside.AddRange(new[] { cloth[i], cloth[i + 1], cloth[i + 2] });
			}
			return outside;
		}

		/// <summary>Moves points of a surface inward, each by its own depth. Points in one place stay in one.</summary>
		public static void Sink(IList<int> faces, Dictionary<int, float> depths, Vector3[] at)
		{
			var normals = new Dictionary<Vector3, Vector3>();
			for (int i = 0; i + 2 < faces.Count; i += 3)
			{
				Vector3 a = at[faces[i]];
				Vector3 face = Vector3.Cross(at[faces[i + 2]] - a, at[faces[i + 1]] - a);
				for (int k = i; k < i + 3; k++)
				{
					normals.TryGetValue(at[faces[k]], out Vector3 sum);
					normals[at[faces[k]]] = sum + face;
				}
			}
			foreach (KeyValuePair<int, float> d in depths)
			{
				Vector3 normal = normals[at[d.Key]];
				if (normal.LengthSquared() > 1e-20f)
					at[d.Key] -= Vector3.Normalize(normal) * d.Value;
			}
		}

		/// <summary>The points of thin (underwear) that lie against over, at most reach from it on either side, and further than margin from its edges.</summary>
		public static HashSet<int> Against(IList<int> thin, IList<int> over, Vector3[] at, float reach, float margin) => Under(thin, over, at, reach, margin, (hit, normal) => true);

		/// <summary>
		/// The points of under that over hides: just beneath it, facing the same way, and further than margin from any edge of it, so
		/// nothing shows that can be seen in at a neck, a sleeve or a hem. bothSides: whichever way it faces, as cloth with a lining does. through:
		/// how far it may come out of it and still be hidden, as toes in a stiff shoe may.
		/// </summary>
		public static HashSet<int> Covered(IList<int> under, IList<int> over, Vector3[] at, float reach, float margin, bool bothSides = false, float through = Touching) =>
			Under(under, over, at, reach, margin, (hit, normal) => hit.Height <= through && (bothSides || Vector3.Dot(hit.Normal, normal) >= 0));

		static HashSet<int> Under(IList<int> under, IList<int> over, Vector3[] at, float reach, float margin, Func<Hit, Vector3, bool> hides)
		{
			var below = new Surface(under);
			var above = new Surface(over);
			below.Take(at);
			above.Take(at);
			float[] edge = above.EdgeDistances(margin);
			var hidden = new bool[below.Points.Length];
			Parallel.For(0, hidden.Length, i =>
			{
				if (!above.Nearest(below.Points[i], reach, out Hit hit) || !hides(hit, below.Normals[i]))
					return;
				hidden[i] = edge[above.Faces[hit.Face]] >= margin && edge[above.Faces[hit.Face + 1]] >= margin && edge[above.Faces[hit.Face + 2]] >= margin;
			});
			var points = new HashSet<int>();
			for (int i = 0; i < hidden.Length; i++)
			{
				if (hidden[i])
					points.Add(below.From(i));
			}
			return points;
		}
		/// <summary>The nearest point of a surface: its face, weights of the face's corners, outward normal, and how far
		/// outside the surface the asked point lies (negative: inside).</summary>
		struct Hit
		{
			public int Face;
			public Vector3 Weights;
			public Vector3 Normal;
			public float Height;
			public bool Beside;         // the asked point is not over or under the nearest one, but past the surface's edge
		}

		sealed class Fitting
		{
			public bool Ends;
			public bool Beneath;       // the cloth belongs under the other surface, not over it
			public Func<int, int[]> Twins;
			public Func<int, float> Gives;

			readonly Surface m_cloth;
			readonly Surface m_skin;
			readonly List<int>[] m_near;
			Dictionary<int, int> m_place;       // of each source vertex, for the twins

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

			public void Heights(Vector3[] pos, float reach, Action<int, float, Vector3> tell)
			{
				m_cloth.Take(pos);
				m_skin.Take(pos);
				for (int i = 0; i < m_cloth.Points.Length; i++)
				{
					if (m_skin.Nearest(m_cloth.Points[i], reach, out Hit hit))
						tell(m_cloth.From(i), hit.Height, hit.Normal);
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

			void Hold(Vector3[] push)
			{
				if (Gives == null)
					return;
				for (int i = 0; i < push.Length; i++)
					push[i] *= Gives(m_cloth.From(i));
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
						if (m_skin.Nearest(m_cloth.Points[i], reach, out Hit hit) && (Beneath ? hit.Height - gap[i] : gap[i] - hit.Height) > Least && !(Ends && hit.Beside))
						{
							push[i] = (gap[i] - hit.Height) * hit.Normal;
							Interlocked.Exchange(ref pushed, 1);
						}
					});
					bool any = (!Beneath && LiftFaces(push)) || pushed != 0;
					if (!any)
						break;
					Together(push);
					Hold(push);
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

			void Together(Vector3[] push)
			{
				if (Twins == null)
					return;
				if (m_place == null)
				{
					m_place = new Dictionary<int, int>();
					for (int i = 0; i < push.Length; i++)
						m_place[m_cloth.From(i)] = i;
				}
				var own = (Vector3[])push.Clone();
				for (int i = 0; i < push.Length; i++)
				{
					foreach (int t in Twins(m_cloth.From(i)))
						Raise(push, i, own[m_place[t]]);
				}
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
					Hold(next);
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

			/// <summary>How far each point is from an open edge, along the faces' sides; margin where it is further.</summary>
			public float[] EdgeDistances(float margin)
			{
				var sides = new Dictionary<long, int>();
				long Side(int i)
				{
					int a = Faces[i], b = Faces[i % 3 == 2 ? i - 2 : i + 1];
					return ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
				}
				for (int i = 0; i < Faces.Length; i++)
				{
					sides.TryGetValue(Side(i), out int n);
					sides[Side(i)] = n + 1;
				}
				var far = new float[Points.Length];
				for (int i = 0; i < far.Length; i++)
					far[i] = margin;
				foreach (KeyValuePair<long, int> s in sides)
				{
					if (s.Value == 1)
						far[(int)(s.Key >> 32)] = far[(int)(s.Key & 0xFFFFFFFF)] = 0;
				}
				for (bool nearer = true; nearer;)
				{
					nearer = false;
					foreach (long s in sides.Keys)
					{
						int a = (int)(s >> 32), b = (int)(s & 0xFFFFFFFF);
						float d = (Points[a] - Points[b]).Length();
						if (far[a] + d < far[b])
						{
							far[b] = far[a] + d;
							nearer = true;
						}
						else if (far[b] + d < far[a])
						{
							far[a] = far[b] + d;
							nearer = true;
						}
					}
				}
				return far;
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
				hit.Beside = best > 0.001f && Math.Abs(hit.Height) < 0.7f * best;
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

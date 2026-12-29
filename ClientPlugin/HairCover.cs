using System;
using System.Collections.Generic;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Where a hairstyle lies over the scalp, to tell which of the short hair beneath it (see BeardCards) is wanted: none
	/// where the style lies close, for it would only poke through, and none that stands on bare skin by itself.
	/// </summary>
	public sealed class HairCover
	{
		const float Cell = 0.01f;       // m
		const float Under = 0.0005f;    // m: hair this much under the skin still counts as over it
		const float Close = 0.006f;     // m over the skin; hair farther off leaves room for the short hair
		const float Fringe = 0.008f;    // m: how far before the hair's edge
		const float Step = 0.002f;
		const float Edge = 0.008f;      // m off the skin that the edge may be
		const float Far = 0.05f;
		const float Give = 0.004f;      // m the covered head is drawn in

		readonly List<Vector3> m_corners = new List<Vector3>();
		readonly List<Vector2> m_picture = new List<Vector2>();
		readonly Paint.Picture m_mask;
		readonly Dictionary<Vector3I, List<int>> m_cells = new Dictionary<Vector3I, List<int>>();

		/// <summary>mask tells which pixels of the hairstyle's picture are hair; null: all.</summary>
		public HairCover(Paint.Picture mask)
		{
			m_mask = mask;
		}

		/// <summary>Adds a triangle of the hairstyle: its corners, and where they are in its picture.</summary>
		public void Add(Vector3 a, Vector3 b, Vector3 c, Vector2 pictureA, Vector2 pictureB, Vector2 pictureC)
		{
			int first = m_corners.Count;
			m_corners.Add(a);
			m_corners.Add(b);
			m_corners.Add(c);
			m_picture.Add(pictureA);
			m_picture.Add(pictureB);
			m_picture.Add(pictureC);
			Vector3I low = CellOf(Vector3.Min(a, Vector3.Min(b, c)));
			Vector3I high = CellOf(Vector3.Max(a, Vector3.Max(b, c)));
			for (int x = low.X; x <= high.X; x++)
			{
				for (int y = low.Y; y <= high.Y; y++)
				{
					for (int z = low.Z; z <= high.Z; z++)
					{
						var cell = new Vector3I(x, y, z);
						if (!m_cells.TryGetValue(cell, out List<int> held))
							m_cells.Add(cell, held = new List<int>());
						held.Add(first);
					}
				}
			}
		}

		/// <summary>
		/// Whether a short hair from root to tip, along the skin, has its place under this hairstyle. One of the head's natural
		/// hairline has, unless the style lies close over it or it would grow through the style. One beyond that line has only
		/// right before the style's edge, where it makes a soft fringe.
		/// </summary>
		public bool Leaves(Vector3 root, Vector3 tip, Vector3 outward, bool natural)
		{
			Vector3 deep = outward * Under;
			if (Meets(root - deep, root + (outward * Close)))
				return false;
			if (Meets(root, root + (outward * Far)))
				return natural && !Meets(root, tip) && !Meets(tip - deep, tip);
			if (natural)
				return !Meets(root, tip) && !Meets(tip - deep, tip);
			return Before(tip - root) || Before(Vector3.Backward) || Before(Vector3.Up);

			bool Before(Vector3 way)
			{
				way -= outward * Vector3.Dot(way, outward);
				if (way.Normalize() < 1e-4f)
					return false;
				for (float d = Step; d <= Fringe; d += Step)
				{
					Vector3 p = root + (way * d);
					if (Meets(p - (outward * Edge), p + (outward * Edge)))
						return true;
				}
				return false;
			}
		}

		/// <summary>
		/// Draws the head in a little wherever the hairstyle covers it all round, so no skin shows through where the two are
		/// about as high. at are the source vertices' places, outward their normals, skin the head's triangles,
		/// scalp the vertices this may move.
		/// </summary>
		public void Sink(Vector3[] at, Vector3[] outward, List<int> skin, int[] source, HashSet<int> scalp)
		{
			var open = new HashSet<int>();
			var covered = new Dictionary<int, bool>();
			for (int i = 0; i + 2 < skin.Count; i += 3)
			{
				if (Covered(skin[i]) & Covered(skin[i + 1]) & Covered(skin[i + 2]))
					continue;
				for (int k = i; k < i + 3; k++)
					open.Add(source[skin[k]]);
			}
			foreach (int v in covered.Keys)
			{
				if (scalp.Contains(v) && !open.Contains(v))
					at[v] -= outward[v] * Give;
			}

			bool Covered(int vertex)
			{
				int v = source[vertex];
				if (!covered.TryGetValue(v, out bool known))
					covered.Add(v, known = Meets(at[v] - (outward[v] * Give), at[v] + (outward[v] * Far)));
				return known;
			}
		}

		static Vector3I CellOf(Vector3 p) => new Vector3I((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell), (int)Math.Floor(p.Z / Cell));

		/// <summary>Whether the line from one place along way meets hair on the triangle.</summary>
		bool Crosses(Vector3 from, Vector3 way, int triangle)
		{
			Vector3 a = m_corners[triangle];
			Vector3 b = m_corners[triangle + 1];
			Vector3 c = m_corners[triangle + 2];
			Vector3 normal = Vector3.Cross(b - a, c - a);
			float slope = Vector3.Dot(normal, way);
			if (Math.Abs(slope) < 1e-12f)
				return false;
			float t = Vector3.Dot(normal, a - from) / slope;
			if (t < 0 || t > 1)
				return false;
			Vector3 p = from + (way * t);
			float all = normal.LengthSquared();
			float ofA = Share(b, c);
			float ofB = Share(c, a);
			float ofC = Share(a, b);
			if (ofA < 0 || ofB < 0 || ofC < 0)
				return false;
			if (m_mask == null)
				return true;
			Vector2 q = (m_picture[triangle] * ofA) + (m_picture[triangle + 1] * ofB) + (m_picture[triangle + 2] * ofC);
			int x = Math.Min(m_mask.Width - 1, (int)((q.X - (float)Math.Floor(q.X)) * m_mask.Width));
			int y = Math.Min(m_mask.Height - 1, (int)((q.Y - (float)Math.Floor(q.Y)) * m_mask.Height));
			return (m_mask.Pixels[(y * m_mask.Width) + x] & 255) > 127;

			float Share(Vector3 u, Vector3 v) => Vector3.Dot(Vector3.Cross(v - u, p - u), normal) / all;
		}

		/// <summary>Whether the straight line between two places meets the hairstyle.</summary>
		bool Meets(Vector3 from, Vector3 to)
		{
			Vector3 way = to - from;
			Vector3I start = CellOf(from);
			Vector3I end = CellOf(to);
			Vector3I low = Vector3I.Min(start, end);
			Vector3I high = Vector3I.Max(start, end);
			for (int x = low.X; x <= high.X; x++)
			{
				for (int y = low.Y; y <= high.Y; y++)
				{
					for (int z = low.Z; z <= high.Z; z++)
					{
						if (!m_cells.TryGetValue(new Vector3I(x, y, z), out List<int> held))
							continue;
						foreach (int t in held)
						{
							if (Crosses(from, way, t))
								return true;
						}
					}
				}
			}
			return false;
		}
	}
}

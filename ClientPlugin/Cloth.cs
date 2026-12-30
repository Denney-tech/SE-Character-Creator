using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// A piece of clothing for one kit (a .ccw file, written by tools/clothes.py). Each of its points hangs on points of the body
	/// or of the cage round it (see Cage) and moves as they do, so it needs no shapes of its own and keeps its thickness. It is
	/// then kept off the skin and off what is worn under it. Buttons, buckles and the like keep their shape. Read-only once loaded.
	/// </summary>
	public sealed class Cloth
	{
		public const string MaterialPrefix = "CC_Wear_";

		const int FormatVersion = 1;
		const float Least = 0.002f;         // m: the least room between the skin and any piece
		const float HipRoom = 0.01f;        // m: the room of loose cloth around the hips, where the legs' lifting brings the body nearest to it
		const float HipAbove = 0.1f;        // m from the hips' joint: as far as that goes in full ...
		const float HipBelow = 0.2f;
		const float HipFade = 0.06f;        // m: ... and over what height it ends
		const float Kept = 0.006f;          // m: a piece further off than this may come nearer: its ties alone keep the rest of its thickness
		const float Reach = 0.05f;          // m: skin further away has nothing to do with a piece
		const float Apart = 0.003f;         // m between two pieces worn over each other
		const float UnderReach = 0.025f;    // m: a piece worn beneath, further away than this, is not in the way
		const float Small = 0.05f;          // m: a part of a piece up to this size is hard
		const float LayerWidth = 0.012f;    // m: points of a piece this near, and further apart in height than LayerApart, are in two layers of it
		const float SheetsApart = 0.002f;   // m between two unjoined parts of a piece
		const float LayerApart = 0.0015f;
		const int MostTwins = 8;
		const float MostDepth = 0.01f;
		const int Followed = 6;             // points of the cloth a hard part goes with

		static readonly Dictionary<string, Cloth> s_loaded = new Dictionary<string, Cloth>(StringComparer.OrdinalIgnoreCase);

		readonly Dictionary<string, Laid> m_laid = new Dictionary<string, Laid>();      // by kit

		Vector3[] m_at;             // the points on the base body
		int m_ties;                 // how many points of the body or its cage each hangs on
		ushort[] m_tie;
		float[] m_share;
		string[] m_bones;
		Vector4I[] m_bone;          // by point, into m_bones
		Vector4[] m_weight;
		int[] m_point;              // each corner's point
		Vector3[] m_normal;
		Vector3[] m_tangent;
		Vector3[] m_binormal;
		Vector2[] m_picture;
		int[] m_indices;
		List<int> m_faces;          // in points: what bends ...
		List<List<int>> m_sheets;   // ... the same in parts that aren't joined, as a shirt and the dungarees over it ...
		List<Part> m_hard;          // ... and what doesn't

		public int Points => m_at.Length;

		/// <summary>The piece in a file, read on first use.</summary>
		public static Cloth Load(string path)
		{
			string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
			lock (s_loaded)
			{
				if (!s_loaded.TryGetValue(key, out Cloth c))
					s_loaded.Add(key, c = Read(path));
				return c;
			}
		}

		/// <summary>Drops every loaded piece.</summary>
		public static void Reset()
		{
			lock (s_loaded)
				s_loaded.Clear();
		}

		/// <summary>Adds the piece to the model in tags; its points become source vertices from first on.</summary>
		public void Join(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, MyMaterialDescriptor look, int first, ref int[] source, ref HalfVector4[] vertices)
		{
			var bones = (MyModelBone[])tags["Bones"];
			List<int> skeleton = tags.TryGetValue("Animations", out object a) && a is ModelAnimations m && m.Skeleton.Count > 0 ? m.Skeleton : null;
			int[] to = Array.ConvertAll(m_bones, name =>
			{
				int b = Array.FindIndex(bones, x => x.Name == name);
				int i = skeleton == null || b < 0 ? b : skeleton.IndexOf(b);
				return i >= 0 ? i : throw new InvalidDataException("the body lacks the bone " + name);
			});
			int n = m_point.Length;
			var at = new List<HalfVector4>(n);
			var normals = new List<Byte4>(n);
			var tangents = new List<Byte4>(n);
			var binormals = new List<Byte4>(n);
			var uvs = new List<HalfVector2>(n);
			var bone = new List<Vector4I>(n);
			var weights = new List<Vector4>(n);
			int start = vertices.Length;
			Array.Resize(ref source, start + n);
			for (int i = 0; i < n; i++)
			{
				int p = m_point[i];
				at.Add(PositionPacker.PackPosition(ref m_at[p]));
				normals.Add(VF_Packer.PackNormalB4(ref m_normal[i]));
				tangents.Add(VF_Packer.PackNormalB4(ref m_tangent[i]));
				binormals.Add(VF_Packer.PackNormalB4(ref m_binormal[i]));
				uvs.Add(new HalfVector2(m_picture[i].X, m_picture[i].Y));
				Vector4I b = m_bone[p];
				bone.Add(new Vector4I(to[b.X], to[b.Y], to[b.Z], to[b.W]));
				weights.Add(m_weight[p]);
				source[start + i] = first + p;
			}
			BeardCards.Append(tags, "Vertices", at);
			BeardCards.Append(tags, "Normals", normals);
			BeardCards.Append(tags, "Tangents", tangents);
			BeardCards.Append(tags, "Binormals", binormals);
			BeardCards.Append(tags, "TexCoords0", uvs);
			BeardCards.Append(tags, "BlendIndices", bone);
			BeardCards.Append(tags, "BlendWeights", weights);
			vertices = (HalfVector4[])tags["Vertices"];
			var faces = new List<int>(Array.ConvertAll(m_indices, i => start + i));
			parts.Add(new MyMeshPartInfo { m_MaterialDesc = look, m_MaterialHash = look.MaterialName.GetHashCode(), Technique = look.TechniqueEnum, m_indices = faces });
		}

		/// <summary>The faces, in source vertices, when the piece's points start at first.</summary>
		public List<int> Faces(int first) => new List<int>(Array.ConvertAll(m_indices, i => first + m_point[i]));

		/// <summary>
		/// Puts the points (from first on in at) on a body: moves are those of MakeHuman's points (see Cage), bare and at the
		/// source vertices' places on the kit's base body and on this one, skin and under faces in source vertices, under those of
		/// what is worn beneath. kit names the base body. hips: the height of the hips' joint, for a loose piece.
		/// </summary>
		public void Fit(string kit, Vector3[] moves, Vector3[] bare, Vector3[] at, int first, List<int> skin, List<int> under, float? hips)
		{
			Laid laid;
			lock (m_laid)
			{
				if (!m_laid.TryGetValue(kit, out laid))
					m_laid.Add(kit, laid = Lay(bare, first, skin));
			}
			for (int i = 0; i < m_at.Length; i++)
			{
				Vector3 p = laid.At[i];
				for (int k = i * m_ties; k < (i + 1) * m_ties; k++)
					p += m_share[k] * moves[m_tie[k]];
				at[first + i] = p;
			}
			skin = laid.Skin;
			List<int> faces = m_faces.ConvertAll(i => first + i);
			Garments.KeepOff(faces, skin, at, Room, Reach, twins: Twins);
			if (under.Count > 0)
				Garments.KeepOff(faces, under, at, p => Apart + laid.Depth[p - first], UnderReach, ends: true, twins: Twins);
			Stack(laid.Sheets, at, first, skin);
			Carry(laid.At, at, first);

			float Room(int p)
			{
				if (hips == null)
					return laid.Room[p - first];
				float past = Math.Max(at[p].Y - hips.Value - HipAbove, hips.Value - HipBelow - at[p].Y);
				return Math.Max(laid.Room[p - first], (HipRoom * MathHelper.Clamp(1 - (past / HipFade), 0, 1)) + laid.Depth[p - first]);
			}

			int[] Twins(int p) => Array.ConvertAll(laid.Twins[p - first], i => first + i);
		}

		/// <summary>Keeps each sheet off those beneath it.</summary>
		static void Stack(List<List<int>> sheets, Vector3[] at, int first, List<int> skin)
		{
			var beneath = new List<int>();
			for (int i = 0; i < sheets.Count; i++)
			{
				List<int> faces = sheets[i].ConvertAll(p => first + p);
				if (i > 0)
					Garments.KeepOff(faces, beneath, at, p => SheetsApart, UnderReach, ends: true);
				if (i + 1 < sheets.Count)
					beneath.AddRange(Garments.Outside(faces, skin, at, Reach));
			}
		}

		static void Layers(Laid laid, float[] height)
		{
			Vector3[] at = laid.At;
			laid.Depth = new float[at.Length];
			laid.Twins = new int[at.Length][];
			var order = new int[at.Length];
			for (int i = 0; i < order.Length; i++)
				order[i] = i;
			Array.Sort(Array.ConvertAll(at, p => p.Y), order);
			Parallel.For(0, order.Length, k =>
			{
				int i = order[k];
				var twins = new List<int>();
				float low = height[i];
				foreach (int step in new[] { -1, 1 })
				{
					for (int j = k + step; j >= 0 && j < order.Length && Math.Abs(at[order[j]].Y - at[i].Y) < LayerWidth; j += step)
					{
						int o = order[j];
						if (float.IsNaN(height[o]) || float.IsNaN(height[i]) || (at[o] - at[i]).LengthSquared() > LayerWidth * LayerWidth)
							continue;
						low = Math.Min(low, height[o]);
						if (Math.Abs(height[o] - height[i]) > LayerApart)
							twins.Add(o);
					}
				}
				twins.Sort((a, b) => (at[a] - at[i]).LengthSquared().CompareTo((at[b] - at[i]).LengthSquared()));
				laid.Twins[i] = twins.GetRange(0, Math.Min(MostTwins, twins.Count)).ToArray();
				laid.Depth[i] = float.IsNaN(low) ? 0 : Math.Min(height[i] - low, MostDepth);
			});
		}

		static Cloth Read(string path)
		{
			using (var r = new BinaryReader(new BufferedStream(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), 1 << 16)))
			{
				if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "CCWR" || r.ReadInt32() != FormatVersion)
					throw new InvalidDataException(path + " is no clothing of this version");
				var c = new Cloth { m_at = new Vector3[r.ReadInt32()], m_ties = r.ReadInt32(), m_point = new int[r.ReadInt32()], m_indices = new int[r.ReadInt32()], m_bones = new string[r.ReadInt32()] };
				for (int i = 0; i < c.m_bones.Length; i++)
					c.m_bones[i] = r.ReadString();
				int n = c.m_at.Length;
				c.m_tie = new ushort[n * c.m_ties];
				c.m_share = new float[n * c.m_ties];
				c.m_bone = new Vector4I[n];
				c.m_weight = new Vector4[n];
				for (int i = 0; i < n; i++)
				{
					c.m_at[i] = Vector(r);
					for (int k = i * c.m_ties; k < (i + 1) * c.m_ties; k++)
					{
						c.m_tie[k] = r.ReadUInt16();
						if (c.m_tie[k] >= Cage.Points)
							throw new InvalidDataException(path + " is tied to a point the body doesn't have");
					}
					for (int k = i * c.m_ties; k < (i + 1) * c.m_ties; k++)
						c.m_share[k] = r.ReadSingle();
					c.m_bone[i] = new Vector4I(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
					c.m_weight[i] = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
				}
				int corners = c.m_point.Length;
				c.m_normal = new Vector3[corners];
				c.m_tangent = new Vector3[corners];
				c.m_binormal = new Vector3[corners];
				c.m_picture = new Vector2[corners];
				for (int i = 0; i < corners; i++)
				{
					c.m_point[i] = r.ReadInt32();
					c.m_normal[i] = Vector(r);
					c.m_tangent[i] = Vector(r);
					c.m_binormal[i] = Vector(r);
					c.m_picture[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
				}
				for (int i = 0; i < c.m_indices.Length; i++)
					c.m_indices[i] = r.ReadInt32();
				c.Sort();
				return c;
			}
		}

		static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

		/// <summary>Tells the hard parts from the cloth they sit on.</summary>
		void Sort()
		{
			m_faces = new List<int>();
			m_hard = new List<Part>();
			m_sheets = new List<List<int>>();
			var small = new List<List<int>>();
			foreach (List<int> part in Suit.Pieces(new List<int>(Array.ConvertAll(m_indices, i => m_point[i]))))
			{
				if (Suit.Size(m_at, new HashSet<int>(part)) <= Small)
				{
					small.Add(part);
					continue;
				}
				m_faces.AddRange(part);
				m_sheets.Add(part);
			}
			if (m_faces.Count == 0)
			{
				small.ForEach(m_faces.AddRange);
				m_sheets.Add(m_faces);
				return;
			}
			var cloth = new List<int>(new HashSet<int>(m_faces));
			foreach (List<int> faces in small)
			{
				var own = new List<int>(new HashSet<int>(faces));
				var part = new Part { Points = own.ToArray(), Follows = new int[own.Count * Followed] };
				for (int i = 0; i < own.Count; i++)
				{
					Vector3 p = m_at[own[i]];
					var far = new float[Followed];
					for (int k = 0; k < Followed; k++)
						far[k] = float.MaxValue;
					foreach (int s in cloth)
					{
						float d = (m_at[s] - p).LengthSquared();
						int k = Followed - 1;
						if (d >= far[k])
							continue;
						for (; k > 0 && far[k - 1] > d; k--)
						{
							far[k] = far[k - 1];
							part.Follows[(i * Followed) + k] = part.Follows[(i * Followed) + k - 1];
						}
						far[k] = d;
						part.Follows[(i * Followed) + k] = s;
					}
				}
				m_hard.Add(part);
			}
		}

		/// <summary>The piece off the skin of the base body, and how far off it is there.</summary>
		Laid Lay(Vector3[] bare, int first, List<int> skin)
		{
			var both = (Vector3[])bare.Clone();
			m_at.CopyTo(both, first);
			List<int> faces = m_faces.ConvertAll(i => first + i);
			skin = Garments.Near(skin, faces, both, Reach);
			var height = new float[m_at.Length];
			for (int i = 0; i < height.Length; i++)
				height[i] = float.NaN;
			Garments.Heights(faces, skin, both, Reach, (p, h) => height[p - first] = h);
			List<List<int>> sheets = InOrder(height);
			Garments.KeepOff(faces, skin, both, p => Least, Reach);
			Stack(sheets, both, first, skin);
			Carry(m_at, both, first);
			var laid = new Laid { At = new Vector3[m_at.Length], Room = new float[m_at.Length], Skin = skin, Sheets = sheets };
			Array.Copy(both, first, laid.At, 0, laid.At.Length);
			Garments.Heights(faces, skin, both, Reach, (p, h) => height[p - first] = Math.Max(h, Least));
			Layers(laid, height);
			for (int i = 0; i < height.Length; i++)
				laid.Room[i] = float.IsNaN(height[i]) ? Least : Math.Min(height[i] - laid.Depth[i], Kept) + laid.Depth[i];
			return laid;
		}

		/// <summary>The sheets, innermost first: which of two lies over the other is told where they are close.</summary>
		List<List<int>> InOrder(float[] height)
		{
			var points = m_sheets.ConvertAll(s => new List<int>(new HashSet<int>(s)));
			var over = new int[points.Count];           // how many sheets each lies over
			for (int a = 0; a < points.Count; a++)
			{
				for (int b = a + 1; b < points.Count; b++)
				{
					double higher = 0;
					foreach (int i in points[a])
					{
						int near = -1;
						float best = LayerWidth * LayerWidth;
						foreach (int j in points[b])
						{
							float d = (m_at[j] - m_at[i]).LengthSquared();
							if (d < best && !float.IsNaN(height[j]))
							{
								best = d;
								near = j;
							}
						}
						if (near >= 0 && !float.IsNaN(height[i]))
							higher += height[i] - height[near];
					}
					if (higher > 0)
						over[a]++;
					else if (higher < 0)
						over[b]++;
				}
			}
			var order = new List<int>();
			for (int i = 0; i < over.Length; i++)
				order.Add(i);
			order.Sort((a, b) => over[a] != over[b] ? over[a].CompareTo(over[b]) : a.CompareTo(b));
			return order.ConvertAll(i => m_sheets[i]);
		}

		/// <summary>Takes the hard parts along with the cloth round them, which went from its places in from to those in at.</summary>
		void Carry(Vector3[] from, Vector3[] at, int first)
		{
			foreach (Part part in m_hard)
			{
				var goal = new Vector3[part.Points.Length];
				var share = new float[goal.Length];
				for (int i = 0; i < goal.Length; i++)
				{
					Vector3 move = Vector3.Zero;
					for (int k = 0; k < Followed; k++)
					{
						int s = part.Follows[(i * Followed) + k];
						move += at[first + s] - from[s];
					}
					goal[i] = from[part.Points[i]] + (move / Followed);
					share[i] = 1;
				}
				Matrix whole = Suit.Similar(Array.ConvertAll(part.Points, p => from[p]), goal, share, 0.9f, 1.1f);
				foreach (int p in part.Points)
					at[first + p] = Vector3.Transform(from[p], whole);
			}
		}

		sealed class Part
		{
			public int[] Points;
			public int[] Follows;       // Followed points of the cloth for each
		}

		sealed class Laid
		{
			public Vector3[] At;
			public float[] Room;        // the least distance each point keeps to the skin
			public float[] Depth;       // how far each lies above the lowest of the piece near it ...
			public int[][] Twins;       // ... and the points of the piece's other layers there: a hem, a collar or a pocket has some
			public List<List<int>> Sheets;     // innermost first
			public List<int> Skin;      // the faces it lies over: a hand beside the hip is none of a skirt's
		}
	}
}

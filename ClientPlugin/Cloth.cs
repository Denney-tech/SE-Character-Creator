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
	/// then kept off the skin and off what is worn under it. Buttons, buckles, pouches and the like keep their shape and size. Read-only once loaded.
	/// </summary>
	public sealed class Cloth
	{
		public const string MaterialPrefix = "CC_Wear_";
		public const float Ankle = 0.09f;   // m on the base body: a shoe is stiff up to here ...

		const int FormatVersion = 1;
		const float Least = 0.002f;         // m: the least room between the skin and any piece
		const float HipRoom = 0.01f;        // m: the room of loose cloth around the hips, where the legs' lifting brings the body nearest to it
		const float HipAbove = 0.1f;        // m from the hips' joint: as far as that goes in full ...
		const float HipBelow = 0.2f;
		const float HipFade = 0.06f;        // m: ... and over what height it ends
		const float Kept = 0.006f;          // m: a piece further off than this may come nearer: its ties alone keep the rest of its thickness
		const float Reach = 0.05f;          // m: skin further away has nothing to do with a piece
		const float Apart = 0.003f;         // m between two pieces worn over each other
		const float SoleGives = 0.04f;      // m: from the ground up to here a shoe comes to follow the foot's height
		const float SockFrom = 0.02f;       // m: a sock starts in its shoe, between this and the ankle ...
		const float SockTo = 0.12f;         // m: ... and ends on the leg, over this ...
		const float SockTop = 0.35f;        // m: ... and under this
		const float OpeningWidth = 0.02f;   // m: ... further than this from its opening ...
		const float OpeningFade = 0.025f;   // ... and by this much more it is as stiff as it gets
		const float UnderReach = 0.025f;    // m: a piece worn beneath, further away than this, is not in the way
		const float Small = 0.05f;          // m: a part of a piece up to this size is hard
		const float LayerWidth = 0.012f;    // m: points of a piece this near, and further apart in height than LayerApart, are in two layers of it
		const float SheetsApart = 0.002f;   // m between two unjoined parts of a piece
		const float LayerApart = 0.0015f;
		const int MostTwins = 8;
		const float MostDepth = 0.01f;
		const float Smallest = 0.85f;       // a hard part in the wearer's size: how much smaller ...
		const float Largest = 1.25f;        // ... or larger than it was made
		const float LiftReach = 0.05f;      // m: cloth or skin further from a hard part doesn't touch it
		const float PlateRoom = 0.008f;     // m between a plate and what is under it, if it was made with as much: a knee bends beneath it
		const float MostLift = 0.03f;       // m such a part is lifted at most, to lie on what is under it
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
		List<Part> m_hard;          // ... and what doesn't: small things on it ...
		List<List<int>> m_things;   // ... and larger ones, which are among the sheets too
		bool m_isSized;

		public int Points => m_at.Length;

		/// <summary>The height of its lowest point, as it was made.</summary>
		public float Lowest
		{
			get
			{
				float low = float.MaxValue;
				foreach (Vector3 p in m_at)
					low = Math.Min(low, p.Y);
				return low;
			}
		}

		/// <summary>The piece in a file, read on first use. hard and sized: see Clothes.Piece.</summary>
		public static Cloth Load(string path, float hard = 0, bool sized = false)
		{
			string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + hard + sized;
			lock (s_loaded)
			{
				if (!s_loaded.TryGetValue(key, out Cloth c))
				{
					c = Read(path);
					c.m_isSized = sized;
					c.FindThings(hard);
					s_loaded.Add(key, c);
				}
				return c;
			}
		}

		/// <summary>Whether a bone is one of an arm, from the shoulder's joint on.</summary>
		public static bool IsArm(string bone) => bone.Contains("arm") || bone.Contains("Palm") || bone.StartsWith("SE_RigL_", StringComparison.Ordinal) || bone.StartsWith("SE_RigR_", StringComparison.Ordinal);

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

		/// <summary>The same of a pair of shoes' uppers alone.</summary>
		public List<int> Uppers(int first) => Uppers().ConvertAll(i => first + i);

		/// <summary>
		/// Puts the points (from first on in at) on a body: moves are those of MakeHuman's points (see Cage), bare and at the
		/// source vertices' places on the kit's base body and on this one, skin, bra and under faces in source vertices, under those of
		/// what is worn beneath. kit names the base body. hips: the height of the hips' joint, for a loose piece. chest: null where cloth just
		/// follows the skin, and fitted: it is drawn in there. shoes: they keep their shape round the feet, which don't show in them.
		/// </summary>
		internal void Fit(string kit, Vector3[] moves, Vector3[] bare, Vector3[] at, int first, List<int> skin, List<int> bra, List<int> under, float? hips, Drape chest, bool shoes, bool fitted)
		{
			Laid laid;
			lock (m_laid)
			{
				if (!m_laid.TryGetValue(kit, out laid))
					m_laid.Add(kit, laid = Lay(bare, first, skin, shoes));
			}
			for (int i = 0; i < m_at.Length; i++)
			{
				Vector3 p = laid.At[i];
				for (int k = i * m_ties; k < (i + 1) * m_ties; k++)
					p += m_share[k] * moves[m_tie[k]];
				if (shoes) // every body stands at the same height, so a sole stays as flat as it was made
					p.Y = MathHelper.Lerp(laid.At[i].Y, p.Y, MathHelper.Clamp(laid.At[i].Y / SoleGives, 0, 1));
				at[first + i] = p;
			}
			chest?.Lay(laid.Sheets, at, first, i => 1 - ArmShare(i), i => laid.Off[i], i => laid.Under[i], hips != null, fitted);
			skin = laid.Skin;
			List<int> faces = m_faces.ConvertAll(i => first + i);
			Garments.KeepOff(faces, skin, at, Room, Reach, twins: Twins, gives: Gives);
			if (bra.Count > 0)
				Garments.KeepOff(faces, bra, at, p => Apart + laid.Depth[p - first], UnderReach, twins: Twins, gives: Gives);
			if (under.Count > 0)
				Garments.KeepOff(faces, under, at, p => Apart + laid.Depth[p - first], UnderReach, ends: true, twins: Twins, gives: Gives);
			Stack(laid.Sheets, at, first, skin, laid.Gives);
			if (under.Count > 0)
			{
				skin = new List<int>(skin);
				skin.AddRange(under);
			}
			Stiffen(laid.At, at, first, skin, laid.Own);
			Carry(laid.At, at, first);

			float Gives(int p) => laid.Gives[p - first];

			float Room(int p)
			{
				if (hips == null)
					return laid.Room[p - first];
				float past = Math.Max(at[p].Y - hips.Value - HipAbove, hips.Value - HipBelow - at[p].Y);
				return Math.Max(laid.Room[p - first], (HipRoom * MathHelper.Clamp(1 - (past / HipFade), 0, 1)) + laid.Depth[p - first]);
			}

			int[] Twins(int p) => Array.ConvertAll(laid.Twins[p - first], i => first + i);
		}

		/// <summary>Keeps each sheet off those beneath it, but for the points of a stiff shoe, whose parts were made for each other.</summary>
		static void Stack(List<List<int>> sheets, Vector3[] at, int first, List<int> skin, float[] gives)
		{
			var beneath = new List<int>();
			for (int i = 0; i < sheets.Count; i++)
			{
				List<int> faces = sheets[i].ConvertAll(p => first + p);
				if (i > 0)
					Garments.KeepOff(faces, beneath, at, p => SheetsApart, UnderReach, ends: true, gives: p => gives[p - first]);
				if (i + 1 < sheets.Count)
					beneath.AddRange(Garments.Outside(faces, skin, at, Reach));
			}
			if (Array.TrueForAll(gives, g => g >= 1))
				return;

			// Where a shoe is stiff the sock in it gives way.
			List<bool> isSock = sheets.ConvertAll(s =>
			{
				float low = float.MaxValue;
				float high = float.MinValue;
				foreach (int p in s)
				{
					low = Math.Min(low, at[first + p].Y);
					high = Math.Max(high, at[first + p].Y);
				}
				return low > SockFrom && low < Ankle && high > SockTo && high < SockTop;
			});
			var over = new List<int>();
			for (int i = 0; i < sheets.Count; i++)
			{
				if (!isSock[i])
					over.AddRange(Garments.Outside(sheets[i].ConvertAll(p => first + p), skin, at, Reach));
			}
			for (int i = 0; i < sheets.Count; i++)
			{
				if (isSock[i])
					Garments.Tuck(sheets[i].ConvertAll(p => first + p), over, at, SheetsApart, UnderReach);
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
			laid.Under = new float[at.Length];
			for (int i = 0; i < at.Length; i++)
			{
				foreach (int o in laid.Twins[i])
					laid.Under[i] = Math.Max(laid.Under[i], laid.Depth[o] - laid.Depth[i]);
			}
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

		/// <summary>How much of point i goes with an arm.</summary>
		float ArmShare(int i)
		{
			Vector4I b = m_bone[i];
			Vector4 w = m_weight[i];
			return (IsArm(m_bones[b.X]) ? w.X : 0) + (IsArm(m_bones[b.Y]) ? w.Y : 0) + (IsArm(m_bones[b.Z]) ? w.Z : 0) + (IsArm(m_bones[b.W]) ? w.W : 0);
		}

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

		/// <summary>Finds the larger hard parts, and has each move with the same bones all over, so that no pose bends it.</summary>
		void FindThings(float size)
		{
			m_things = Suit.Together(m_sheets.FindAll(s => s != m_faces && Suit.Size(m_at, new HashSet<int>(s)) <= size), m_at);
			foreach (List<int> thing in m_things)
			{
				var points = new HashSet<int>(thing);
				var sum = new float[m_bones.Length];
				foreach (int p in points)
				{
					for (int k = 0; k < 4; k++)
						sum[m_bone[p][k]] += m_weight[p][k];
				}
				var most = new int[sum.Length];
				for (int i = 0; i < most.Length; i++)
					most[i] = i;
				Array.Sort(most, (a, b) => sum[a] != sum[b] ? sum[b].CompareTo(sum[a]) : a.CompareTo(b));
				Vector4I bone = default;
				Vector4 weight = default;
				float all = 0;
				for (int k = 0; k < 4 && k < most.Length; k++)
					all += sum[most[k]];
				for (int k = 0; k < 4 && k < most.Length; k++)
				{
					bone[k] = most[k];
					weight[k] = sum[most[k]] / all;
				}
				foreach (int p in points)
				{
					m_bone[p] = bone;
					m_weight[p] = weight;
				}
			}
		}

		/// <summary>Gives the larger hard parts, which were moved as if they bent, their shape back: that of from. Then they are lifted off
		/// what they sank into: own is how far off it each point of the piece was on the base body, and is filled in when it is empty and at holds that.</summary>
		void Stiffen(Vector3[] from, Vector3[] at, int first, List<int> skin, Dictionary<int, float> own)
		{
			if (m_things.Count == 0)
				return;
			var hard = new HashSet<int>();
			var faces = new List<int>();
			var points = m_things.ConvertAll(t => new List<int>(new HashSet<int>(t)).ToArray());
			for (int t = 0; t < points.Count; t++)
			{
				hard.UnionWith(points[t]);
				faces.AddRange(m_things[t].ConvertAll(i => first + i));
				Vector3[] made = Array.ConvertAll(points[t], p => from[p]);
				Matrix to = Suit.Similar(made, Array.ConvertAll(points[t], p => at[first + p]), Array.ConvertAll(points[t], p => 1f), m_isSized ? Smallest : 1, m_isSized ? Largest : 1);
				for (int i = 0; i < made.Length; i++)
					at[first + points[t][i]] = Vector3.Transform(made[i], to);
			}
			var under = new List<int>(skin);
			for (int i = 0; i < m_faces.Count; i += 3)
			{
				if (!hard.Contains(m_faces[i]))
					under.AddRange(new[] { first + m_faces[i], first + m_faces[i + 1], first + m_faces[i + 2] });
			}
			if (own.Count == 0)
			{
				var was = (Vector3[])at.Clone();
				from.CopyTo(was, first);
				Garments.Heights(faces, under, was, LiftReach, (int p, float height) => own[p - first] = height);
			}
			Dictionary<int, Vector3> lack = Garments.Lacks(faces, under, at, LiftReach, own, m_isSized ? PlateRoom : 0, first);
			foreach (int[] part in points)
			{
				int[] placed = Array.ConvertAll(part, p => first + p);
				Vector3 by = Garments.Lift(placed, lack, MostLift);
				foreach (int p in placed)
					at[p] += by;
			}
		}

		/// <summary>The piece off the skin of the base body, and how far off it is there.</summary>
		Laid Lay(Vector3[] bare, int first, List<int> skin, bool shoes)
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
			float[] gives = shoes ? Softness() : Array.ConvertAll(m_at, p => 1f);
			Garments.KeepOff(faces, skin, both, p => Least, Reach, gives: p => gives[p - first]);
			Stack(sheets, both, first, skin, gives);
			var own = new Dictionary<int, float>();
			Vector3[] made = m_at;
			if (m_isSized)
			{
				// Plates and their straps were just laid over each other.
				made = new Vector3[m_at.Length];
				Array.Copy(both, first, made, 0, made.Length);
			}
			Stiffen(made, both, first, skin, own);
			Carry(m_at, both, first);
			var laid = new Laid { At = new Vector3[m_at.Length], Room = new float[m_at.Length], Skin = skin, Sheets = sheets, Gives = gives, Own = own };
			Array.Copy(both, first, laid.At, 0, laid.At.Length);
			Garments.Heights(faces, skin, both, Reach, (p, h) => height[p - first] = Math.Max(h, Least));
			laid.Off = Array.ConvertAll(height, h => float.IsNaN(h) ? Reach : h);
			Layers(laid, height);
			for (int i = 0; i < height.Length; i++)
				laid.Room[i] = float.IsNaN(height[i]) ? Least : Math.Min(height[i] - laid.Depth[i], Kept) + laid.Depth[i];
			return laid;
		}

		/// <summary>The part of each shoe of a pair that reaches highest: not its sole, a buckle or a lace.</summary>
		List<int> Uppers()
		{
			var highest = new[] { float.MinValue, float.MinValue };
			var uppers = new List<int>[2];
			foreach (List<int> s in m_sheets)
			{
				int side = m_at[s[0]].X > 0 ? 1 : 0;
				float top = float.MinValue;
				foreach (int i in s)
					top = Math.Max(top, m_at[i].Y);
				if (top <= highest[side])
					continue;
				highest[side] = top;
				uppers[side] = s;
			}
			var both = new List<int>();
			foreach (List<int> u in uppers)
				both.AddRange(u ?? new List<int>());
			return both;
		}

		/// <summary>The edge of each shoe's upper that lies highest: the others are seams, to the sole or between its parts.</summary>
		List<int> Opening(List<int> uppers)
		{
			var beside = new Dictionary<int, List<int>>();
			foreach (KeyValuePair<long, int> s in Drape.Sides(uppers))
			{
				if (s.Value != 1)
					continue;
				Join((int)(s.Key >> 32), (int)s.Key);
				Join((int)s.Key, (int)(s.Key >> 32));
			}
			var highest = new[] { float.MinValue, float.MinValue };
			var found = new[] { new List<int>(), new List<int>() };
			var done = new HashSet<int>();
			foreach (int start in beside.Keys)
			{
				if (!done.Add(start))
					continue;
				var edge = new List<int> { start };
				float sum = 0;
				for (int k = 0; k < edge.Count; k++)
				{
					sum += m_at[edge[k]].Y;
					foreach (int o in beside[edge[k]])
					{
						if (done.Add(o))
							edge.Add(o);
					}
				}
				int side = m_at[start].X > 0 ? 1 : 0;
				if (sum / edge.Count <= highest[side])
					continue;
				highest[side] = sum / edge.Count;
				found[side] = edge;
			}
			found[0].AddRange(found[1]);
			return found[0];

			void Join(int a, int b)
			{
				if (!beside.TryGetValue(a, out List<int> to))
					beside.Add(a, to = new List<int>());
				to.Add(b);
			}
		}

		/// <summary>How soft each point of a shoe is: 1 at its opening and above the ankle, 0 round the foot, and between them something in between.</summary>
		float[] Softness()
		{
			List<int> rim = Opening(Uppers());
			return Array.ConvertAll(m_at, p =>
			{
				float near = float.MaxValue;
				foreach (int r in rim)
					near = Math.Min(near, (m_at[r] - p).LengthSquared());
				return MathHelper.Clamp(Math.Max((p.Y - Ankle) / OpeningFade, (OpeningWidth - (float)Math.Sqrt(near)) / OpeningFade) + 1, 0, 1);
			});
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
			public float[] Off;         // how far off the skin each point is
			public float[] Gives;       // how far the skin can push each point, 0 to 1
			public Dictionary<int, float> Own; // how far off what is under them the hard parts' points were made
			public float[] Room;        // the least distance each point keeps to the skin
			public float[] Depth;       // how far each lies above the lowest of the piece near it ...
			public float[] Under;       // ... and below the highest ...
			public int[][] Twins;       // ... and the points of the piece's other layers there: a hem, a collar or a pocket has some
			public List<List<int>> Sheets;     // innermost first
			public List<int> Skin;      // the faces it lies over: a hand beside the hip is none of a skirt's
		}
	}
}

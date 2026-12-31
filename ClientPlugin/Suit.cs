using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// The game's own space suit, read from the player's installed game and fitted to a baked body.
	/// Its cloth is laid over the kit's base body once, bone by bone, and then follows the skin under it, keeping its distance to it: a suit
	/// is thick, never a second skin. What lies on the cloth follows the cloth. Hard things (helmet, backpack, plates, boots) only
	/// move, turn and change size as a whole. The boots have a sole the body stands on (Sole).
	/// </summary>
	public sealed class Suit
	{
		/// <summary>What the boots put under the feet.</summary>
		public static readonly Footing Sole = new Footing(SoleHeight, SoleHeight);

		const float SoleHeight = 0.03f;     // m
		const float BootRoom = 0.05f;       // m: how much longer than the bare foot a boot is
		const float Hard = 0.20f;           // m: a piece on the cloth up to this size keeps its shape; longer ones are straps
		const float ClothReach = 0.07f;     // m: skin further away has nothing to do with the cloth
		const float FieldWidth = 0.03f;     // m: how wide a patch of skin (or cloth) a place follows
		const int Followed = 24;            // places at most in that patch
		const float CollarLow = 1.42f;      // m, on the suit: from here up the cloth goes with the helmet, not the shoulders ...
		const float CollarHigh = 1.53f;     // ... and from here it does so wholly
		const float CollarWide = 0.17f;     // m from the middle: beyond it are the shoulders
		const float HoodRoom = 0.004f;      // m under the hood
		const float HelmetBits = 1.60f;     // m: small pieces of cloth material above this belong to the helmet

		const string Helmet = "Head";       // the names of the suit's parts (materials)
		const string Hood = "Spacesuit_hood";
		const string Pack = "Backpack";
		const string Gear = "Gear";
		const string Face = "Astronaut_head";
		const string Boots = "Boots";
		const string Skin = "CC_Head_Skin";
		const string ChestBone = "FrontJetpackDummy_01";
		const string PackBone = "BackJetpackDummy_01";

		static readonly string[] HelmetParts = { Helmet, "Headlight" };
		static readonly string[] BootParts = { Boots, "Emissive" };
		static readonly Dictionary<string, float> Cloth = new Dictionary<string, float> // the cloth, and the least room (m) under it
		{
			{ "Cloth", 0.010f },
			{ "Arms", 0.008f },
			{ "RightArm", 0.008f },
			{ "LeftGlove", 0.003f },
			{ "RightGlove", 0.003f },
		};

		static readonly string[] HelmetBones = { "LeftLightDummy", "RightLightDummy", "SE_RigHelmetGlassBone" };

		static readonly Dictionary<string, Suit> s_suits = new Dictionary<string, Suit>(StringComparer.OrdinalIgnoreCase);

		readonly Dictionary<string, object> m_tags;
		readonly List<MyMeshPartInfo> m_parts;
		readonly Matrix[] m_rest;                   // the suit's bones, in the model
		readonly string[] m_bones;
		readonly int[] m_source;                    // each vertex's point: vertices at one place are one
		readonly Vector3[] m_at;                    // the points, as the game has them
		readonly List<int>[] m_faces;               // by part, in points
		readonly Dictionary<string, Laid> m_laid = new Dictionary<string, Laid>();  // by kit

		Suit(string path)
		{
			var importer = new MyModelImporter();
			importer.ImportData(path);
			m_tags = importer.GetTagData();
			if (m_tags == null || !m_tags.TryGetValue("Vertices", out object v) || !(v is HalfVector4[] vertices))
				throw new InvalidDataException("could not read " + path);
			m_parts = (List<MyMeshPartInfo>)m_tags["MeshParts"];
			var bones = (MyModelBone[])m_tags["Bones"];
			m_rest = Rest(bones);
			m_bones = Array.ConvertAll(bones, b => b.Name);

			var points = new Dictionary<Vector3, int>();
			var at = new List<Vector3>();
			m_source = new int[vertices.Length];
			for (int i = 0; i < vertices.Length; i++)
			{
				Vector3 p = PositionPacker.UnpackPosition(ref vertices[i]);
				if (!points.TryGetValue(p, out int s))
				{
					s = at.Count;
					points.Add(p, s);
					at.Add(p);
				}
				m_source[i] = s;
			}
			m_at = at.ToArray();
			m_faces = new List<int>[m_parts.Count];
			for (int i = 0; i < m_faces.Length; i++)
				m_faces[i] = m_parts[i].m_indices.ConvertAll(k => m_source[k]);
		}

		/// <summary>The suit in a model file of the game's, read on first use.</summary>
		public static Suit Load(string path)
		{
			lock (s_suits)
			{
				if (!s_suits.TryGetValue(path, out Suit suit))
					s_suits.Add(path, suit = new Suit(path));
				return suit;
			}
		}

		/// <summary>Whether a part of the body is out of sight under the suit.</summary>
		public static bool Covers(string material) =>
			material.StartsWith("CC_Body_", StringComparison.Ordinal) || material.StartsWith("CC_Base_", StringComparison.Ordinal)
			|| material.StartsWith(HairRig.MaterialPrefix, StringComparison.Ordinal);

		/// <summary>Whether a part of the suit is something carried on it (packs, straps, pouches), not what it is made of.</summary>
		public static bool IsGear(string material) => material == Pack || material == Gear;

		/// <summary>The rest pose of the bones in a model's tags.</summary>
		public static Matrix[] Rest(Dictionary<string, object> tags) => Rest((MyModelBone[])tags["Bones"]);

		/// <summary>
		/// Puts the suit on the body in tags. bare holds the kit's source vertices on its base body, at the same on this one, which already
		/// stands on the suit's sole; both grow by the suit's points, bare by the game's places for them. kit names the base body.
		/// </summary>
		public void Add(string kit, Dictionary<string, object> tags, List<MyMeshPartInfo> parts, ref int[] source, ref HalfVector4[] vertices, ref Vector3[] bare, ref Vector3[] at, Matrix[] bareRest)
		{
			int first = at.Length;
			var skin = new List<int>();
			var head = new List<int>();
			foreach (MyMeshPartInfo part in parts)
			{
				string name = part.GetMaterialName();
				if (name == Skin)
					head.AddRange(part.m_indices.ConvertAll(Of(source)));
				if (name == Skin || name.StartsWith("CC_Body_", StringComparison.Ordinal))
					skin.AddRange(part.m_indices.ConvertAll(Of(source)));
			}
			Laid laid;
			lock (m_laid)
			{
				if (!m_laid.TryGetValue(kit, out laid))
					m_laid.Add(kit, laid = new Laid(this, tags, source, bare, skin, bareRest));
			}
			Matrix helmet = HelmetTo(at, head);
			Vector3[] fitted = laid.Fit(bare, at, skin, head, helmet, out Matrix pack, out Matrix chest);

			Array.Resize(ref bare, first + m_at.Length);
			m_at.CopyTo(bare, first);
			Array.Resize(ref at, first + m_at.Length);
			fitted.CopyTo(at, first);
			Join(tags, parts, first, ref source, ref vertices);

			var bones = (MyModelBone[])tags["Bones"];
			foreach (string name in HelmetBones)
				Move(bones, name, helmet);
			Move(bones, PackBone, pack);
			Move(bones, ChestBone, chest);
		}

		internal static float Size(Vector3[] at, HashSet<int> piece)
		{
			var box = BoundingBox.CreateInvalid();
			foreach (int p in piece)
				box.Include(at[p]);
			return box.Size.Max();
		}

		/// <summary>The faces in groups that hang together.</summary>
		internal static List<List<int>> Pieces(List<int> faces)
		{
			var parent = new Dictionary<int, int>();
			int Root(int i)
			{
				if (!parent.TryGetValue(i, out _))
					parent[i] = i;
				while (parent[i] != i)
					i = parent[i] = parent[parent[i]];
				return i;
			}
			for (int i = 0; i + 2 < faces.Count; i += 3)
			{
				parent[Root(faces[i])] = Root(faces[i + 1]);
				parent[Root(faces[i + 1])] = Root(faces[i + 2]);
			}
			var groups = new Dictionary<int, List<int>>();
			for (int i = 0; i + 2 < faces.Count; i += 3)
			{
				int r = Root(faces[i]);
				if (!groups.TryGetValue(r, out List<int> g))
					groups.Add(r, g = new List<int>());
				g.Add(faces[i]);
				g.Add(faces[i + 1]);
				g.Add(faces[i + 2]);
			}
			return new List<List<int>>(groups.Values);
		}

		/// <summary>
		/// The turn, move and size change that best takes the points from to the points to (B. Horn, Closed-form solution of
		/// absolute orientation using unit quaternions, 1987), the size within limits.
		/// </summary>
		internal static Matrix Similar(Vector3[] from, Vector3[] to, float[] share, float smallest, float largest)
		{
			Vector3 a = Vector3.Zero, b = Vector3.Zero;
			float all = 0;
			for (int i = 0; i < from.Length; i++)
			{
				a += share[i] * from[i];
				b += share[i] * to[i];
				all += share[i];
			}
			a /= all;
			b /= all;
			double xx = 0, xy = 0, xz = 0, yx = 0, yy = 0, yz = 0, zx = 0, zy = 0, zz = 0, size = 0, spread = 0;
			for (int i = 0; i < from.Length; i++)
			{
				Vector3 p = from[i] - a;
				Vector3 q = to[i] - b;
				float w = share[i];
				xx += w * p.X * q.X;
				xy += w * p.X * q.Y;
				xz += w * p.X * q.Z;
				yx += w * p.Y * q.X;
				yy += w * p.Y * q.Y;
				yz += w * p.Y * q.Z;
				zx += w * p.Z * q.X;
				zy += w * p.Z * q.Y;
				zz += w * p.Z * q.Z;
				spread += w * p.LengthSquared();
			}
			double[,] n =
			{
				{ xx + yy + zz, yz - zy, zx - xz, xy - yx },
				{ yz - zy, xx - yy - zz, xy + yx, zx + xz },
				{ zx - xz, xy + yx, yy - xx - zz, yz + zy },
				{ xy - yx, zx + xz, yz + zy, zz - xx - yy },
			};
			double shift = 0;
			foreach (double x in n)
				shift += Math.Abs(x);
			double[] v = { 1, 0, 0, 0 };
			for (int round = 0; round < 200 && shift > 0; round++)
			{
				var next = new double[4];
				double length = 0;
				for (int i = 0; i < 4; i++)
				{
					next[i] = shift * v[i] * 0.25;
					for (int k = 0; k < 4; k++)
						next[i] += n[i, k] * v[k];
					length += next[i] * next[i];
				}
				for (int i = 0; i < 4; i++)
					v[i] = next[i] / Math.Sqrt(length);
			}
			var turn = new Quaternion((float)v[1], (float)v[2], (float)v[3], (float)v[0]);
			for (int i = 0; i < from.Length; i++)
				size += share[i] * Vector3.Dot(Vector3.Transform(from[i] - a, turn), to[i] - b);
			float k1 = spread > 1e-12 ? MathHelper.Clamp((float)(size / spread), smallest, largest) : 1;
			return Matrix.CreateTranslation(-a) * Matrix.CreateScale(k1) * Matrix.CreateFromQuaternion(turn) * Matrix.CreateTranslation(b);
		}

		static Converter<int, int> Of(int[] source) => i => source[i];

		static Matrix[] Rest(MyModelBone[] bones)
		{
			var world = new Matrix[bones.Length];
			for (int i = 0; i < world.Length; i++)
			{
				world[i] = bones[i].Transform;
				for (int p = bones[i].Parent; p >= 0; p = bones[p].Parent)
					world[i] *= bones[p].Transform;
			}
			return world;
		}

		static List<int> Skeleton(Dictionary<string, object> tags) =>
			tags.TryGetValue("Animations", out object a) && a is ModelAnimations m && m.Skeleton.Count > 0 ? m.Skeleton : null;

		/// <summary>The top of a head, midway between the front and back of its upper part.</summary>
		static Vector3 Crown(Vector3[] at, List<int> head)
		{
			float top = float.MinValue;
			foreach (int s in head)
				top = Math.Max(top, at[s].Y);
			float front = float.MaxValue, back = float.MinValue;
			foreach (int s in head)
			{
				if (at[s].Y < top - 0.12f)
					continue;
				front = Math.Min(front, at[s].Z);
				back = Math.Max(back, at[s].Z);
			}
			return new Vector3(0, top, (front + back) / 2);
		}

		static bool IsBody(MyMeshPartInfo part) => part.GetMaterialName().StartsWith(Face, StringComparison.Ordinal);

		/// <summary>Which limb each point belongs to: 1 and 2 the arms, 3 and 4 the legs, 0 the trunk and head.</summary>
		static int[] Sides(Dictionary<string, object> tags, int[] source, int points)
		{
			var bones = (MyModelBone[])tags["Bones"];
			List<int> skeleton = Skeleton(tags);
			var indices = (Vector4I[])tags["BlendIndices"];
			var weights = (Vector4[])tags["BlendWeights"];
			int[] limb = Array.ConvertAll(bones, b => Limb(b.Name));
			var side = new int[points];
			for (int v = 0; v < source.Length; v++)
			{
				int most = 0;
				for (int k = 1; k < 4; k++)
				{
					if (weights[v][k] > weights[v][most])
						most = k;
				}
				side[source[v]] = limb[skeleton == null ? indices[v][most] : skeleton[indices[v][most]]];
			}
			return side;
		}

		static int Limb(string bone)
		{
			const string rig = "SE_Rig";
			if (!bone.StartsWith(rig, StringComparison.Ordinal) || bone.Length <= rig.Length + 1)
				return 0;
			char side = bone[rig.Length];
			char next = bone[rig.Length + 1];
			if ((side != 'L' && side != 'R') || (!char.IsUpper(next) && next != '_') || bone.EndsWith("Collarbone", StringComparison.Ordinal))
				return 0;
			bool leg = bone.Contains("Thigh") || bone.Contains("Calf") || bone.Contains("Foot");
			return (leg ? 3 : 1) + (side == 'L' ? 0 : 1);
		}

		/// <summary>Whether a place on one limb may follow one on the other: the trunk goes with all, a limb with no other.</summary>
		static bool Meet(int a, int b) => a == b || a == 0 || b == 0;

		static int[] Sorted(HashSet<int> set)
		{
			var a = new int[set.Count];
			set.CopyTo(a);
			Array.Sort(a);
			return a;
		}

		static Vector3[] Both(Vector3[] a, Vector3[] b)
		{
			var all = new Vector3[a.Length + b.Length];
			a.CopyTo(all, 0);
			b.CopyTo(all, a.Length);
			return all;
		}

		static List<int> Shift(List<int> faces, int by) => faces.ConvertAll(i => i + by);

		static float Lowest(Vector3[] at, List<int> piece)
		{
			float low = float.MaxValue;
			foreach (int p in piece)
				low = Math.Min(low, at[p].Y);
			return low;
		}

		/// <summary>Takes a bone to where to puts its place on the suit, and turns it along. Only for bones that carry no skin.</summary>
		void Move(MyModelBone[] bones, string name, Matrix to)
		{
			int i = Array.FindIndex(bones, b => b.Name == name);
			int own = Array.IndexOf(m_bones, name);
			if (i < 0 || own < 0 || bones[i].Parent < 0)
				return;
			Matrix[] rest = Rest(bones);
			Matrix turn = Matrix.Normalize(to);     // the piece may be larger or smaller, the bone stays rigid
			turn.Translation = Vector3.Zero;
			Matrix place = rest[i];
			place.Translation = Vector3.Zero;
			place *= turn;
			place.Translation = Vector3.Transform(m_rest[own].Translation, to);
			bones[i].Transform = place * Matrix.Invert(rest[bones[i].Parent]);
		}

		/// <summary>The helmet goes over this head as over the game's: level with its top, midway between its front and back.</summary>
		Matrix HelmetTo(Vector3[] at, List<int> head)
		{
			var own = new List<int>();
			for (int i = 0; i < m_parts.Count; i++)
			{
				if (m_parts[i].GetMaterialName().StartsWith(Face, StringComparison.Ordinal))
					own.AddRange(m_faces[i]);
			}
			return Matrix.CreateTranslation(Crown(at, head) - Crown(m_at, own));
		}

		/// <summary>Adds the suit's vertices and parts to the model, on the model's own bones of the same names.</summary>
		void Join(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, int first, ref int[] source, ref HalfVector4[] vertices)
		{
			var used = new bool[m_source.Length];
			foreach (MyMeshPartInfo part in m_parts)
			{
				if (IsBody(part))
					continue;
				foreach (int i in part.m_indices)
					used[i] = true;
			}
			var place = new int[used.Length];
			var kept = new List<int>();
			for (int i = 0; i < used.Length; i++)
			{
				if (!used[i])
					continue;
				place[i] = vertices.Length + kept.Count;
				kept.Add(i);
			}

			var bones = (MyModelBone[])tags["Bones"];
			List<int> ours = Skeleton(tags);
			var to = new int[m_bones.Length];
			for (int i = 0; i < to.Length; i++)
			{
				int b = Array.FindIndex(bones, x => x.Name == m_bones[i]);
				to[i] = ours == null || b < 0 ? b : ours.IndexOf(b);
			}
			List<int> theirs = Skeleton(m_tags);
			var indices = (Vector4I[])m_tags["BlendIndices"];
			var weights = (Vector4[])m_tags["BlendWeights"];
			var moved = new List<Vector4I>(kept.Count);
			foreach (int v in kept)
			{
				Vector4I bone = default;
				for (int k = 0; k < 4; k++)
				{
					if (weights[v][k] <= 0)
						continue;
					int b = to[theirs == null ? indices[v][k] : theirs[indices[v][k]]];
					bone[k] = b >= 0 ? b : throw new InvalidDataException("the body lacks a bone of the suit");
				}
				moved.Add(bone);
			}
			int count = vertices.Length;
			BeardCards.Append(tags, "Vertices", kept.ConvertAll(i => ((HalfVector4[])m_tags["Vertices"])[i]));
			BeardCards.Append(tags, "Normals", kept.ConvertAll(i => ((Byte4[])m_tags["Normals"])[i]));
			BeardCards.Append(tags, "Tangents", kept.ConvertAll(i => ((Byte4[])m_tags["Tangents"])[i]));
			BeardCards.Append(tags, "Binormals", kept.ConvertAll(i => ((Byte4[])m_tags["Binormals"])[i]));
			BeardCards.Append(tags, "TexCoords0", kept.ConvertAll(i => ((HalfVector2[])m_tags["TexCoords0"])[i]));
			BeardCards.Append(tags, "BlendIndices", moved);
			BeardCards.Append(tags, "BlendWeights", kept.ConvertAll(i => weights[i]));
			vertices = (HalfVector4[])tags["Vertices"];

			Array.Resize(ref source, count + kept.Count);
			for (int i = 0; i < kept.Count; i++)
				source[count + i] = first + m_source[kept[i]];
			foreach (MyMeshPartInfo part in m_parts)
			{
				if (IsBody(part))
					continue;
				parts.Add(new MyMeshPartInfo
				{
					m_MaterialDesc = part.m_MaterialDesc,
					m_MaterialHash = part.m_MaterialHash,
					Technique = part.Technique,
					m_indices = part.m_indices.ConvertAll(i => place[i]),
				});
			}
		}

		/// <summary>The suit's points moved from its own rest pose to the body's, by their bones.</summary>
		Vector3[] OnBones(Dictionary<string, object> tags, Matrix[] rest)
		{
			var bones = (MyModelBone[])tags["Bones"];
			var move = new Matrix[m_bones.Length];
			for (int i = 0; i < move.Length; i++)
			{
				int b = Array.FindIndex(bones, x => x.Name == m_bones[i]);
				move[i] = b < 0 ? Matrix.Identity : Matrix.Invert(m_rest[i]) * rest[b];
			}
			List<int> skeleton = Skeleton(m_tags);
			var indices = (Vector4I[])m_tags["BlendIndices"];
			var weights = (Vector4[])m_tags["BlendWeights"];
			var on = (Vector3[])m_at.Clone();
			for (int v = 0; v < m_source.Length; v++)
			{
				Vector3 sum = Vector3.Zero;
				float all = 0;
				for (int k = 0; k < 4; k++)
				{
					float w = weights[v][k];
					if (w <= 0)
						continue;
					sum += w * Vector3.Transform(m_at[m_source[v]], move[skeleton == null ? indices[v][k] : skeleton[indices[v][k]]]);
					all += w;
				}
				if (all > 0)
					on[m_source[v]] = sum / all;
			}
			return on;
		}

		int[] Sides() => Sides(m_tags, m_source, m_at.Length);

		/// <summary>The suit on one kit's base body, and what each of its places follows. Read-only once made.</summary>
		sealed class Laid
		{
			readonly Suit m_suit;
			readonly Vector3[] m_on;            // the cloth and the hood on the base body
			readonly float[] m_room;            // the distance each of those keeps to the skin
			readonly int[] m_cloth;             // the cloth's points
			readonly int[] m_hood;
			readonly List<int> m_clothFaces = new List<int>();
			readonly List<int> m_hoodFaces = new List<int>();
			readonly Bond[] m_toSkin;           // by m_cloth
			readonly int[] m_soft;              // points that lie on the cloth and bend with it
			readonly List<int[]> m_hard = new List<int[]>();    // pieces on it that don't
			readonly List<int[]> m_boots = new List<int[]>();
			readonly int[] m_pack;
			readonly int[] m_helmet;
			readonly Dictionary<int, Bond> m_toCloth = new Dictionary<int, Bond>();
			readonly Bond m_chest;

			public Laid(Suit suit, Dictionary<string, object> tags, int[] source, Vector3[] bare, List<int> skin, Matrix[] bareRest)
			{
				m_suit = suit;
				Vector3[] at = suit.m_at;
				Vector3[] on = suit.OnBones(tags, bareRest);
				var least = new float[at.Length];
				var cloth = new HashSet<int>();
				var hood = new HashSet<int>();
				var helmet = new HashSet<int>();
				var pack = new HashSet<int>();
				var boots = new List<int>();
				var over = new List<int>();
				for (int i = 0; i < suit.m_parts.Count; i++)
				{
					string name = suit.m_parts[i].GetMaterialName();
					List<int> faces = suit.m_faces[i];
					if (Cloth.TryGetValue(name, out float room))
					{
						foreach (List<int> piece in Pieces(faces))
						{
							if (Lowest(at, piece) > HelmetBits || (Lowest(at, piece) > 1.5f && name == "Cloth"))
							{
								helmet.UnionWith(piece);
								continue;
							}
							m_clothFaces.AddRange(piece);
							cloth.UnionWith(piece);
							foreach (int p in piece)
								least[p] = room;
						}
					}
					else if (name == Hood)
					{
						m_hoodFaces.AddRange(faces);
						hood.UnionWith(faces);
						foreach (int p in faces)
							least[p] = HoodRoom;
					}
					else if (Array.IndexOf(HelmetParts, name) >= 0)
					{
						helmet.UnionWith(faces);
					}
					else if (Array.IndexOf(BootParts, name) >= 0)
					{
						boots.AddRange(faces);
					}
					else if (name == Pack)
					{
						pack.UnionWith(faces);
					}
					else if (!IsBody(suit.m_parts[i]))
					{
						over.AddRange(faces);
					}
				}
				m_cloth = Sorted(cloth);
				m_hood = Sorted(hood);
				m_helmet = Sorted(helmet);
				m_pack = Sorted(pack);
				for (int side = -1; side <= 1; side += 2)
					m_boots.Add(Sorted(new HashSet<int>(boots.FindAll(p => at[p].X * side > 0))));

				var soft = new HashSet<int>();
				foreach (List<int> piece in Pieces(over))
				{
					var own = new HashSet<int>(piece);
					if (Size(at, own) > Hard)
						soft.UnionWith(own);
					else
						m_hard.Add(Sorted(own));
				}
				m_soft = Sorted(soft);

				// The cloth off the skin of the base body.
				m_room = new float[at.Length];
				Vector3[] both = Both(bare, on);
				Garments.KeepOff(Shift(m_clothFaces, bare.Length), skin, both, p => least[p - bare.Length], ClothReach);
				Array.Copy(both, bare.Length, on, 0, on.Length);
				m_on = on;
				Garments.Heights(Shift(m_clothFaces, bare.Length), skin, both, ClothReach, (p, height) => m_room[p - bare.Length] = Math.Max(height, least[p - bare.Length]));

				int[] side1 = Sides(tags, source, bare.Length);
				int[] own1 = suit.Sides();
				int[] skinPoints = Sorted(new HashSet<int>(skin));
				m_toSkin = new Bond[m_cloth.Length];
				Parallel.For(0, m_cloth.Length, i => m_toSkin[i] = new Bond(on[m_cloth[i]], bare, skinPoints, s => Meet(own1[m_cloth[i]], side1[s])));

				var follow = new List<int>(m_soft);
				foreach (int[] piece in m_hard)
					follow.AddRange(piece);
				follow.AddRange(m_pack);
				var bonds = new Bond[follow.Count];
				Parallel.For(0, bonds.Length, i => bonds[i] = new Bond(at[follow[i]], at, m_cloth, s => Meet(own1[follow[i]], own1[s])));
				for (int i = 0; i < bonds.Length; i++)
					m_toCloth[follow[i]] = bonds[i];
				int chest = Array.IndexOf(suit.m_bones, ChestBone);
				m_chest = chest < 0 ? null : new Bond(suit.m_rest[chest].Translation, at, m_cloth, s => own1[s] == 0);
			}

			public Vector3[] Fit(Vector3[] bare, Vector3[] body, List<int> skin, List<int> head, Matrix helmet, out Matrix pack, out Matrix chest)
			{
				Vector3[] at = m_suit.m_at;
				var to = (Vector3[])at.Clone();
				for (int i = 0; i < m_cloth.Length; i++)
					to[m_cloth[i]] = m_on[m_cloth[i]] + m_toSkin[i].Mean(bare, body);
				foreach (int p in m_cloth)
					to[p] = Vector3.Lerp(to[p], Vector3.Transform(at[p], helmet), Collar(at[p]));

				Vector3[] both = Both(body, to);
				Garments.KeepOff(Shift(m_clothFaces, body.Length), skin, both, p => m_room[p - body.Length], ClothReach);
				Array.Copy(both, body.Length, to, 0, to.Length);

				foreach (int p in m_soft)
					to[p] = at[p] + m_toCloth[p].Mean(at, to);
				foreach (int[] piece in m_hard)
					Whole(piece, at, to, 0.9f, 1.1f);
				pack = Whole(m_pack, at, to, 0.88f, 1.1f);
				chest = Matrix.CreateTranslation(m_chest?.Mean(at, to) ?? Vector3.Zero);
				foreach (int p in m_helmet)
					to[p] = Vector3.Transform(at[p], helmet);

				foreach (int p in m_hood)
					to[p] = Vector3.Transform(at[p], helmet);
				both = Both(body, to);
				Garments.KeepOff(Shift(m_hoodFaces, body.Length), head, both, p => HoodRoom, ClothReach);
				Array.Copy(both, body.Length, to, 0, to.Length);

				foreach (int[] boot in m_boots)
					Shoe(boot, at, to, body, skin);
				return to;
			}

			/// <summary>A boot over the foot on its side: as long as the foot and some room, its sole on the floor.</summary>
			static void Shoe(int[] boot, Vector3[] at, Vector3[] to, Vector3[] body, List<int> skin)
			{
				var shoe = BoundingBox.CreateInvalid();
				foreach (int p in boot)
					shoe.Include(at[p]);
				bool left = shoe.Center.X < 0;
				var foot = BoundingBox.CreateInvalid();
				foreach (int s in skin)
				{
					if (body[s].Y < SoleHeight + 0.05f && body[s].X < 0 == left)
						foot.Include(body[s]);
				}
				float size = MathHelper.Clamp((foot.Size.Z + BootRoom) / shoe.Size.Z, 0.8f, 1.25f);
				var from = new Vector3(shoe.Center.X, shoe.Min.Y, shoe.Center.Z);
				var on = new Vector3(foot.Center.X, 0, foot.Center.Z);
				foreach (int p in boot)
					to[p] = on + (size * (at[p] - from));
			}

			/// <summary>How much of a place goes with the helmet: the collar does, the shoulders don't.</summary>
			static float Collar(Vector3 p) => MathHelper.SmoothStep(0, 1, MathHelper.Clamp((p.Y - CollarLow) / (CollarHigh - CollarLow), 0, 1))
				* MathHelper.SmoothStep(0, 1, MathHelper.Clamp((CollarWide - Math.Abs(p.X)) / 0.06f, 0, 1));

			/// <summary>Moves a hard piece as the cloth under it moves, in one: turned, moved and within limits larger or smaller.</summary>
			Matrix Whole(int[] piece, Vector3[] at, Vector3[] to, float smallest, float largest)
			{
				var goal = new Vector3[piece.Length];
				var share = new float[piece.Length];
				float nearest = float.MaxValue;
				foreach (int p in piece)
					nearest = Math.Min(nearest, m_toCloth[p].Distance);
				for (int i = 0; i < piece.Length; i++)
				{
					Bond b = m_toCloth[piece[i]];
					goal[i] = at[piece[i]] + b.Mean(at, to);
					share[i] = (float)Math.Exp(-(b.Distance - nearest) / 0.03f) + 1e-3f;     // what lies on the cloth says where it goes
				}
				Matrix m = Similar(Array.ConvertAll(piece, p => at[p]), goal, share, smallest, largest);
				foreach (int p in piece)
					to[p] = Vector3.Transform(at[p], m);
				return m;
			}
		}

		/// <summary>The places a place follows, nearest first, and how much each.</summary>
		sealed class Bond
		{
			public readonly float Distance;
			readonly int[] m_to;
			readonly float[] m_share;

			public Bond(Vector3 p, Vector3[] at, int[] places, Func<int, bool> may)
			{
				float best = float.MaxValue;
				foreach (int s in places)
				{
					if ((at[s] - p).LengthSquared() < best && may(s))
						best = (at[s] - p).LengthSquared();
				}
				Distance = (float)Math.Sqrt(best);
				var near = new List<KeyValuePair<float, int>>();
				float reach = Distance + (2 * FieldWidth);
				foreach (int s in places)
				{
					float d = (at[s] - p).LengthSquared();
					if (d <= reach * reach && may(s))
						near.Add(new KeyValuePair<float, int>(d, s));
				}
				near.Sort((a, b) => a.Key.CompareTo(b.Key));

				// spread over the patch, not only the nearest: the skin's points are dense in some places
				int step = Math.Max(1, near.Count / Followed);
				var to = new List<int>();
				var share = new List<float>();
				float sum = 0;
				for (int i = 0; i < near.Count; i += step)
				{
					float w = (float)Math.Exp(-(near[i].Key - best) / (FieldWidth * FieldWidth));
					to.Add(near[i].Value);
					share.Add(w);
					sum += w;
				}
				m_to = to.ToArray();
				m_share = share.ConvertAll(w => w / sum).ToArray();
			}

			/// <summary>How far what it follows moves between two states.</summary>
			public Vector3 Mean(Vector3[] from, Vector3[] to)
			{
				Vector3 sum = Vector3.Zero;
				for (int i = 0; i < m_to.Length; i++)
					sum += m_share[i] * (to[m_to[i]] - from[m_to[i]]);
				return sum;
			}
		}
	}
}

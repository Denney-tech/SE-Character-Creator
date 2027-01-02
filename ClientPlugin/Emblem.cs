using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VRage.FileSystem;
using VRage.Game.Models;
using VRage.Import;
using VRage.Utils;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// The faction's icon on the clothes: a small sheet that lies on whatever cloth is outermost in its place and moves with it. It is
	/// as large on every body. An outfit says by place in which style; what it shows is the faction's of the moment.
	/// </summary>
	public sealed class Emblem
	{
		public const string MaterialPrefix = "CC_Emblem_";
		public const string Round = "round";
		public const string Square = "square";
		public const string Alone = "icon";

		/// <summary>The places. Names are saved with outfits: only add, never rename.</summary>
		public static readonly Place[] Places =
		{
			new Place("chest-left", "Left chest", 0.075f), new Place("chest-right", "Right chest", 0.075f), new Place("back", "Back", 0.2f),
			new Place("sleeve-left", "Left sleeve", 0.07f), new Place("sleeve-right", "Right sleeve", 0.07f),
		};

		/// <summary>The styles, and how they are called.</summary>
		public static readonly KeyValuePair<string, string>[] Styles =
		{
			new KeyValuePair<string, string>(Round, "Round patch"), new KeyValuePair<string, string>(Square, "Square patch"), new KeyValuePair<string, string>(Alone, "Icon alone"),
		};

		const string Version = "1";
		const int Size = 256;               // px of its picture
		const int Cells = 16;               // of the sheet, each way
		const float Lift = 0.0015f;         // m over the cloth
		const float Deep = 0.045f;          // m: cloth further than this under or over the middle isn't the same surface
		const float Reach = 0.3f;           // m from the body's middle line, more than any cloth is
		const float Around = 0.045f;        // m round the sheet over which the cloth goes from its stiffness to its own
		const float Least = 0.8f;           // of the sheet that must have cloth beneath it
		const float ChestHeight = 0.79f;    // from the hips to the neck
		const float BackHeight = 0.67f;
		const float Rim = 0.001f;           // of a face: a line along a seam, as down the middle of a back, must not slip between two
		const float Most = 0.02f;           // m: what rises higher out of the cloth than this isn't covered
		const float ChestSide = 0.46f;      // from the middle to the shoulder's joint
		const float SleeveDown = 0.36f;     // from the shoulder to the elbow

		static readonly HashSet<string> s_unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		readonly string m_icon;
		readonly int m_ground;
		readonly int m_ink;

		Emblem(Place place, string style, string icon, int ground, int ink)
		{
			At = place;
			Style = style;
			m_icon = icon;
			m_ground = ground;
			m_ink = ink;
		}

		public Place At { get; }

		public string Style { get; }

		/// <summary>For the names of caches.</summary>
		public string Stamp => At.Name + "/" + Picture;

		string Picture => Version + "/" + Style + "/" + m_icon.ToLowerInvariant() + "/" + File.GetLastWriteTimeUtc(m_icon).Ticks + "/" + m_ground.ToString("X6", CultureInfo.InvariantCulture) + "/" + m_ink.ToString("X6", CultureInfo.InvariantCulture);

		string Material => MaterialPrefix + At.Name;

		/// <summary>What an outfit's emblems are now; none without a faction, or when its icon can't be read. icon: a file, or one of the game's.</summary>
		public static List<Emblem> For(Outfit outfit, Dye.Colours own)
		{
			var all = new List<Emblem>();
			if (outfit == null || outfit.Emblems.Count == 0 || string.IsNullOrEmpty(own.Icon) || own.Icon.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !own.Faction.HasValue)
				return all;
			string file = Path.IsPathRooted(own.Icon) ? own.Icon : Path.Combine(MyFileSystem.ContentPath, own.Icon);
			if (!IconFile.IsReadable(file))
			{
				if (s_unread.Add(file))
					MyLog.Default?.WriteLine("CharacterCreator: can't read the faction's icon " + file + ", clothes go without it");
				return all;
			}
			foreach (Place p in Places)
			{
				if (outfit.Emblems.TryGetValue(p.Name, out string style) && Styles.Any(s => s.Key == style))
					all.Add(new Emblem(p, style, file, own.Faction.Value, own.Ink));
			}
			return all;
		}

		/// <summary>The textures of these emblems, in folder. Those of one style share them.</summary>
		public static List<Paint.Texture> Plan(IEnumerable<Emblem> emblems, string folder)
		{
			var plan = new List<Paint.Texture>();
			foreach (IGrouping<string, Emblem> same in emblems.GroupBy(e => e.Picture))
			{
				Emblem one = same.First();
				string[] materials = same.Select(e => e.Material).ToArray();
				string path = Path.Combine(folder, "Emblem_" + Kit.Hash(same.Key));
				var made = new Lazy<Paint.Picture[]>(one.Draw);
				plan.Add(new Paint.Texture { Materials = materials, Slot = "ColorMetalTexture", Path = path + "_cm.dds", Make = () => made.Value[0] });
				plan.Add(new Paint.Texture { Materials = materials, Slot = "NormalGlossTexture", Path = path + "_ng.dds", Make = () => made.Value[1] });
				plan.Add(new Paint.Texture { Materials = materials, Slot = "AlphamaskTexture", Path = path + "_alphamask.dds", Make = () => made.Value[2] });
				plan.Add(new Paint.Texture { Materials = materials, Slot = "AddMapsTexture", Path = Path.Combine(folder, "Emblem_" + Version + "_add.dds"), Make = Plain });
			}
			return plan;
		}

		/// <summary>Lays the sheet on a finished model's clothes. Where there is too little cloth it stays out.</summary>
		internal void Add(Dictionary<string, object> tags, List<MyMeshPartInfo> parts)
		{
			if (!Lay(tags, parts, BackHeight) && At.Name == "back")
				Lay(tags, parts, ChestHeight); // what is worn may be too short to have it lower
		}

		/// <summary>The four bones that count most.</summary>
		static void Best(Dictionary<int, float> sum, out Vector4I bone, out Vector4 weight)
		{
			List<KeyValuePair<int, float>> most = sum.OrderByDescending(s => s.Value).Take(4).ToList();
			float all = most.Sum(m => m.Value);
			while (most.Count < 4)
				most.Add(new KeyValuePair<int, float>(most[0].Key, 0));
			bone = new Vector4I(most[0].Key, most[1].Key, most[2].Key, most[3].Key);
			weight = new Vector4(most[0].Value, most[1].Value, most[2].Value, most[3].Value) / all;
		}

		static float Part(Vector4 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : i == 2 ? v.Z : v.W;

		/// <summary>Spans the hollows between folds, as stiff cloth does; never goes beneath what it lies on.</summary>
		static float[] Smooth(float[] height, int side)
		{
			var own = (float[])height.Clone();
			for (int pass = 0; pass < 6; pass++)
			{
				var next = (float[])height.Clone();
				for (int i = 0; i < height.Length; i++)
				{
					if (float.IsNaN(height[i]))
						continue;
					float sum = 0;
					int count = 0;
					int x = i % side, y = i / side;
					Take(x > 0, i - 1);
					Take(x < side - 1, i + 1);
					Take(y > 0, i - side);
					Take(y < side - 1, i + side);
					if (count == 4)
						next[i] = Math.Max(own[i], sum / 4);

					void Take(bool isThere, int o)
					{
						if (!isThere || float.IsNaN(height[o]))
							return;
						sum += height[o];
						count++;
					}
				}
				height = next;
			}
			return height;
		}

		/// <summary>How far out a point is on a square with round corners: 1 at its edge.</summary>
		static float Corner(float x, float y)
		{
			const float Straight = 0.75f;
			float dx = Math.Max(0, Math.Abs(x) - Straight), dy = Math.Max(0, Math.Abs(y) - Straight);
			return Math.Max(Math.Max(Math.Abs(x), Math.Abs(y)), Straight + (float)Math.Sqrt((dx * dx) + (dy * dy)));
		}

		static Paint.Picture Plain()
		{
			var pixels = new uint[16];
			for (int i = 0; i < pixels.Length; i++)
				pixels[i] = 0xFF;                               // nothing shades it, nothing glows, no colour of the suit
			return new Paint.Picture { Width = 4, Height = 4, Pixels = pixels };
		}

		static float Clamp(float v) => Math.Max(0, Math.Min(1, v));

		static uint Byte(float v) => (uint)Math.Max(0, Math.Min(255, v + 0.5f));

		bool Lay(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, float backHeight)
		{
			Find(tags, backHeight, out Vector3 middle, out Vector3 outward, out Vector3 up);
			var at = Array.ConvertAll((HalfVector4[])tags["Vertices"], v => PositionPacker.UnpackPosition(ref v));
			var faces = new List<int>();
			float near = (At.Size * At.Size) + (Reach * Reach);
			foreach (MyMeshPartInfo part in parts)
			{
				if (!part.GetMaterialName().StartsWith(Cloth.MaterialPrefix, StringComparison.Ordinal))
					continue;
				List<int> all = part.m_indices;
				for (int i = 0; i + 2 < all.Count; i += 3)
				{
					if ((at[all[i]] - middle).LengthSquared() < near)
						faces.AddRange(new[] { all[i], all[i + 1], all[i + 2] });
				}
			}

			// first the way the cloth faces there, then the sheet along it
			Vector3 right = Vector3.Cross(up, outward);
			Vector3 way = Vector3.Zero;
			Hit? centre = null;
			for (int k = 0; k < 9; k++)
			{
				Hit? hit = Look(middle + (((k % 3) - 1) * 0.3f * At.Size * right) + (((k / 3) - 1) * 0.3f * At.Size * up) + (outward * Reach), -outward);
				if (hit.HasValue && Vector3.Dot(hit.Value.At - middle, outward) < 0)
					hit = null; // past a bare arm, on the body beside it
				if (k == 4)
					centre = hit;
				if (hit.HasValue)
					way += hit.Value.Normal;
			}
			if (centre == null || way.LengthSquared() < 1e-6f)
				return false;
			outward = Vector3.Normalize(way);
			up = Vector3.Normalize(up - (outward * Vector3.Dot(up, outward)));
			right = Vector3.Cross(up, outward);
			middle = centre.Value.At;

			const int Side = Cells + 1;
			var hits = new Hit?[Side * Side];
			var height = new float[Side * Side];
			int found = 0;
			for (int i = 0; i < hits.Length; i++)
			{
				Vector3 p = Flat(i);
				Hit? hit = Look(p + (outward * Deep), -outward);
				height[i] = float.NaN;
				if (!hit.HasValue || Math.Abs(Vector3.Dot(hit.Value.At - p, outward)) > Deep)
					continue;
				hits[i] = hit;
				height[i] = Vector3.Dot(hit.Value.At - p, outward);
				found++;
			}
			if (found < Least * hits.Length)
				return false;
			height = Smooth(height, Side);
			for (int i = 0; i < faces.Count; i++)
				Clear(i);

			var vertices = new List<HalfVector4>();
			var normals = new List<Byte4>();
			var tangents = new List<Byte4>();
			var binormals = new List<Byte4>();
			var uvs = new List<HalfVector2>();
			var bones = new List<Vector4I>();
			var weights = new List<Vector4>();
			var number = new int[hits.Length];
			int start = at.Length;
			var index = (Vector4I[])tags["BlendIndices"];
			var share = (Vector4[])tags["BlendWeights"];
			Bind(out Vector4I bone, out Vector4 weight);
			Stiffen(bone, weight);
			for (int i = 0; i < hits.Length; i++)
			{
				number[i] = -1;
				if (!hits[i].HasValue)
					continue;
				number[i] = start + vertices.Count;
				Vector3 p = Flat(i) + (outward * (height[i] + Lift));
				vertices.Add(PositionPacker.PackPosition(ref p));
				Vector3 n = Vector3.Normalize(outward - (right * Slope(i, 1)) - (up * Slope(i, Side)));
				Vector3 t = Vector3.Normalize(right - (n * Vector3.Dot(right, n)));
				Vector3 b = Vector3.Cross(n, t);
				normals.Add(VF_Packer.PackNormalB4(ref n));
				tangents.Add(VF_Packer.PackNormalB4(ref t));
				binormals.Add(VF_Packer.PackNormalB4(ref b));
				uvs.Add(new HalfVector2((float)(i % Side) / Cells, 1 - ((float)(i / Side) / Cells)));
				bones.Add(bone);
				weights.Add(weight);
			}
			var sheet = new List<int>();
			for (int y = 0; y < Cells; y++)
			{
				for (int x = 0; x < Cells; x++)
				{
					int a = number[(y * Side) + x], b = number[(y * Side) + x + 1], c = number[((y + 1) * Side) + x], d = number[((y + 1) * Side) + x + 1];
					if (a >= 0 && b >= 0 && c >= 0 && d >= 0)
						sheet.AddRange(new[] { a, c, b, b, c, d });        // clockwise from outside, as the game's faces
				}
			}
			BeardCards.Append(tags, "Vertices", vertices);
			BeardCards.Append(tags, "Normals", normals);
			BeardCards.Append(tags, "Tangents", tangents);
			BeardCards.Append(tags, "Binormals", binormals);
			BeardCards.Append(tags, "TexCoords0", uvs);
			BeardCards.Append(tags, "BlendIndices", bones);
			BeardCards.Append(tags, "BlendWeights", weights);
			var look = new MyMaterialDescriptor(Material) { TechniqueEnum = MyMeshDrawTechnique.ALPHA_MASKED };
			parts.Add(new MyMeshPartInfo { m_MaterialDesc = look, m_MaterialHash = look.MaterialName.GetHashCode(), Technique = look.TechniqueEnum, m_indices = sheet });
			return true;

			Vector3 Flat(int i) => middle + (right * (((float)(i % Side) / Cells) - 0.5f) * At.Size) + (up * (((float)(i / Side) / Cells) - 0.5f) * At.Size);

			// how the sheet rises from point to point: step 1 to the right, Side upwards
			float Slope(int i, int step)
			{
				int place = step == 1 ? i % Side : i / Side;
				int from = place > 0 && !float.IsNaN(height[i - step]) ? i - step : i;
				int to = place < Cells && !float.IsNaN(height[i + step]) ? i + step : i;
				return from == to ? 0 : (height[to] - height[from]) / ((to - from) / step * At.Size / Cells);
			}

			// the first cloth on a line that faces against it
			Hit? Look(Vector3 from, Vector3 along)
			{
				Hit? best = null;
				float first = 2 * Reach;
				for (int i = 0; i < faces.Count; i += 3)
				{
					Vector3 a = at[faces[i]], b = at[faces[i + 1]], c = at[faces[i + 2]];
					Vector3 face = Vector3.Cross(c - a, b - a);
					float against = -Vector3.Dot(face, along);
					if (against <= 0)
						continue;
					float t = Vector3.Dot(from - a, face) / against;
					if (t < 0 || t >= first)
						continue;
					Vector3 p = from + (along * t);
					float all = face.LengthSquared();
					float wa = Vector3.Dot(Vector3.Cross(c - p, b - p), face) / all;
					float wb = Vector3.Dot(Vector3.Cross(a - p, c - p), face) / all;
					if (wa < -Rim || wb < -Rim || wa + wb > 1 + Rim)
						continue;
					first = t;
					best = new Hit { At = p, Normal = Vector3.Normalize(face), Face = i, Weights = new Vector3(wa, wb, 1 - wa - wb) };
				}
				return best;
			}

			// Raises the sheet over a corner of the cloth that stands out between its points.
			void Clear(int corner)
			{
				int f = corner - (corner % 3);
				Vector3 a = at[faces[f]];
				if (Vector3.Dot(Vector3.Cross(at[faces[f + 2]] - a, at[faces[f + 1]] - a), outward) <= 0)
					return;
				Vector3 p = at[faces[corner]] - middle;
				float x = ((Vector3.Dot(p, right) / At.Size) + 0.5f) * Cells, y = ((Vector3.Dot(p, up) / At.Size) + 0.5f) * Cells;
				if (x < 0 || y < 0 || x >= Cells || y >= Cells)
					return;
				int i = ((int)y * Side) + (int)x;
				float fx = x - (int)x, fy = y - (int)y;
				float over = Vector3.Dot(p, outward) - MathHelper.Lerp(MathHelper.Lerp(height[i], height[i + 1], fx), MathHelper.Lerp(height[i + Side], height[i + Side + 1], fx), fy);
				if (!(over > 0) || over > Most) // also where a point is missing: not a number
					return;
				height[i] += over;
				height[i + 1] += over;
				height[i + Side] += over;
				height[i + Side + 1] += over;
			}

			// It moves with the one bone that moves the cloth beneath it the most: an emblem never stretches, and between bones that turn apart it would.
			void Bind(out Vector4I bone, out Vector4 weight)
			{
				var sum = new Dictionary<int, float>();
				foreach (Hit? h in hits)
				{
					if (!h.HasValue)
						continue;
					for (int k = 0; k < 3; k++)
					{
						int v = faces[h.Value.Face + k];
						for (int j = 0; j < 4; j++)
						{
							float w = Part(share[v], j) * (k == 0 ? h.Value.Weights.X : k == 1 ? h.Value.Weights.Y : h.Value.Weights.Z);
							sum.TryGetValue(index[v][j], out float had);
							if (w > 0)
								sum[index[v][j]] = had + w;
						}
					}
				}
				int most = sum.OrderByDescending(s => s.Value).First().Key;
				bone = new Vector4I(most, most, most, most);
				weight = new Vector4(1, 0, 0, 0);
			}

			// What is under a patch gets as stiff as it is: cloth and skin there move with it, or they would come through.
			void Stiffen(Vector4I bone, Vector4 weight)
			{
				var done = new HashSet<int>();
				foreach (MyMeshPartInfo part in parts)
				{
					string name = part.GetMaterialName();
					bool isCloth = name.StartsWith(Cloth.MaterialPrefix, StringComparison.Ordinal);
					if (!isCloth && !name.StartsWith("CC_Body_", StringComparison.Ordinal) && name != BeardCards.SkinMaterial)
						continue;
					foreach (List<int> points in isCloth ? HardParts(part.m_indices) : new List<List<int>>())
					{
						float most = points.Max(Much);
						foreach (int v in points)
						{
							if (done.Add(v) && most > 0)
								Mix(v, most);
						}
					}
					foreach (int v in part.m_indices)
					{
						float much = Much(v);
						if (much > 0 && done.Add(v))
							Mix(v, much);
					}
				}

				// how stiff a point gets: 1 beneath the sheet, 0 away from it
				float Much(int v)
				{
					Vector3 p = at[v] - middle;
					float beside = Math.Max(Math.Abs(Vector3.Dot(p, right)), Math.Abs(Vector3.Dot(p, up))) - (At.Size / 2);
					float much = 1 - MathHelper.Clamp(beside / Around, 0, 1);
					return Math.Abs(Vector3.Dot(p, outward)) > Deep ? 0 : much * much * (3 - (2 * much));
				}

				void Mix(int v, float much)
				{
					var sum = new Dictionary<int, float>();
					for (int j = 0; j < 4; j++)
					{
						sum.TryGetValue(index[v][j], out float own);
						sum[index[v][j]] = own + ((1 - much) * Part(share[v], j));
						sum.TryGetValue(bone[j], out own);
						sum[bone[j]] = own + (much * Part(weight, j));
					}
					Best(sum, out index[v], out share[v]);
				}
			}

			// The hard things of some cloth, as plates and buckles: each moves the same all over, so that no pose bends it, and must go on so.
			List<List<int>> HardParts(List<int> corners)
			{
				var points = new Dictionary<Vector3, int>();
				var there = new Dictionary<int, List<int>>();          // cloth has a point more than once where its picture is cut
				var welded = new List<int>(corners.Count);
				var known = new HashSet<int>();
				foreach (int v in corners)
				{
					if (!points.TryGetValue(at[v], out int one))
					{
						points.Add(at[v], one = v);
						there.Add(v, new List<int>());
					}
					if (known.Add(v))
						there[one].Add(v);
					welded.Add(one);
				}
				return Suit.Pieces(welded).ConvertAll(faces => faces.Distinct().SelectMany(p => there[p]).ToList())
					.FindAll(piece => piece.TrueForAll(v => index[v].Equals(index[piece[0]]) && share[v] == share[piece[0]]));
			}
		}

		/// <summary>Where on the body the place is: a point inside, the way out, and up.</summary>
		void Find(Dictionary<string, object> tags, float backHeight, out Vector3 middle, out Vector3 outward, out Vector3 up)
		{
			var bones = (MyModelBone[])tags["Bones"];
			Matrix[] rest = Suit.Rest(tags);
			Vector3 hips = Joint(Footing.Hips), neck = Joint("SE_RigNeck");
			bool isLeft = At.Name.EndsWith("left", StringComparison.Ordinal);
			Vector3 shoulder = Joint(isLeft ? "SE_RigLUpperarm" : "SE_RigRUpperarm"), elbow = Joint(isLeft ? "SE_RigLForearm1" : "SE_RigRForearm1");
			up = Vector3.Up;
			if (At.Name.StartsWith("sleeve", StringComparison.Ordinal))
			{
				middle = Vector3.Lerp(shoulder, elbow, SleeveDown);
				up = Vector3.Normalize(shoulder - elbow);
				var side = new Vector3(Math.Sign(shoulder.X), 0, 0);
				outward = Vector3.Normalize(side - (up * Vector3.Dot(side, up)));
				return;
			}
			middle = Vector3.Lerp(hips, neck, At.Name == "back" ? backHeight : ChestHeight);
			outward = At.Name == "back" ? Vector3.Backward : Vector3.Forward;
			middle.X = At.Name == "back" ? 0 : ChestSide * shoulder.X;

			Vector3 Joint(string name)
			{
				int i = Array.FindIndex(bones, b => b.Name == name);
				return i >= 0 ? rest[i].Translation : throw new InvalidDataException("the model has no bone " + name);
			}
		}

		/// <summary>The colours, the relief and the outline.</summary>
		Paint.Picture[] Draw()
		{
			byte[] icon = IconFile.Read(m_icon, out int width, out int height);
			bool isAlone = Style == Alone, isRound = Style == Round;
			float scale = isAlone ? 0.94f : isRound ? 0.64f : 0.74f;
			var ink = new float[Size * Size];           // how much of the icon's thread is where
			var cloth = new float[Size * Size];         // how much of the patch
			var rise = new float[Size * Size];
			for (int i = 0; i < ink.Length; i++)
			{
				float x = (((i % Size) + 0.5f) / Size * 2) - 1, y = (((i / Size) + 0.5f) / Size * 2) - 1;
				ink[i] = Sample(((x / scale) + 1) / 2, ((y / scale) + 1) / 2);
				float edge = isRound ? (float)Math.Sqrt((x * x) + (y * y)) : Corner(x, y);     // 1 at the patch's edge
				cloth[i] = isAlone ? ink[i] : Clamp((0.98f - edge) * Size / 2);
				float border = isAlone ? 0 : Clamp((edge - 0.89f) * Size / 2);
				ink[i] = Math.Max(ink[i], border);
				float round = border > 0 ? (float)Math.Sqrt(Math.Max(0, 1 - Math.Pow((edge - 0.935f) / 0.05f, 2))) : 0;
				float stitch = 0.5f + (0.5f * (float)Math.Sin(border > 0 ? (Math.Atan2(y, x) * 110) : ((x * 0.35f) + y) * 190));
				rise[i] = (ink[i] * (1.6f + (0.5f * stitch))) + (2.2f * round) + (0.25f * ((i + (i / Size)) % 4 < 2 ? 1 : 0) * (1 - ink[i]));
			}
			var colour = new uint[ink.Length];
			var relief = new uint[ink.Length];
			var mask = new uint[ink.Length];
			for (int i = 0; i < ink.Length; i++)
			{
				int x = i % Size, y = i / Size;
				float right = rise[(y * Size) + Math.Min(Size - 1, x + 1)] - rise[(y * Size) + Math.Max(0, x - 1)];
				float down = rise[(Math.Min(Size - 1, y + 1) * Size) + x] - rise[(Math.Max(0, y - 1) * Size) + x];
				var n = Vector3.Normalize(new Vector3(-0.35f * right, 0.35f * down, 1));       // green points up the picture
				relief[i] = Byte((n.X + 1) * 127.5f) | (Byte((n.Y + 1) * 127.5f) << 8) | (Byte((n.Z + 1) * 127.5f) << 16) | (Byte(255 * (0.22f + (0.18f * ink[i]))) << 24);
				float light = isAlone ? 1 : 0.94f + (0.03f * rise[i]);
				uint c = 0;
				for (int k = 0; k < 3; k++)
				{
					int shift = 16 - (8 * k);
					float of = isAlone ? 1 : ink[i];
					c |= Byte(light * MathHelper.Lerp((m_ground >> shift) & 255, (m_ink >> shift) & 255, of)) << (8 * k);
				}
				colour[i] = c;                              // alpha 0: no metal
				mask[i] = (Byte(255 * cloth[i]) * 0x10101) | 0xFF000000;
			}
			return new[] { Picture(colour), Picture(relief), Picture(mask) };

			Paint.Picture Picture(uint[] pixels) => new Paint.Picture { Width = Size, Height = Size, Pixels = pixels };

			float Sample(float u, float v)
			{
				float x = (u * width) - 0.5f, y = (v * height) - 0.5f;
				int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
				float fx = x - x0, fy = y - y0;
				return ((Pixel(x0, y0) * (1 - fx) * (1 - fy)) + (Pixel(x0 + 1, y0) * fx * (1 - fy)) + (Pixel(x0, y0 + 1) * (1 - fx) * fy) + (Pixel(x0 + 1, y0 + 1) * fx * fy)) / 255;
			}

			float Pixel(int x, int y) => x < 0 || y < 0 || x >= width || y >= height ? 0 : icon[(y * width) + x];
		}

		struct Hit
		{
			public Vector3 At;
			public Vector3 Normal;
			public int Face;
			public Vector3 Weights;
		}

		/// <summary>Where an emblem can be.</summary>
		public sealed class Place
		{
			public readonly string Name;
			public readonly string Label;
			public readonly float Size;     // m

			public Place(string name, string label, float size)
			{
				Name = name;
				Label = label;
				Size = size;
			}
		}
	}
}

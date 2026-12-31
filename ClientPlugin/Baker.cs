using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BulletXNA.BulletCollision;
using BulletXNA.LinearMath;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// Bakes a character model from a kit and slider values: the template's vertices, bones and dummies plus each
	/// control's shape, weighted by how far its value sits from the base towards one end, and each pair's, weighted by
	/// both. The styles that aren't chosen (see Look) are left out, and long hair is hung on bones of its own (see HairRig). Garments are then kept out of the skin (see Garments).
	/// Normals, tangents and binormals turn with the surface; bounds and the model's ray-test tree are rebuilt. Colour
	/// textures are the painted ones (see Paint); everything else (materials, skin weights, UVs) is the template's. The model is written with the game's own model writer.
	/// </summary>
	public static class Baker
	{
		/// <summary>Bumped whenever a bake's output changes for the same inputs, so older cached models are not reused.</summary>
		public const int BakeVersion = 16;

		const string Bra = "CC_Base_WolgadeFemaleTop01";

		const float CoverReach = 0.05f;     // m: what lies deeper under a piece of clothing is not hidden by it
		const float CoverMargin = 0.04f;    // m from its edges
		const float OpeningMargin = 0.02f;  // m: the same for a foot in a shoe
		const float SeatTop = 0.06f;        // m above the hips' joint: what a body sits on reaches up to here
		const float TuckRoom = 0.003f;      // m between a boot and what is tucked into it
		const float ClothMargin = 0.05f;    // m: the same for clothes beneath: a hem lifts off a waistband when arms go up
		const float LooseMargin = 0.015f;   // m: a dress doesn't show there, and comes through a coat
		const float BaseReach = 0.05f;      // m: the same for underwear, which clothes may lie into, as it is as good as skin
		const float BaseMargin = 0.01f;
		const float WrapMargin = 0.02f;     // m: the same for the skin beneath underwear, which is close to it all over
		const float ChestLow = 0.35f;       // from the hips to the neck: a chest is fullest between here ...
		const float ChestHigh = 0.85f;      // ... and here
		const float BraFront = 0.05f;       // m behind its foremost point: what a top has to cover to be worn without the bra
		const float BraUnder = 0.1f;        // the same lower down, where it is seen from below
		const float StrapsAbove = 0.09f;    // m over its foremost point
		const float BraReach = 0.15f;       // m: loose tops hang that far from it
		const float ShortsEnd = 0.6f;       // of the hips' height: trousers that end above it are open at the legs
		const float SinkMost = 0.006f;      // m the skin beneath clothes goes in, so that it doesn't come out of them where a limb bends ...
		const float SinkOver = 0.03f;       // ... all of it this far from where it can be seen
		const float ShortsMargin = 0.1f;    // m from their edges: how far up a leg can be seen into them
		const float BaseCovered = 0.8f;     // underwear that is covered this far goes whole: only its straps and hems would show

		/// <summary>
		/// A file name for this kit and these values; the same inputs always give the same name. The mod's folder
		/// counts, because the baked model holds full paths to its textures.
		/// </summary>
		public static string CacheName(Kit kit, IDictionary<string, float> values, Footing footing = default, string suit = null, IList<Clothes.Worn> worn = null, IList<Emblem> emblems = null)
		{
			var text = new StringBuilder();
			text.Append(BakeVersion).Append('|').Append(kit.Stamp).Append('|').Append(kit.ModRoot.ToLowerInvariant());
			var names = new List<string>(values.Keys);
			names.Sort(StringComparer.OrdinalIgnoreCase);
			foreach (string n in names)
			{
				if (kit.Find(n) != null)
					text.Append('|').Append(n.ToLowerInvariant()).Append('=').Append(values[n].ToString("R", CultureInfo.InvariantCulture));
			}
			if (!footing.IsBarefoot)
				text.Append("|sole=").Append(footing.Heel.ToString("R", CultureInfo.InvariantCulture)).Append('/').Append(footing.Ball.ToString("R", CultureInfo.InvariantCulture));
			if (suit != null)
				text.Append("|suit=").Append(suit.ToLowerInvariant()).Append('|').Append(new FileInfo(suit).Length).Append('|').Append(File.GetLastWriteTimeUtc(suit).Ticks);
			if (suit == null && worn != null && worn.Count > 0)
			{
				text.Append("|cage=").Append(kit.CageStamp);
				foreach (Clothes.Worn w in worn)
					text.Append("|wear=").Append(w.Stamp);
				foreach (Emblem e in emblems ?? Array.Empty<Emblem>())
					text.Append("|emblem=").Append(e.Stamp);
			}
			return kit.Name + "_" + Kit.Hash(text.ToString()) + ".mwm";
		}

		/// <summary>
		/// Bakes and writes the model to path (through a temporary file, so a reader never sees half of it). textures are
		/// the painted ones its materials get. footing is what the body stands on, suit the model file of the game's suit it wears (null: none), which has soles of its own, worn the clothes, innermost first (see Clothes.On), whose soles
		/// come before footing; under the suit they stay out. emblems lie on the clothes. A portable model names its textures relative to the mod, for a model that
		/// ships in it; any other one by full path.
		/// </summary>
		public static void Bake(Kit kit, IDictionary<string, float> values, string path, IEnumerable<Paint.Texture> textures, bool portable = false, Footing footing = default, string suit = null, IList<Clothes.Worn> worn = null, IList<Emblem> emblems = null)
		{
			var importer = new MyModelImporter();
			importer.ImportData(kit.TemplatePath);
			Dictionary<string, object> tags = importer.GetTagData();
			if (tags == null || !tags.TryGetValue("Vertices", out object v0) || !(v0 is HalfVector4[] vertices))
				throw new InvalidDataException("could not read " + kit.TemplatePath);
			Shapes shapes = kit.Shapes;
			if (vertices.Length != shapes.Source.Length)
				throw new InvalidDataException(kit.TemplatePath + " has " + vertices.Length + " vertices, its shapes " + shapes.Source.Length);

			var parts = (List<MyMeshPartInfo>)tags["MeshParts"];
			Look.Choice hair = suit == null ? kit.Look.Chosen(Look.Hair, values) : null;     // under the suit's hood
			MyMaterialDescriptor plain = parts.Find(p => p.GetMaterialName().StartsWith(HairRig.MaterialPrefix, StringComparison.Ordinal))?.m_MaterialDesc;
			int[] source = Select(tags, parts, kit.Look.Hidden(values), shapes.Source, ref vertices);

			HairMesh mesh = null;           // a hairstyle from outside the template: its points come after the kit's own
			int points = shapes.SourceCount;
			if (hair?.Mesh != null && plain != null)
			{
				mesh = HairMesh.Load(hair.Mesh);
				mesh.Add(tags, parts, hair.Material, plain, points, ref source, ref vertices);
				points += mesh.Points;
			}

			int body = points;              // clothes come after all that is the body's
			var clothes = new List<Dressed>();
			foreach (Clothes.Worn w in suit == null && worn != null ? worn : Array.Empty<Clothes.Worn>())
			{
				var one = new Dressed { Worn = w, Cloth = Cloth.Load(w.Shape.File, w.Piece.Hard, w.Piece.IsSized), First = points };
				one.Cloth.Join(tags, parts, w.Piece.Look(), points, ref source, ref vertices);
				points += one.Cloth.Points;
				clothes.Add(one);
				if (!w.Shape.Sole.IsBarefoot)
					footing = w.Shape.Sole;
			}

			// Weighted sum of every control's end, per source vertex, bone and dummy.
			var delta = new float[points * 3];
			var bones = new Vector3[shapes.Bones.Length];
			var dummies = new Vector3[shapes.Dummies.Length];
			var weight = new float[shapes.Controls.Length];
			var high = new bool[shapes.Controls.Length];
			for (int c = 0; c < weight.Length; c++)
			{
				Shapes.Control control = shapes.Controls[c];
				if (values.TryGetValue(control.Name, out float value))
					high[c] = control.Lean(value, out weight[c]);
			}
			Share(shapes, weight);
			for (int c = 0; c < weight.Length; c++)
				Add(high[c] ? shapes.Controls[c].HighTarget : shapes.Controls[c].LowTarget, weight[c]);
			foreach (Shapes.Pair p in shapes.Pairs)
				Add(p.Corners[(high[p.First] ? 2 : 0) + (high[p.Second] ? 1 : 0)], weight[p.First] * weight[p.Second]);

			mesh?.Follow(delta, shapes.SourceCount);

			void Add(Shapes.Target end, float t)
			{
				if (t <= 0 || end == null)
					return;
				float k = t * shapes.Quant;
				ushort[] index = end.Index;
				short[] moves = end.Moves;
				for (int i = 0; i < index.Length; i++)
				{
					int at = 3 * index[i];
					delta[at] += k * moves[3 * i];
					delta[at + 1] += k * moves[(3 * i) + 1];
					delta[at + 2] += k * moves[(3 * i) + 2];
				}
				for (int i = 0; i < bones.Length; i++)
					bones[i] += t * end.Bones[i];
				for (int i = 0; i < dummies.Length; i++)
					dummies[i] += t * end.Dummies[i];
			}

			// Positions: every split copy of a source vertex takes the first copy's base position, so seams stay shut.
			var basePos = new Vector3[points];
			var seen = new bool[points];
			for (int v = 0; v < vertices.Length; v++)
			{
				int s = source[v];
				if (!seen[s])
				{
					basePos[s] = PositionPacker.UnpackPosition(ref vertices[v]);
					seen[s] = true;
				}
			}
			var newPos = new Vector3[points];
			for (int s = 0; s < newPos.Length; s++)
				newPos[s] = basePos[s] + new Vector3(delta[3 * s], delta[(3 * s) + 1], delta[(3 * s) + 2]);

			var indices = new List<int>();
			foreach (MyMeshPartInfo part in parts)
				indices.AddRange(part.m_indices);
			Garments.PushOut(shapes.Garments, indices, source, basePos, newPos);
			HashSet<int> hidden = clothes.Count > 0 ? PutOn(clothes, kit, kit.Cage.Moves(shapes, delta, weight, high), HeightOf(Footing.Hips, tags, shapes.Bones, bones), HeightOf("SE_RigNeck", tags, shapes.Bones, bones), ArmPoints(tags, source, points), parts, source, basePos, newPos) : null;
			Matrix[] bareRest = suit == null ? null : Suit.Rest(tags);
			MoveBones((MyModelBone[])tags["Bones"], shapes.Bones, bones);
			MoveDummies((Dictionary<string, MyModelDummy>)tags["Dummies"], shapes.Dummies, dummies);
			if (suit != null)
				footing = Suit.Sole;
			footing.Apply(tags, source, newPos, body);
			if (hidden != null)
				source = Strip(hidden, tags, parts, indices, source, ref vertices);     // only now: the footing measures the foot in the shoe
			if (suit != null)
			{
				Suit.Load(suit).Add(kit.Folder + "|" + kit.Stamp, tags, parts, ref source, ref vertices, ref basePos, ref newPos, bareRest);
				var covered = new HashSet<string>(parts.ConvertAll(p => p.GetMaterialName()).FindAll(Suit.Covers));
				source = Select(tags, parts, covered, source, ref vertices);
				indices.Clear();
				foreach (MyMeshPartInfo part in parts)
					indices.AddRange(part.m_indices);
			}

			HairCover cover = Cover(kit.Look, parts, hair, source, newPos, (HalfVector2[])tags["TexCoords0"]);

			// Each source vertex's normal before and after, from the faces round it; the template's own normal frame
			// turns by the rotation between the two.
			Vector3[] n0 = SourceNormals(basePos, indices, source);
			Vector3[] n1 = SourceNormals(newPos, indices, source);
			var normals = (Byte4[])tags["Normals"];
			var tangents = (Byte4[])tags["Tangents"];
			var binormals = (Byte4[])tags["Binormals"];
			var outPos = new HalfVector4[vertices.Length];
			for (int v = 0; v < vertices.Length; v++)
			{
				int s = source[v];
				Vector3 p = newPos[s];
				outPos[v] = PositionPacker.PackPosition(ref p);
				Quaternion turn = Between(n0[s], n1[s]);
				normals[v] = Turn(normals[v], turn);
				tangents[v] = Turn(tangents[v], turn);
				binormals[v] = Turn(binormals[v], turn);
			}
			if (hair != null && hair.Round)
				Round(parts.FindAll(p => p.GetMaterialName() == hair.Material), source, newPos, normals);
			tags["Vertices"] = outPos;
			Look.Hang hang = null;
			if (hair != null)
				kit.Look.Hangs.TryGetValue(hair.Id, out hang);
			HairRig.Add(tags, parts, source, newPos, hair, hang);
			Rig.Mark((Dictionary<string, MyModelDummy>)tags["Dummies"], kit.Look.Base, suit != null);
			Look.Choice beard = kit.Look.Chosen(Look.Beard, values);
			float length = kit.Look.Value(Look.BeardLength, values);

			// the faces' own normals point in: the game's models wind the other way
			Vector3[] outward = Array.ConvertAll(n1, n => -n);
			kit.Look.Grown(beard, length)?.Grow(tags, parts, source, newPos, outward, beard.Id, length);
			BeardCards undercoat = kit.Look.Beneath(hair);
			if (undercoat != null)
			{
				undercoat.Grow(tags, parts, source, newPos, outward, hair.Undercoat, 1, BeardCards.UndercoatMaterial, parts.Find(p => p.GetMaterialName() == hair.Material)?.m_MaterialDesc, cover);
			}
			Look.Choice brows = kit.Look.Chosen(Look.Brows, values);
			if (kit.Look.PlantedBrows(brows))
				kit.Look.Undercoat.Grow(tags, parts, source, newPos, outward, BeardCards.Brows + brows.Id, 1, BeardCards.BrowMaterial, plain);
			foreach (Emblem e in emblems ?? Array.Empty<Emblem>())
				e.Add(tags, parts);
			foreach (MyMeshPartInfo part in parts.FindAll(p => p.GetMaterialName().StartsWith(Cloth.MaterialPrefix, StringComparison.Ordinal)))
				BothSides(part.m_indices);
			Measure(tags, parts);
			Dress(parts, textures);
			RootTextures(parts, kit.ModRoot, portable);

			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string tmp = path + ".tmp";
			MyModelExporter.ExportModelData(tmp, tags);
			if (File.Exists(path))
				File.Delete(path);
			File.Move(tmp, path);
		}

		/// <summary>
		/// Fits the clothes one over the other. Returns the source vertices they hide: skin, underwear and clothes beneath.
		/// A bra goes when a top is worn; under a coat or a vest alone it stays, and they are kept off it. arm tells the arms' source vertices.
		/// Below the hips (their height) loose pieces hide only loose ones: the legs move apart from them.
		/// </summary>
		static HashSet<int> PutOn(List<Dressed> clothes, Kit kit, Vector3[] moves, float hips, float neck, bool[] arm, List<MyMeshPartInfo> parts, int[] source, Vector3[] bare, Vector3[] at, bool braStays = false)
		{
			var skin = new List<int>();
			var underwear = new List<int>();
			var bra = new List<int>();
			var under = new List<int>();           // the outer sides of the clothes so far ...
			var worn = new List<int>();            // ... and all of them
			var none = new List<int>();
			foreach (MyMeshPartInfo part in parts)
			{
				string name = part.GetMaterialName();
				if (name == BeardCards.SkinMaterial || name.StartsWith("CC_Body_", StringComparison.Ordinal))
					skin.AddRange(part.m_indices.ConvertAll(i => source[i]));
			}
			var hidden = new HashSet<int>();
			var wraps = new List<List<int>>();      // each piece of underwear: the template's, or what is chosen in its place ...
			var chosen = new List<List<int>>();     // ... and of those the ones that hide the skin beneath
			foreach (MyMeshPartInfo part in parts)
			{
				string name = part.GetMaterialName();
				if (!name.StartsWith("CC_Base_", StringComparison.Ordinal))
					continue;
				List<int> faces = part.m_indices.ConvertAll(i => source[i]);
				if (clothes.Exists(c => c.Worn.Piece.Takes(name == Bra ? Clothes.UnderwearTop : Clothes.Underwear)))
				{
					hidden.UnionWith(faces);
					continue;
				}
				(name == Bra ? bra : underwear).AddRange(faces);
				if (name != Bra)
					wraps.Add(faces);
			}
			Drape close = clothes.Exists(c => c.Worn.Piece.Takes(Clothes.UnderwearTop)) ? Chest(skin) : null;
			var front = new List<int>();            // of a swimsuit: clothes are kept off it as off a bra
			foreach (Dressed c in clothes)
			{
				if (!c.Worn.Piece.IsUnderwear)
					continue;
				c.Cloth.Fit(kit.Folder + "|" + kit.Stamp, moves, bare, at, c.First, skin, none, none, null, c.Worn.Piece.Takes(Clothes.UnderwearTop) ? close : null, false, false);
				List<int> faces = c.Cloth.Faces(c.First);
				bool isBra = !c.Worn.Piece.Takes(Clothes.Underwear);
				(isBra ? bra : underwear).AddRange(faces);
				if (!isBra)
					wraps.Add(faces);
				if (!isBra && c.Worn.Piece.Takes(Clothes.UnderwearTop))
					front.AddRange(faces);
				if (!c.Worn.Piece.Clear)
					chosen.Add(faces);
			}
			bool topped = clothes.Exists(c => c.Worn.Piece.Takes("Top") && !c.Worn.Piece.Clear);
			topped &= !braStays;
			var cups = new List<int>();             // what of the bra clothes are kept off
			var straps = new List<int>();           // the bra's thin parts, which only show as specks through what is over them
			if (bra.Count > 0)
			{
				float full = at[bra[0]].Y, foremost = float.MaxValue;
				foreach (int s in bra)
				{
					if (at[s].Z < foremost)
					{
						foremost = at[s].Z;
						full = at[s].Y;
					}
				}
				for (int i = 0; i + 2 < bra.Count; i += 3)
				{
					if (at[bra[i]].Y > full + StrapsAbove)
						straps.AddRange(new[] { bra[i], bra[i + 1], bra[i + 2] });
					else if (!topped)
						cups.AddRange(new[] { bra[i], bra[i + 1], bra[i + 2] });
				}
			}
			if (!topped)
				cups.AddRange(front);
			var body = new List<int>(skin);         // what the chest's cloth lies on
			body.AddRange(cups);
			Drape chest = Chest(body);
			var feet = new List<int>();
			for (int i = 0; i + 2 < skin.Count; i += 3)
			{
				if (Math.Max(bare[skin[i]].Y, Math.Max(bare[skin[i + 1]].Y, bare[skin[i + 2]].Y)) < Cloth.Ankle)
					feet.AddRange(new[] { skin[i], skin[i + 1], skin[i + 2] });
			}
			var beneath = new HashSet<int>();       // underwear with a piece over it, edges and all
			var outer = new List<int>(underwear);
			var sunk = new Dictionary<int, float>();        // skin beneath clothes that stays, and how far it goes in
			outer.AddRange(cups);
			foreach (Dressed c in clothes)
			{
				if (c.Worn.Piece.IsUnderwear)
					continue;
				bool shoes = c.Worn.Piece.Takes(Clothes.Boots);
				bool shorts = IsShort(c, hips);
				bool open = c.Worn.Piece.IsLoose || shorts;     // who climbs or sits can be seen in under
				bool plates = c.Worn.Piece.Takes("Armour");       // hard, with room for what is beneath
				bool boots = c.Worn.Piece.Slots.Length == 1 && c.Worn.Piece.Slots[0] == Clothes.Boots;     // not armour that has some
				c.Cloth.Fit(kit.Folder + "|" + kit.Stamp, moves, bare, at, c.First, skin, plates && !c.Worn.Piece.Clear ? none : cups, boots ? none : open ? new List<int>(outer.Concat(under)) : under, c.Worn.Piece.IsLoose ? hips : (float?)null, plates ? null : chest, shoes, c.Worn.Piece.IsFitted);
				List<int> faces = c.Cloth.Faces(c.First);
				if (boots && worn.Count > 0)
					Garments.Tuck(worn, Garments.Outside(faces, skin, at, CoverReach), at, TuckRoom, CoverReach);
				worn.AddRange(faces);
				if (!c.Worn.Piece.Clear)
				{
					hidden.UnionWith(Garments.Against(straps, faces, at, BaseReach, 0));
					if (topped && c.Worn.Piece.Takes("Top") && !HidesFront(bra, faces, Garments.Against(bra, faces, at, BraReach, 0), at))
						return PutOn(clothes, kit, moves, hips, neck, arm, parts, source, bare, at, braStays: true);
					var covered = new HashSet<int>();
					float margin = shorts ? ShortsMargin : CoverMargin;
					foreach (KeyValuePair<int, float> p in Sight.Inside(skin, faces, at, margin))
					{
						if (p.Value >= margin)
							covered.Add(p.Key);
						if (!shoes && !(c.Worn.Piece.IsLoose && at[p.Key].Y < hips + SeatTop))
						{
							sunk.TryGetValue(p.Key, out float deep);
							sunk[p.Key] = Math.Max(deep, SinkMost * Math.Min(1, p.Value / SinkOver));
						}
					}
					if (!shorts)
						covered.UnionWith(Garments.Covered(skin, faces, at, CoverReach, CoverMargin));
					if (shoes)
						covered.UnionWith(Garments.Covered(feet, c.Cloth.Uppers(c.First), at, CoverReach, OpeningMargin, bothSides: true, through: CoverReach));
					covered.UnionWith(Garments.Against(underwear, faces, at, BaseReach, BaseMargin));
					covered.UnionWith(Garments.Against(bra, faces, at, BaseReach, CoverMargin));
					if (!open)
						beneath.UnionWith(Garments.Against(underwear, faces, at, BaseReach, 0));
					foreach (Dressed inner in clothes)
					{
						if (inner.First == c.First)
							break;
						if (inner.Worn.Piece.IsUnderwear)
							continue;
						List<int> cloth = inner.Cloth.Faces(inner.First);
						HashSet<int> gone = Garments.Covered(cloth, faces, at, CoverReach, inner.Worn.Piece.IsLoose ? LooseMargin : ClothMargin, bothSides: true);
						(inner.Worn.Piece.IsLoose ? hidden : covered).UnionWith(gone);      // a dress under a coat goes with it, trousers don't
					}
					if (shorts)
						covered.ExceptWith(underwear);
					if (c.Worn.Piece.IsLoose)
						covered.RemoveWhere(s => at[s].Y < hips + SeatTop);
					hidden.UnionWith(covered);
				}
				under.AddRange(Garments.Outside(faces, skin, at, CoverReach));
			}
			if (topped)
				hidden.UnionWith(bra);
			foreach (List<int> faces in wraps)
			{
				var own = new HashSet<int>(faces);
				int count = 0;
				foreach (int s in own)
					count += beneath.Contains(s) ? 1 : 0;
				if (count > BaseCovered * own.Count)
					hidden.UnionWith(own);
			}
			foreach (List<int> faces in chosen)
			{
				if (!hidden.IsSupersetOf(faces))
					hidden.UnionWith(Garments.Covered(skin, faces, at, CoverReach, WrapMargin));
			}
			Garments.Sink(skin, sunk, at);
			return hidden;

			// the chest of these faces, for cloth to lie over; a man's needs none
			Drape Chest(List<int> of)
			{
				if (kit.Look.Base != Rig.Female)
					return null;
				var trunk = new List<int>();
				for (int i = 0; i + 2 < of.Count; i += 3)
				{
					if (!arm[of[i]] && !arm[of[i + 1]] && !arm[of[i + 2]])
						trunk.AddRange(new[] { of[i], of[i + 1], of[i + 2] });
				}
				return Drape.Over(trunk, at, MathHelper.Lerp(hips, neck, ChestLow), MathHelper.Lerp(hips, neck, ChestHigh));
			}
		}

		/// <summary>Whether a piece is a pair of shorts: trousers that end well above the knee.</summary>
		static bool IsShort(Dressed c, float hips) => c.Worn.Piece.Takes("Bottoms") && !c.Worn.Piece.Takes("Top") && c.Cloth.Lowest > ShortsEnd * hips;

		/// <summary>Whether a top covers the foremost part of a bra and reaches below it.</summary>
		static bool HidesFront(List<int> bra, List<int> top, HashSet<int> covered, Vector3[] at)
		{
			if (bra.Count == 0)
				return true;
			int foremost = bra[0];
			foreach (int s in bra)
				foremost = at[s].Z < at[foremost].Z ? s : foremost;
			Vector3 front = at[foremost];
			var points = new HashSet<int>(top);
			foreach (int s in new HashSet<int>(bra))
			{
				Vector3 p = at[s];
				if (p.Z < front.Z + BraFront && !covered.Contains(s))
					return false;
				if (p.Z >= front.Z + BraUnder || p.Y >= front.Y)
					continue;
				bool below = false;
				foreach (int t in points)
					below |= at[t].Y < p.Y && Math.Abs(at[t].X - p.X) < BraFront && at[t].Z < p.Z + BraFront;
				if (!below)
					return false;
			}
			return true;
		}

		/// <summary>Which source vertices go mostly with an arm.</summary>
		static bool[] ArmPoints(Dictionary<string, object> tags, int[] source, int points)
		{
			var bones = (MyModelBone[])tags["Bones"];
			List<int> skeleton = tags.TryGetValue("Animations", out object a) && a is ModelAnimations m && m.Skeleton.Count > 0 ? m.Skeleton : null;
			var index = (Vector4I[])tags["BlendIndices"];
			var weight = (Vector4[])tags["BlendWeights"];
			var arm = new bool[points];
			for (int v = 0; v < source.Length; v++)
			{
				float share = 0;
				var weights = new[] { weight[v].X, weight[v].Y, weight[v].Z, weight[v].W };
				for (int k = 0; k < 4; k++)
				{
					float w = weights[k];
					if (w > 0 && Cloth.IsArm(bones[skeleton == null ? index[v][k] : skeleton[index[v][k]]].Name))
						share += w;
				}
				arm[source[v]] = share > 0.5f;
			}
			return arm;
		}

		/// <summary>How high a bone's joint is, once these bones have moved by these ways.</summary>
		static float HeightOf(string bone, Dictionary<string, object> tags, string[] names, Vector3[] moves)
		{
			var bones = (MyModelBone[])tags["Bones"];
			int i = Array.FindIndex(bones, b => b.Name == bone);
			int k = Array.IndexOf(names, bone);
			if (i < 0)
				throw new InvalidDataException("the model has no bone " + bone);
			Vector3 moved = k < 0 ? Vector3.Zero : moves[k];
			Matrix parent = bones[i].Parent < 0 ? Matrix.Identity : Suit.Rest(tags)[bones[i].Parent];
			return Vector3.Transform(bones[i].Transform.Translation + moved, parent).Y;
		}

		/// <summary>
		/// Takes the hidden source vertices' faces out of the model. indices become all remaining parts' faces. Returns each remaining
		/// vertex's source vertex.
		/// </summary>
		static int[] Strip(HashSet<int> hidden, Dictionary<string, object> tags, List<MyMeshPartInfo> parts, List<int> indices, int[] source, ref HalfVector4[] vertices)
		{
			foreach (MyMeshPartInfo part in parts)
			{
				List<int> all = part.m_indices;
				var kept = new List<int>(all.Count);
				for (int i = 0; i + 2 < all.Count; i += 3)
				{
					if (!hidden.Contains(source[all[i]]) || !hidden.Contains(source[all[i + 1]]) || !hidden.Contains(source[all[i + 2]]))
						kept.AddRange(new[] { all[i], all[i + 1], all[i + 2] });
				}
				part.m_indices = kept;
			}
			source = Select(tags, parts, new HashSet<string>(parts.FindAll(p => p.m_indices.Count == 0).ConvertAll(p => p.GetMaterialName())), source, ref vertices, always: true);
			indices.Clear();
			foreach (MyMeshPartInfo part in parts)
				indices.AddRange(part.m_indices);
			return source;
		}

		/// <summary>Cloth is seen from inside too, at a hem or a sleeve.</summary>
		static void BothSides(List<int> faces)
		{
			int count = faces.Count;
			for (int i = 0; i + 2 < count; i += 3)
			{
				faces.Add(faces[i]);
				faces.Add(faces[i + 2]);
				faces.Add(faces[i + 1]);
			}
		}

		/// <summary>Works out the model's bounds, counts and triangle tree, once everything is in it.</summary>
		static void Measure(Dictionary<string, object> tags, List<MyMeshPartInfo> parts)
		{
			var vertices = (HalfVector4[])tags["Vertices"];
			var indices = new List<int>();
			foreach (MyMeshPartInfo part in parts)
				indices.AddRange(part.m_indices);
			Vector3[] at = Array.ConvertAll(vertices, v => PositionPacker.UnpackPosition(ref v));
			BoundingBox box = BoundingBox.CreateInvalid();
			foreach (Vector3 p in at)
				box.Include(p);
			Vector3 centre = box.Center;
			float radius = 0;
			foreach (Vector3 p in at)
				radius = Math.Max(radius, Vector3.Distance(p, centre));
			tags["BoundingBox"] = box;
			tags["BoundingSphere"] = new BoundingSphere(centre, radius);
			if (tags.TryGetValue("ModelInfo", out object info) && info is MyModelInfo)
				tags["ModelInfo"] = new MyModelInfo(indices.Count / 3, vertices.Length, box.Size);
			var bvh = new GImpactQuantizedBvh(new Triangles(vertices, indices));
			bvh.BuildSet();
			tags["ModelBvh"] = bvh;
		}

		/// <summary>
		/// Ancestries share a body: more than all of it is scaled down, as Paint does with the skin's.
		/// </summary>
		static void Share(Shapes shapes, float[] weight)
		{
			float sum = 0;
			for (int pass = 0; pass < 2; pass++)
			{
				for (int c = 0; c < weight.Length; c++)
				{
					if (Array.IndexOf(Look.Ancestries, shapes.Controls[c].Name) < 0)
						continue;
					if (pass == 0)
						sum += weight[c];
					else if (sum > 1)
						weight[c] /= sum;
				}
			}
		}

		/// <summary>
		/// Takes the parts with a hidden material out of the model, and the vertices only they used. Returns each
		/// remaining vertex's source vertex. always: also when no part goes, for parts that lost faces.
		/// </summary>
		static int[] Select(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, HashSet<string> hidden, int[] source, ref HalfVector4[] vertices, bool always = false)
		{
			if (parts.RemoveAll(p => hidden.Contains(p.GetMaterialName())) == 0 && !always)
				return source;
			if (tags.TryGetValue("Sections", out object s) && s is List<MyMeshSectionInfo> sections)
			{
				foreach (MyMeshSectionInfo section in sections)
					section.Meshes.RemoveAll(m => hidden.Contains(m.MaterialName));
			}
			var used = new bool[source.Length];
			foreach (MyMeshPartInfo part in parts)
			{
				foreach (int i in part.m_indices)
					used[i] = true;
			}
			var place = new int[source.Length];
			var kept = new List<int>(source.Length);
			for (int i = 0; i < used.Length; i++)
			{
				if (!used[i])
					continue;
				place[i] = kept.Count;
				kept.Add(i);
			}
			foreach (MyMeshPartInfo part in parts)
			{
				for (int i = 0; i < part.m_indices.Count; i++)
					part.m_indices[i] = place[part.m_indices[i]];
			}
			foreach (string tag in new[] { "Vertices", "Normals", "Tangents", "Binormals", "TexCoords0", "TexCoords1", "BlendIndices", "BlendWeights" })
			{
				if (!tags.TryGetValue(tag, out object o) || !(o is Array all) || all.Length != source.Length)
					continue;
				Array some = Array.CreateInstance(all.GetType().GetElementType(), kept.Count);
				for (int i = 0; i < kept.Count; i++)
					some.SetValue(all.GetValue(kept[i]), i);
				tags[tag] = some;
			}
			vertices = (HalfVector4[])tags["Vertices"];
			return kept.ConvertAll(i => source[i]).ToArray();
		}

		/// <summary>
		/// Points normals out from the parts' middle, so hair made of cards at all angles is lit as one round shape.
		/// </summary>
		static void Round(List<MyMeshPartInfo> parts, int[] source, Vector3[] at, Byte4[] normals)
		{
			var box = BoundingBox.CreateInvalid();
			var vertices = new HashSet<int>();
			foreach (MyMeshPartInfo part in parts)
			{
				foreach (int v in part.m_indices)
				{
					if (vertices.Add(v))
						box.Include(at[source[v]]);
				}
			}
			foreach (int v in vertices)
			{
				Vector3 n = at[source[v]] - box.Center;
				if (n.Normalize() > 1e-4f)
					normals[v] = VF_Packer.PackNormalB4(ref n);
			}
		}

		/// <summary>The chosen hairstyle as it lies on the head, which is drawn in under it; null without hair.</summary>
		static HairCover Cover(Look look, List<MyMeshPartInfo> parts, Look.Choice hair, int[] source, Vector3[] at, HalfVector2[] picture)
		{
			if (hair == null || look.Undercoat == null)
				return null;
			var cover = new HairCover(hair.Cover == null ? null : Paint.Load(hair.Cover));
			var head = new List<int>();
			foreach (MyMeshPartInfo part in parts)
			{
				List<int> faces = part.m_indices;
				if (part.GetMaterialName() == BeardCards.SkinMaterial)
					head.AddRange(faces);
				for (int i = 0; part.GetMaterialName() == hair.Material && i + 2 < faces.Count; i += 3)
				{
					int a = faces[i];
					int b = faces[i + 1];
					int c = faces[i + 2];
					cover.Add(at[source[a]], at[source[b]], at[source[c]], picture[a].ToVector2(), picture[b].ToVector2(), picture[c].ToVector2());
				}
			}
			cover.Sink(at, Array.ConvertAll(SourceNormals(at, head, source), n => -n), head, source, look.Undercoat.Ground(1));
			return cover;
		}

		static void Dress(List<MyMeshPartInfo> parts, IEnumerable<Paint.Texture> textures)
		{
			foreach (Paint.Texture t in textures)
			{
				foreach (MyMeshPartInfo part in parts)
				{
					if (part.m_MaterialDesc != null && Array.IndexOf(t.Materials, part.m_MaterialDesc.MaterialName) >= 0)
						part.m_MaterialDesc.Textures[t.Slot] = t.Path;
				}
			}
		}

		static Vector3[] SourceNormals(Vector3[] pos, List<int> indices, int[] source)
		{
			var n = new Vector3[pos.Length];
			for (int i = 0; i + 2 < indices.Count; i += 3)
			{
				int a = source[indices[i]];
				int b = source[indices[i + 1]];
				int c = source[indices[i + 2]];
				Vector3 face = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);    // area-weighted
				n[a] += face;
				n[b] += face;
				n[c] += face;
			}
			for (int i = 0; i < n.Length; i++)
			{
				float l = n[i].Length();
				n[i] = l > 1e-12f ? n[i] / l : Vector3.Zero;
			}
			return n;
		}

		/// <summary>The shortest rotation taking a onto b; none when either is unknown.</summary>
		static Quaternion Between(Vector3 a, Vector3 b)
		{
			if (a == Vector3.Zero || b == Vector3.Zero)
				return Quaternion.Identity;
			float dot = Vector3.Dot(a, b);
			if (dot > 0.999999f)
				return Quaternion.Identity;
			if (dot < -0.999f) // a face flipped over: leave its frame alone
				return Quaternion.Identity;
			Vector3 axis = Vector3.Cross(a, b);
			var q = new Quaternion(axis.X, axis.Y, axis.Z, 1f + dot);
			q.Normalize();
			return q;
		}

		static Byte4 Turn(Byte4 packed, Quaternion q)
		{
			if (q == Quaternion.Identity)
				return packed;
			Vector3 n = Vector3.Transform(VF_Packer.UnpackNormal(ref packed), q);
			n = Vector3.Normalize(n);
			return VF_Packer.PackNormalB4(ref n);
		}

		static void MoveBones(MyModelBone[] modelBones, string[] names, Vector3[] moves)
		{
			var byName = new Dictionary<string, MyModelBone>();
			foreach (MyModelBone b in modelBones)
				byName[b.Name] = b;
			for (int i = 0; i < names.Length; i++)
			{
				if (moves[i] != Vector3.Zero && byName.TryGetValue(names[i], out MyModelBone b))
				{
					Matrix m = b.Transform;
					m.Translation += moves[i];
					b.Transform = m;
				}
			}
		}

		static void MoveDummies(Dictionary<string, MyModelDummy> modelDummies, string[] names, Vector3[] moves)
		{
			for (int i = 0; i < names.Length; i++)
			{
				if (moves[i] != Vector3.Zero && modelDummies.TryGetValue(names[i], out MyModelDummy d))
				{
					Matrix m = d.Matrix;
					m.Translation += moves[i];
					d.Matrix = m;
				}
			}
		}

		/// <summary>
		/// The baked model lives outside its mod, so relative texture paths would resolve against the game's content:
		/// each one found in the mod becomes absolute. In a portable model it is the other way round.
		/// </summary>
		static void RootTextures(List<MyMeshPartInfo> parts, string modRoot, bool portable)
		{
			foreach (MyMeshPartInfo part in parts)
			{
				Dictionary<string, string> textures = part.m_MaterialDesc?.Textures;
				if (textures == null)
					continue;
				foreach (string key in new List<string>(textures.Keys))
				{
					string t = textures[key];
					if (string.IsNullOrEmpty(t))
						continue;
					string root = modRoot.TrimEnd('\\') + "\\";
					if (portable && t.StartsWith(root, StringComparison.OrdinalIgnoreCase))
						textures[key] = t.Substring(root.Length);
					if (portable || Path.IsPathRooted(t))
						continue;
					string full = Path.Combine(modRoot, t);
					if (File.Exists(full))
						textures[key] = full;
				}
			}
		}

		/// <summary>A piece of clothing in the model: its points are source vertices from First on.</summary>
		struct Dressed
		{
			public Clothes.Worn Worn;
			public Cloth Cloth;
			public int First;
		}

		/// <summary>The model's triangles, for the ray-test tree (one primitive per triangle, in the model's order).</summary>
		sealed class Triangles : IPrimitiveManagerBase
		{
			readonly HalfVector4[] m_vertices;
			readonly List<int> m_indices;

			public Triangles(HalfVector4[] vertices, List<int> indices)
			{
				m_vertices = vertices;
				m_indices = indices;
			}

			public void Cleanup()
			{
			}

			public bool IsTrimesh() => true;

			public int GetPrimitiveCount() => m_indices.Count / 3;

			public void GetPrimitiveBox(int prim_index, out AABB primbox)
			{
				IndexedVector3 a = Point(m_indices[3 * prim_index]);
				IndexedVector3 b = Point(m_indices[(3 * prim_index) + 1]);
				IndexedVector3 c = Point(m_indices[(3 * prim_index) + 2]);
				var min = new IndexedVector3(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z)));
				var max = new IndexedVector3(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z)));
				primbox = new AABB(ref min, ref max);
			}

			public void GetPrimitiveTriangle(int prim_index, PrimitiveTriangle triangle)
			{
				triangle.m_vertices[0] = Point(m_indices[3 * prim_index]);
				triangle.m_vertices[1] = Point(m_indices[(3 * prim_index) + 1]);
				triangle.m_vertices[2] = Point(m_indices[(3 * prim_index) + 2]);
			}

			IndexedVector3 Point(int i)
			{
				Vector3 p = PositionPacker.UnpackPosition(ref m_vertices[i]);
				return new IndexedVector3(p.X, p.Y, p.Z);
			}
		}
	}
}

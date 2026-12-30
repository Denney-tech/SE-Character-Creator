using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BulletXNA.BulletCollision;
using BulletXNA.LinearMath;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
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
		public const int BakeVersion = 10;

		/// <summary>
		/// A file name for this kit and these values; the same inputs always give the same name. The mod's folder
		/// counts, because the baked model holds full paths to its textures.
		/// </summary>
		public static string CacheName(Kit kit, IDictionary<string, float> values, Footing footing = default, string suit = null)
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
			return kit.Name + "_" + Kit.Hash(text.ToString()) + ".mwm";
		}

		/// <summary>
		/// Bakes and writes the model to path (through a temporary file, so a reader never sees half of it). textures are
		/// the painted ones its materials get. footing is what the body stands on, suit the model file of the game's suit it wears (null: none), which has soles of its own. A portable model names its textures relative to the mod, for a model that
		/// ships in it; any other one by full path.
		/// </summary>
		public static void Bake(Kit kit, IDictionary<string, float> values, string path, IEnumerable<Paint.Texture> textures, bool portable = false, Footing footing = default, string suit = null)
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
			Matrix[] bareRest = suit == null ? null : Suit.Rest(tags);
			MoveBones((MyModelBone[])tags["Bones"], shapes.Bones, bones);
			MoveDummies((Dictionary<string, MyModelDummy>)tags["Dummies"], shapes.Dummies, dummies);
			if (suit != null)
				footing = Suit.Sole;
			footing.Apply(tags, source, newPos);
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
			Rig.Mark((Dictionary<string, MyModelDummy>)tags["Dummies"], kit.Look.Base);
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
		/// remaining vertex's source vertex.
		/// </summary>
		static int[] Select(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, HashSet<string> hidden, int[] source, ref HalfVector4[] vertices)
		{
			if (parts.RemoveAll(p => hidden.Contains(p.GetMaterialName())) == 0)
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

using System;
using System.Collections.Generic;
using System.IO;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// Hair planted on the skin (written by tools/look.py): facial hair with volume (Beards\cards.bin), and the short hair that
	/// covers the scalp under a hairstyle and the brows (Undercoat\cards.bin). A style is strips of hair planted on the
	/// skin, a ready mesh, or both. Each strip, and each vertex of a mesh, is rooted in a triangle of the skin, so it follows every shape of the face, and grows to the length the
	/// player gives it. They are added to the baked model as one more part. The painted beard stays under them.
	/// </summary>
	public sealed class BeardCards
	{
		public const string Material = HairRig.MaterialPrefix + "Beard";
		public const string UndercoatMaterial = HairRig.MaterialPrefix + "Undercoat";
		public const string BrowMaterial = "CC_Brows_Hair";
		public const int Brows = 100;           // the undercoat's style for a pair of brows is this plus its Id
		public const string SkinMaterial = "CC_Head_Skin";

		const string NeckMaterial = "CC_Body_Neck";
		const string TexCoords = "TexCoords0";
		const int Magic = 0x44424343;       // "CCBD"
		const int Segments = 3;
		const int FlatSegments = 2;         // of a flat strip
		const int FineTiles = 3;            // of the undercoat's, from this one on they are for skin past the natural hairline
		const int Tiles = 4;                // strips in the picture, side by side
		const float HeadRadius = 0.085f;    // m
		const float Sunk = 0.001f;          // m: how deep under the skin a strip starts

		readonly Dictionary<int, Card[]> m_styles = new Dictionary<int, Card[]>();
		readonly Dictionary<int, Mesh> m_meshes = new Dictionary<int, Mesh>();
		Vector3 m_centre;       // of the head: hair is lit as if round it
		Vector4 m_tile;         // where the strips are in the picture: left, top, width, height

		/// <summary>The hair's picture of light and dark.</summary>
		public string Picture { get; set; }

		/// <summary>Which of its pixels are hair.</summary>
		public string Mask { get; set; }

		public static BeardCards Load(string path)
		{
			var beards = new BeardCards();
			using (var r = new BinaryReader(File.OpenRead(path)))
			{
				if (r.ReadInt32() != Magic || r.ReadInt32() != 2)
					throw new InvalidDataException(path + " is no beard file of this version");
				beards.m_centre = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
				beards.m_tile = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
				int styles = r.ReadInt32();
				for (int s = 0; s < styles; s++)
				{
					int id = r.ReadInt32();
					var cards = new Card[r.ReadInt32()];
					for (int i = 0; i < cards.Length; i++)
					{
						cards[i] = new Card
						{
							A = r.ReadInt32(),
							B = r.ReadInt32(),
							C = r.ReadInt32(),
							Tile = r.ReadInt32(),
							U = r.ReadSingle(),
							V = r.ReadSingle(),
							Length = r.ReadSingle(),
							Width = r.ReadSingle(),
							Stand = r.ReadSingle(),
							Roll = r.ReadSingle(),
							Hang = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
							Flat = r.ReadInt32() != 0,
						};
					}
					beards.m_styles.Add(id, cards);
				}
				int meshes = r.ReadInt32();
				for (int s = 0; s < meshes; s++)
				{
					int id = r.ReadInt32();
					var mesh = new Mesh { Vertices = new Bound[r.ReadInt32()], Faces = new int[r.ReadInt32()] };
					for (int i = 0; i < mesh.Vertices.Length; i++)
					{
						mesh.Vertices[i] = new Bound
						{
							A = r.ReadInt32(),
							B = r.ReadInt32(),
							C = r.ReadInt32(),
							U = r.ReadSingle(),
							V = r.ReadSingle(),
							Offset = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
							Normal = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
							Picture = new Vector2(r.ReadSingle(), r.ReadSingle()),
						};
					}
					for (int i = 0; i < mesh.Faces.Length; i++)
						mesh.Faces[i] = r.ReadInt32();
					beards.m_meshes.Add(id, mesh);
				}
			}
			return beards;
		}

		/// <summary>Puts more at the end of one of a model's lists.</summary>
		public static void Append<T>(Dictionary<string, object> tags, string tag, List<T> more)
		{
			var old = (T[])tags[tag];
			var all = new T[old.Length + more.Count];
			old.CopyTo(all, 0);
			more.CopyTo(all, old.Length);
			tags[tag] = all;
		}

		/// <summary>Whether a style has hair of its own at this length (0..1).</summary>
		public bool Grows(int style, float length) => length > 0 && (m_styles.ContainsKey(style) || m_meshes.ContainsKey(style));

		/// <summary>The skin's source vertices a style grows on.</summary>
		public HashSet<int> Ground(int style)
		{
			var ground = new HashSet<int>();
			foreach (Card c in m_styles.TryGetValue(style, out Card[] cards) ? cards : Array.Empty<Card>())
				ground.UnionWith(new[] { c.A, c.B, c.C });
			return ground;
		}

		/// <summary>
		/// Adds the style's hair to a baked model: at and out are the source vertices' places and outward normals, source each
		/// model vertex's. plain is a material to take the plain normal and extra maps of (else the skin's); with a cover, only the strips it
		/// leaves room for grow. The part's colour and alpha textures come with the painted ones.
		/// </summary>
		public void Grow(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, int[] source, Vector3[] at, Vector3[] outward, int style, float length, string material = Material, MyMaterialDescriptor plain = null, HairCover cover = null)
		{
			MyMeshPartInfo skin = parts.Find(p => p.GetMaterialName() == SkinMaterial);
			if (skin == null || !Grows(style, length))
				return;
			var model = new Dictionary<int, int>();     // the skin's source vertices in the model
			foreach (MyMeshPartInfo part in parts.FindAll(p => p == skin || p.GetMaterialName() == NeckMaterial))
			{
				foreach (int v in part.m_indices)
					model[source[v]] = v;
			}

			int first = ((HalfVector4[])tags["Vertices"]).Length;
			var vertices = new List<HalfVector4>();
			var normals = new List<Byte4>();
			var tangents = new List<Byte4>();
			var binormals = new List<Byte4>();
			var uvs = new List<HalfVector2>();
			var bones = new List<Vector4I>();
			var weights = new List<Vector4>();
			var oldBones = (Vector4I[])tags["BlendIndices"];
			var oldWeights = (Vector4[])tags["BlendWeights"];
			var faces = new List<int>();
			if (m_meshes.TryGetValue(style, out Mesh mesh))
			{
				foreach (Bound b in mesh.Vertices)
				{
					float w = 1 - b.U - b.V;
					int near = b.U >= b.V && b.U >= w ? b.A : b.V >= w ? b.B : b.C;
					if (!model.TryGetValue(near, out int root))
						throw new InvalidDataException("the beard is bound to skin the model doesn't have");
					Vector3 q = (at[b.A] * b.U) + (at[b.B] * b.V) + (at[b.C] * w) + (b.Offset * (0.6f + (0.8f * length)));
					Vector3 n = b.Normal;
					Vector3 across = Vector3.Normalize(Vector3.Cross(Vector3.Up, n) + new Vector3(1e-4f, 0, 0));
					Vector3 along = Vector3.Cross(n, across);
					vertices.Add(PositionPacker.PackPosition(ref q));
					normals.Add(VF_Packer.PackNormalB4(ref n));
					tangents.Add(VF_Packer.PackNormalB4(ref across));
					binormals.Add(VF_Packer.PackNormalB4(ref along));
					uvs.Add(new HalfVector2(b.Picture.X, b.Picture.Y));
					bones.Add(oldBones[root]);
					weights.Add(oldWeights[root]);
				}
				for (int i = 0; i < mesh.Faces.Length; i += 3)
					BothSides(first + mesh.Faces[i], first + mesh.Faces[i + 1], first + mesh.Faces[i + 2]);
			}
			foreach (Card c in m_styles.TryGetValue(style, out Card[] cards) ? cards : Array.Empty<Card>())
			{
				float w = 1 - c.U - c.V;
				int near = c.U >= c.V && c.U >= w ? c.A : c.V >= w ? c.B : c.C;
				if (!model.TryGetValue(near, out int root))
					continue;
				Vector3 normal = Vector3.Normalize((outward[c.A] * c.U) + (outward[c.B] * c.V) + (outward[c.C] * w));
				Vector3 hang = c.Hang;
				float into = Vector3.Dot(hang, normal);
				if (into < 0)
					hang -= normal * into;      // along the skin, never into it
				if (!normal.IsValid() || hang.LengthSquared() < 1e-6f)
					continue;
				hang.Normalize();
				Vector3 side = Vector3.Cross(normal, hang);
				if (side.LengthSquared() < 1e-4f)
					side = Vector3.Cross(hang, Vector3.Forward);
				side.Normalize();
				side = Vector3.Normalize((side * (float)Math.Cos(c.Roll)) + (normal * (float)Math.Sin(c.Roll)));

				float grown = 0.004f + (c.Length * length);
				float half = Math.Min(c.Width, 0.002f + (0.8f * grown)) / 2;
				Vector3 p = (at[c.A] * c.U) + (at[c.B] * c.V) + (at[c.C] * w) - (normal * Sunk);
				if (cover?.Leaves(p, p + (hang * grown) - (normal * (grown * grown / (2 * HeadRadius))), normal, natural: c.Tile < FineTiles) == false)
					continue;
				int start = first + vertices.Count;
				Vector3 lit = Vector3.Normalize((normal * 0.5f) + Vector3.Normalize(p - m_centre));
				Byte4 packed = VF_Packer.PackNormalB4(ref lit);
				Vector3 level = Vector3.Normalize(side - (lit * Vector3.Dot(side, lit)));
				Vector3 upright = Vector3.Cross(lit, level);        // as the other hair has it: the other way round it is lit from behind
				Byte4 across = VF_Packer.PackNormalB4(ref level);
				Byte4 along = VF_Packer.PackNormalB4(ref upright);
				int segments = c.Flat ? FlatSegments : Segments;
				for (int k = 0; k <= segments; k++)
				{
					float t = (float)k / segments;
					for (int s = -1; s <= 1; s += 2)
					{
						Vector3 q = p + (side * (s * half * (1 - (0.35f * t))));
						vertices.Add(PositionPacker.PackPosition(ref q));
						normals.Add(packed);
						tangents.Add(across);
						binormals.Add(along);
						uvs.Add(new HalfVector2(m_tile.X + (m_tile.Z * (c.Tile + (s < 0 ? 0.02f : 0.98f)) / Tiles), m_tile.Y + (m_tile.W * (0.01f + (0.98f * t)))));
						bones.Add(oldBones[root]);
						weights.Add(oldWeights[root]);
					}
					if (k < segments)
					{
						int i = start + (2 * k);
						if (!c.Flat)
						{
							BothSides(i, i + 2, i + 1);
							BothSides(i + 1, i + 2, i + 3);
						}
						else
						{
							faces.AddRange(new[] { i, i + 1, i + 2, i + 1, i + 3, i + 2 });     // flat on the head: only seen from outside
						}
						Vector3 way = Vector3.Normalize((normal * (c.Stand * (1 - t))) + (hang * (0.5f + (0.5f * t))));
						if (c.Flat)
							way = Vector3.Normalize(way - (normal * ((t + (0.5f / segments)) * grown / HeadRadius)));
						p += way * (grown / segments);
					}
				}
			}
			if (faces.Count == 0)
				return;

			Append(tags, "Vertices", vertices);
			Append(tags, "Normals", normals);
			Append(tags, "Tangents", tangents);
			Append(tags, "Binormals", binormals);
			Append(tags, TexCoords, uvs);
			Append(tags, "BlendIndices", bones);
			Append(tags, "BlendWeights", weights);

			var look = new MyMaterialDescriptor(material) { TechniqueEnum = MyMeshDrawTechnique.ALPHA_MASKED };
			foreach (KeyValuePair<string, string> t in (plain ?? skin.m_MaterialDesc).Textures)
				look.Textures[t.Key] = t.Value;
			parts.Add(new MyMeshPartInfo { m_MaterialDesc = look, m_MaterialHash = material.GetHashCode(), Technique = MyMeshDrawTechnique.ALPHA_MASKED, m_indices = faces });

			// thin hair, seen from both sides
			void BothSides(int a, int b, int c) => faces.AddRange(new[] { a, b, c, a, c, b });
		}

		struct Bound
		{
			public int A;           // the skin triangle it is bound to, source vertices
			public int B;
			public int C;
			public float U;
			public float V;
			public Vector3 Offset;  // from that place on the skin
			public Vector3 Normal;
			public Vector2 Picture;
		}

		struct Card
		{
			public int A;           // the skin triangle's source vertices
			public int B;
			public int C;
			public int Tile;
			public float U;         // the root's share of A and B
			public float V;
			public float Length;    // m, at the longest
			public float Width;
			public float Stand;     // how much it stands off the skin at the root
			public float Roll;
			public Vector3 Hang;    // where it grows to
			public bool Flat;       // lies on the skin, bent with it, so it is only seen from outside
		}

		sealed class Mesh
		{
			public Bound[] Vertices;
			public int[] Faces;
		}
	}
}

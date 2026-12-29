using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using VRage.Import;
using VRageMath;
using VRageMath.PackedVector;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// A hairstyle that isn't part of a kit's template but comes in a file of its own (written by tools/extras.py), as those
	/// of an add-on do (see AddOns). Each of its points follows the skin round it: it moves by the weighted mean of what a
	/// few places on the skin move, so it needs no shapes of its own.
	/// </summary>
	public sealed class HairMesh
	{
		const int Magic = 0x4D484343;       // "CCHM"
		const string HeadBone = "SE_RigHead";

		Vector3[] m_at;             // the points on the base body
		int m_near;                 // how many places on the skin each follows
		ushort[] m_skin;            // those, source vertices
		float[] m_share;
		int[] m_point;              // each vertex's point
		Vector3[] m_normal;
		Vector3[] m_tangent;
		Vector2[] m_picture;
		int[] m_faces;

		public int Points => m_at.Length;

		public static HairMesh Load(string path)
		{
			using (var r = new BinaryReader(new BufferedStream(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), 1 << 16)))
			{
				if (r.ReadInt32() != Magic || r.ReadInt32() != 1)
					throw new InvalidDataException(path + " is no hair file of this version");
				var m = new HairMesh { m_at = new Vector3[r.ReadInt32()], m_near = r.ReadInt32(), m_point = new int[r.ReadInt32()], m_faces = new int[r.ReadInt32()] };
				for (int i = 0; i < m.m_at.Length; i++)
					m.m_at[i] = Read(r);
				m.m_skin = new ushort[m.m_at.Length * m.m_near];
				for (int i = 0; i < m.m_skin.Length; i++)
					m.m_skin[i] = r.ReadUInt16();
				m.m_share = new float[m.m_skin.Length];
				for (int i = 0; i < m.m_share.Length; i++)
					m.m_share[i] = r.ReadSingle();
				int n = m.m_point.Length;
				m.m_normal = new Vector3[n];
				m.m_tangent = new Vector3[n];
				m.m_picture = new Vector2[n];
				for (int i = 0; i < n; i++)
				{
					m.m_point[i] = r.ReadInt32();
					m.m_normal[i] = Read(r);
					m.m_tangent[i] = Read(r);
					m.m_picture[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
				}
				for (int i = 0; i < m.m_faces.Length; i++)
					m.m_faces[i] = r.ReadInt32();
				return m;
			}
		}

		/// <summary>
		/// Adds the hair to the model in tags, as if it were the template's: its points are source vertices from first on, and
		/// every vertex is held by the head (see HairRig for hair that hangs). other is a hairstyle of the template, whose plain
		/// maps it takes; its colour and alpha textures come with the painted ones.
		/// </summary>
		public void Add(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, string material, MyMaterialDescriptor other, int first, ref int[] source, ref HalfVector4[] vertices)
		{
			int head = Array.FindIndex((MyModelBone[])tags["Bones"], b => b.Name == HeadBone);
			if (head < 0)
				throw new InvalidDataException("the model has no " + HeadBone);
			int n = m_point.Length;
			var at = new List<HalfVector4>(n);
			var normals = new List<Byte4>(n);
			var tangents = new List<Byte4>(n);
			var binormals = new List<Byte4>(n);
			var uvs = new List<HalfVector2>(n);
			var bones = new List<Vector4I>(n);
			var weights = new List<Vector4>(n);
			var points = new List<int>(source);
			for (int i = 0; i < n; i++)
			{
				Vector3 p = m_at[m_point[i]];
				Vector3 along = Vector3.Cross(m_normal[i], m_tangent[i]);
				at.Add(PositionPacker.PackPosition(ref p));
				normals.Add(VF_Packer.PackNormalB4(ref m_normal[i]));
				tangents.Add(VF_Packer.PackNormalB4(ref m_tangent[i]));
				binormals.Add(VF_Packer.PackNormalB4(ref along));
				uvs.Add(new HalfVector2(m_picture[i].X, m_picture[i].Y));
				bones.Add(new Vector4I(head, 0, 0, 0));
				weights.Add(new Vector4(1, 0, 0, 0));
				points.Add(first + m_point[i]);
			}
			int start = vertices.Length;
			var faces = new List<int>(2 * m_faces.Length);
			for (int i = 0; i + 2 < m_faces.Length; i += 3)
			{
				int a = start + m_faces[i];
				int b = start + m_faces[i + 1];
				int c = start + m_faces[i + 2];
				faces.AddRange(new[] { a, b, c, a, c, b });      // thin hair, seen from both sides
			}
			BeardCards.Append(tags, "Vertices", at);
			BeardCards.Append(tags, "Normals", normals);
			BeardCards.Append(tags, "Tangents", tangents);
			BeardCards.Append(tags, "Binormals", binormals);
			BeardCards.Append(tags, "TexCoords0", uvs);
			BeardCards.Append(tags, "BlendIndices", bones);
			BeardCards.Append(tags, "BlendWeights", weights);
			vertices = (HalfVector4[])tags["Vertices"];
			source = points.ToArray();

			var look = new MyMaterialDescriptor(material) { TechniqueEnum = MyMeshDrawTechnique.ALPHA_MASKED };
			foreach (KeyValuePair<string, string> t in other.Textures)
				look.Textures[t.Key] = t.Value;
			parts.Add(new MyMeshPartInfo { m_MaterialDesc = look, m_MaterialHash = material.GetHashCode(), Technique = MyMeshDrawTechnique.ALPHA_MASKED, m_indices = faces });
		}

		/// <summary>Moves the points, from first on in moves (three numbers each), along with the skin's.</summary>
		public void Follow(float[] moves, int first)
		{
			for (int i = 0; i < m_at.Length; i++)
			{
				for (int k = i * m_near; k < (i + 1) * m_near; k++)
				{
					for (int c = 0; c < 3; c++)
						moves[(3 * (first + i)) + c] += m_share[k] * moves[(3 * m_skin[k]) + c];
				}
			}
		}

		static Vector3 Read(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
	}
}

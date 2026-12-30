using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// The points round a kit's body that clothes are tied to and its model doesn't have (Cage.ccs, written by tools/cage.py):
	/// how far each moves at every end and corner the kit's shapes have, in their order.
	/// </summary>
	public sealed class Cage
	{
		public const string FileName = "Cage.ccs";
		/// <summary>One more than the largest of MakeHuman's point numbers.</summary>
		public const int Points = 19158;

		const int FormatVersion = 1;

		ushort[] m_points;
		float m_step;
		ushort[][] m_index;
		short[][] m_moves;

		public static Cage Load(string path)
		{
			using (var r = new BinaryReader(new BufferedStream(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), 1 << 16)))
			{
				if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "CCCG" || r.ReadInt32() != FormatVersion)
					throw new InvalidDataException(path + " is no cage of this version");
				var c = new Cage { m_points = new ushort[r.ReadInt32()] };
				for (int i = 0; i < c.m_points.Length; i++)
				{
					c.m_points[i] = r.ReadUInt16();
					if (c.m_points[i] >= Points)
						throw new InvalidDataException(path + " names a point the body doesn't have");
				}
				c.m_step = r.ReadSingle();
				c.m_index = new ushort[r.ReadInt32()][];
				c.m_moves = new short[c.m_index.Length][];
				for (int e = 0; e < c.m_index.Length; e++)
				{
					if (r.ReadByte() == 0)
						continue;
					int moved = r.ReadInt32();
					byte[] raw = moved < 0 || moved > c.m_points.Length ? Array.Empty<byte>() : r.ReadBytes(8 * moved);
					if (raw.Length != 8 * moved)
						throw new InvalidDataException(path + " ends early");
					c.m_index[e] = new ushort[moved];
					c.m_moves[e] = new short[3 * moved];
					Buffer.BlockCopy(raw, 0, c.m_index[e], 0, 2 * moved);
					Buffer.BlockCopy(raw, 2 * moved, c.m_moves[e], 0, 6 * moved);
					foreach (ushort i in c.m_index[e])
					{
						if (i >= c.m_points.Length)
							throw new InvalidDataException(path + " moves a point it doesn't have");
					}
				}
				return c;
			}
		}

		/// <summary>
		/// How far each of MakeHuman's points moves on a body: the skin's from delta (three numbers per source vertex, which start
		/// with the skin in MakeHuman's order), the others by the weight of each of the shapes' controls and which end it leans to.
		/// </summary>
		public Vector3[] Moves(Shapes shapes, float[] delta, float[] weight, bool[] high)
		{
			if (m_index.Length != (2 * shapes.Controls.Length) + (4 * shapes.Pairs.Length))
				throw new InvalidDataException("the cage was made for other shapes");
			var own = new Vector3[m_points.Length];
			for (int c = 0; c < weight.Length; c++)
				Add(own, (2 * c) + (high[c] ? 1 : 0), weight[c]);
			for (int p = 0; p < shapes.Pairs.Length; p++)
			{
				Shapes.Pair pair = shapes.Pairs[p];
				int corner = (high[pair.First] ? 2 : 0) + (high[pair.Second] ? 1 : 0);
				Add(own, (2 * shapes.Controls.Length) + (4 * p) + corner, weight[pair.First] * weight[pair.Second]);
			}
			var all = new Vector3[Points];
			for (int i = 0; i < all.Length && 3 * i < delta.Length; i++)
				all[i] = new Vector3(delta[3 * i], delta[(3 * i) + 1], delta[(3 * i) + 2]);
			for (int i = 0; i < own.Length; i++)
				all[m_points[i]] = own[i];
			return all;
		}

		void Add(Vector3[] to, int entry, float t)
		{
			ushort[] index = m_index[entry];
			if (t <= 0 || index == null)
				return;
			float k = t * m_step;
			short[] moves = m_moves[entry];
			for (int i = 0; i < index.Length; i++)
				to[index[i]] += k * new Vector3(moves[3 * i], moves[(3 * i) + 1], moves[(3 * i) + 2]);
		}
	}
}

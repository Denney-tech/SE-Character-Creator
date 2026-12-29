using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// A body's shape data (Shapes.ccs, written by tools/kit.py): for each control, how far every vertex, bone and
	/// dummy of its template model moves between the control's base value and each end of its range, and for pairs of
	/// controls that act on each other what both together add to that. The bake mixes these onto the template. Vertices are stored once per source vertex (the
	/// modelling tool's own vertex; the model file splits some of them along seams and hard edges), so every split copy moves alike.
	/// </summary>
	public sealed class Shapes
	{
		public const int FormatVersion = 4;
		static readonly byte[] Magic = Encoding.ASCII.GetBytes("CCSH");

		public int[] Source { get; private set; }

		public int SourceCount { get; private set; }

		public Control[] Controls { get; private set; }

		public Pair[] Pairs { get; private set; }

		public Garment[] Garments { get; private set; }

		public string[] Bones { get; private set; }

		public string[] Dummies { get; private set; }

		/// <summary>Metres per unit of a stored vertex difference.</summary>
		public float Quant { get; private set; }

		/// <summary>Reads a shape file; throws InvalidDataException on anything it doesn't recognise.</summary>
		public static Shapes Load(string path)
		{
			using (var file = File.OpenRead(path))
			using (var gzip = new GZipStream(file, CompressionMode.Decompress))
			using (var r = new BinaryReader(gzip, Encoding.UTF8))
			{
				byte[] magic = r.ReadBytes(4);
				int version = r.ReadInt32();
				if (magic.Length != 4 || magic[0] != Magic[0] || magic[1] != Magic[1] || magic[2] != Magic[2] || magic[3] != Magic[3])
					throw new InvalidDataException(path + " is not a shape file");
				if (version != FormatVersion)
					throw new InvalidDataException(path + " has shape format " + version + ", this plugin reads " + FormatVersion);
				var s = new Shapes();
				int vertices = r.ReadInt32();
				s.SourceCount = r.ReadInt32();
				s.Source = new int[vertices];
				for (int i = 0; i < vertices; i++)
				{
					int k = r.ReadInt32();
					if (k < 0 || k >= s.SourceCount)
						throw new InvalidDataException(path + ": vertex " + i + " has no source");
					s.Source[i] = k;
				}
				s.Quant = r.ReadSingle();
				s.Controls = new Control[r.ReadInt32()];
				for (int c = 0; c < s.Controls.Length; c++)
				{
					s.Controls[c] = new Control
					{
						Name = r.ReadString(),
						Low = r.ReadSingle(),
						Base = r.ReadSingle(),
						High = r.ReadSingle(),
					};
				}
				s.Bones = ReadNames(r);
				s.Dummies = ReadNames(r);
				foreach (Control c in s.Controls)
				{
					c.LowTarget = ReadTarget(r, s);
					c.HighTarget = ReadTarget(r, s);
				}
				s.Pairs = new Pair[r.ReadInt32()];
				for (int p = 0; p < s.Pairs.Length; p++)
				{
					var pair = new Pair { First = r.ReadInt32(), Second = r.ReadInt32() };
					if (pair.First < 0 || pair.First >= s.Controls.Length || pair.Second < 0 || pair.Second >= s.Controls.Length)
						throw new InvalidDataException(path + ": pair " + p + " names no control");
					for (int corner = 0; corner < pair.Corners.Length; corner++)
						pair.Corners[corner] = ReadTarget(r, s);
					s.Pairs[p] = pair;
				}
				s.Garments = new Garment[r.ReadInt32()];
				for (int g = 0; g < s.Garments.Length; g++)
					s.Garments[g] = new Garment { Vertices = ReadSources(r, s, path), Skin = ReadSources(r, s, path) };
				return s;
			}
		}

		public Control Find(string name)
		{
			foreach (Control c in Controls)
			{
				if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
					return c;
			}
			return null;
		}

		static string[] ReadNames(BinaryReader r)
		{
			var names = new string[r.ReadInt32()];
			for (int i = 0; i < names.Length; i++)
				names[i] = r.ReadString();
			return names;
		}

		static int[] ReadSources(BinaryReader r, Shapes s, string path)
		{
			var sources = new int[r.ReadInt32()];
			for (int i = 0; i < sources.Length; i++)
			{
				sources[i] = r.ReadInt32();
				if (sources[i] < 0 || sources[i] >= s.SourceCount)
					throw new InvalidDataException(path + ": a garment names no source vertex");
			}
			return sources;
		}

		/// <summary>One end or corner; null where the file has none (that end is the base).</summary>
		static Target ReadTarget(BinaryReader r, Shapes s)
		{
			if (r.ReadByte() == 0)
				return null;
			int moved = r.ReadInt32();
			byte[] raw = moved < 0 || moved > s.SourceCount ? Array.Empty<byte>() : r.ReadBytes(moved * 8);
			if (raw.Length != moved * 8)
				throw new InvalidDataException("shape file ends early");
			var e = new Target
			{
				Index = new ushort[moved],
				Moves = new short[moved * 3],
				Bones = new Vector3[s.Bones.Length],
				Dummies = new Vector3[s.Dummies.Length],
			};
			Buffer.BlockCopy(raw, 0, e.Index, 0, moved * 2);
			Buffer.BlockCopy(raw, moved * 2, e.Moves, 0, moved * 6);
			foreach (ushort i in e.Index)
			{
				if (i >= s.SourceCount)
					throw new InvalidDataException("a shape moves a vertex the model doesn't have");
			}
			for (int i = 0; i < e.Bones.Length; i++)
				e.Bones[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
			for (int i = 0; i < e.Dummies.Length; i++)
				e.Dummies[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
			return e;
		}

		/// <summary>One slider or macro: its range, its base value, and the shape at each end.</summary>
		public sealed class Control
		{
			public string Name;
			public float Low;
			public float Base;
			public float High;
			public Target LowTarget;
			public Target HighTarget;

			/// <summary>Which end a value leans to (true: the high one) and how far (0 at the base, 1 at that end).</summary>
			public bool Lean(float value, out float t)
			{
				value = Math.Max(Low, Math.Min(High, value));
				if (value >= Base)
				{
					t = High > Base ? (value - Base) / (High - Base) : 0;
					return true;
				}
				t = Base > Low ? (Base - value) / (Base - Low) : 0;
				return false;
			}
		}

		/// <summary>
		/// What two controls (indices into Controls) add when both are away from their base, beyond the sum of the two:
		/// one target per corner (low-low, low-high, high-low, high-high), weighted by the product of the two weights.
		/// </summary>
		public sealed class Pair
		{
			public readonly Target[] Corners = new Target[4];
			public int First;
			public int Second;
		}

		/// <summary>A garment worn on the skin: its source vertices, and the skin triangles round it (three source vertices each).</summary>
		public sealed class Garment
		{
			public int[] Vertices;
			public int[] Skin;
		}

		/// <summary>
		/// The differences from the base at one end of a control or corner of a pair: the source vertices that move and
		/// their xyz (in Quant units), then every bone and dummy (metres, in the parent's frame).
		/// </summary>
		public sealed class Target
		{
			public ushort[] Index;
			public short[] Moves;
			public Vector3[] Bones;
			public Vector3[] Dummies;
		}
	}
}

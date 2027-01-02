using System;
using System.IO;

namespace CharacterCreator
{
	/// <summary>
	/// Reads the shape of a faction's icon from its DDS file. The game's icons are white and get their colour from the faction, so
	/// what counts is how opaque each pixel is. Formats: BC7, BC3 ("DXT5") and plain 32 bits, which cover the game's and what
	/// mods bring.
	/// </summary>
	public static class IconFile
	{
		const int LargestSide = 2048;

		// Which half of a BC7 block of kind 7 a pixel belongs to, a bit per pixel, for each of its 64 patterns; and the pixel of the
		// second half whose number is one bit short. From the format's public specification.
		static readonly ushort[] s_halves =
		{
			0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
			0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
			0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
			0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22,
		};

		static readonly byte[] s_short =
		{
			15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
			15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
		};

		static readonly int[][] s_steps = { null, null, new[] { 0, 21, 43, 64 }, new[] { 0, 9, 18, 27, 37, 46, 55, 64 }, new[] { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 } };

		enum Format
		{
			None,
			Bc7,
			Bc3,
			Plain,
		}

		/// <summary>Whether Read can read a file: it is there, whole, and of a format known here.</summary>
		public static bool IsReadable(string file)
		{
			try
			{
				using (var r = new BinaryReader(File.OpenRead(file)))
				{
					Format format = Head(r, out int width, out int height);
					return format != Format.None && r.BaseStream.Length - r.BaseStream.Position >= Bytes(format, width, height);
				}
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
			{
				return false;
			}
		}

		/// <summary>How opaque each pixel is, rows from the top.</summary>
		public static byte[] Read(string file, out int width, out int height)
		{
			using (var r = new BinaryReader(File.OpenRead(file)))
			{
				Format format = Head(r, out width, out height);
				if (format == Format.None)
					throw new InvalidDataException(file + " is no icon this can read");
				var alpha = new byte[width * height];
				if (format == Format.Plain)
				{
					byte[] pixels = Take(r, Bytes(format, width, height), file);
					for (int i = 0; i < alpha.Length; i++)
						alpha[i] = pixels[(4 * i) + 3];
					return alpha;
				}
				int across = (width + 3) / 4, down = (height + 3) / 4;
				byte[] blocks = Take(r, Bytes(format, width, height), file);
				var block = new byte[16];
				for (int b = 0; b < across * down; b++)
				{
					if (format == Format.Bc7)
						Bc7(blocks, 16 * b, block);
					else
						Bc3(blocks, 16 * b, block);
					for (int i = 0; i < 16; i++)
					{
						int x = (4 * (b % across)) + (i & 3), y = (4 * (b / across)) + (i >> 2);
						if (x < width && y < height)
							alpha[(y * width) + x] = block[i];
					}
				}
				return alpha;
			}
		}

		static int Bytes(Format format, int width, int height) => format == Format.Plain ? 4 * width * height : 16 * ((width + 3) / 4) * ((height + 3) / 4);

		static byte[] Take(BinaryReader r, int count, string file)
		{
			byte[] data = r.ReadBytes(count);
			return data.Length == count ? data : throw new InvalidDataException(file + " is cut short");
		}

		static Format Head(BinaryReader r, out int width, out int height)
		{
			width = height = 0;
			if (r.BaseStream.Length < 128 || r.ReadUInt32() != 0x20534444) // "DDS "
				return Format.None;
			r.ReadBytes(8);
			height = r.ReadInt32();
			width = r.ReadInt32();
			if (width < 4 || height < 4 || width > LargestSide || height > LargestSide)
				return Format.None;
			r.ReadBytes(60);
			uint flags = r.ReadUInt32(), letters = r.ReadUInt32(), bits = r.ReadUInt32();
			r.ReadBytes(12);
			uint alphaMask = r.ReadUInt32();
			r.ReadBytes(20);
			if ((flags & 4) == 0)
				return bits == 32 && alphaMask == 0xFF000000 ? Format.Plain : Format.None;
			if (letters == 0x35545844) // "DXT5"
				return Format.Bc3;
			if (letters != 0x30315844 || r.BaseStream.Length < 148) // "DX10"
				return Format.None;
			uint dxgi = r.ReadUInt32();
			r.ReadBytes(16);
			return dxgi >= 97 && dxgi <= 99 ? Format.Bc7 : dxgi >= 76 && dxgi <= 78 ? Format.Bc3 : dxgi == 28 || dxgi == 29 || dxgi == 87 || dxgi == 91 ? Format.Plain : Format.None;
		}

		static void Bc3(byte[] data, int at, byte[] alpha)
		{
			int a = data[at], b = data[at + 1];
			for (int i = 0; i < 16; i++)
			{
				int code = Bits(data, at, 16 + (3 * i), 3);
				alpha[i] = (byte)(code == 0 ? a : code == 1 ? b : a > b ? (((8 - code) * a) + ((code - 1) * b)) / 7 : code == 6 ? 0 : code == 7 ? 255 : (((6 - code) * a) + ((code - 1) * b)) / 5);
			}
		}

		/// <summary>The alpha of a BC7 block. The kinds 0 to 3 have none: they are opaque.</summary>
		static void Bc7(byte[] data, int at, byte[] alpha)
		{
			int kind = 0;
			while (kind < 8 && (data[at] >> kind & 1) == 0)
				kind++;
			int bit = kind + 1;
			if (kind < 4 || kind > 7)
			{
				for (int i = 0; i < 16; i++)
					alpha[i] = (byte)(kind < 4 ? 255 : 0);
				return;
			}
			int turn = 0, swapped = 0, pattern = 0;
			if (kind == 7)
				pattern = Next(6);
			if (kind < 6)
				turn = Next(2); // the channel that has changed places with the alpha
			if (kind == 4)
				swapped = Next(1);
			int ends = kind == 7 ? 4 : 2;
			int colourBits = kind == 7 || kind == 4 ? 5 : 7, alphaBits = kind == 4 ? 6 : kind == 5 ? 8 : kind == 6 ? 7 : 5;
			var end = new int[4, 4];
			for (int c = 0; c < 4; c++)
			{
				for (int e = 0; e < ends; e++)
					end[e, c] = Next(c < 3 ? colourBits : alphaBits);
			}
			for (int e = 0; e < ends; e++)
			{
				int low = kind > 5 ? Next(1) : 0;
				for (int c = 0; c < 4; c++)
				{
					int have = c < 3 ? colourBits : alphaBits, v = end[e, c];
					if (kind > 5)
					{
						v = (v << 1) | low;
						have++;
					}
					v <<= 8 - have;
					end[e, c] = v | (v >> have);
				}
			}
			int first = kind == 6 ? 4 : 2, second = kind == 4 ? 3 : kind == 5 ? 2 : 0;
			int[] one = Numbers(first, kind == 7), two = second > 0 ? Numbers(second, false) : one;
			bool isColour = turn > 0; // where the alpha is, and which numbers go with it
			int[] mine = second == 0 ? one : (isColour ^ (swapped == 1)) ? one : two;
			int[] steps = s_steps[mine == one ? first : second];
			int channel = isColour ? turn - 1 : 3;
			for (int i = 0; i < 16; i++)
			{
				int half = kind == 7 ? 2 * ((s_halves[pattern] >> i) & 1) : 0;
				int w = steps[mine[i]];
				alpha[i] = (byte)((((64 - w) * end[half, channel]) + (w * end[half + 1, channel]) + 32) >> 6);
			}

			int Next(int count)
			{
				bit += count;
				return Bits(data, at, bit - count, count);
			}

			int[] Numbers(int count, bool halves)
			{
				var n = new int[16];
				for (int i = 0; i < 16; i++)
					n[i] = Next(i == 0 || (halves && i == s_short[pattern]) ? count - 1 : count);
				return n;
			}
		}

		static int Bits(byte[] data, int at, int bit, int count)
		{
			int v = 0;
			for (int i = 0; i < count; i++)
				v |= ((data[at + ((bit + i) >> 3)] >> ((bit + i) & 7)) & 1) << i;
			return v;
		}
	}
}

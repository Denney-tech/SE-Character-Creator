using System;
using System.IO;
using System.Threading.Tasks;

namespace CharacterCreator
{
	/// <summary>
	/// Writes a colour texture as a block-compressed DDS file (BC3, "DXT5") with all its smaller sizes. The alpha
	/// says how metallic the surface is, in the game's colour textures.
	/// </summary>
	public static class Dds
	{
		/// <summary>Pixels are rows from the top, red in the lowest byte and alpha in the highest; width and height are powers of two.</summary>
		public static void Write(string path, uint[] pixels, int width, int height)
		{
			if (width < 4 || height < 4 || (width & (width - 1)) != 0 || (height & (height - 1)) != 0)
				throw new InvalidDataException("a texture of " + width + " x " + height + " can't be written");
			int levels = 1;
			while (Math.Max(width, height) >> levels > 0)
				levels++;
			using (var file = File.Create(path))
			using (var w = new BinaryWriter(file))
			{
				w.Write(0x20534444);                            // "DDS "
				w.Write(124);
				w.Write(0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000); // caps, height, width, format, mip count, linear size
				w.Write(height);
				w.Write(width);
				w.Write(width * height);                        // 16 bytes per block of 16 pixels
				w.Write(0);
				w.Write(levels);
				for (int i = 0; i < 11; i++)
					w.Write(0);
				w.Write(32);
				w.Write(0x4);                                   // the format is the four letters
				w.Write(0x35545844);                            // "DXT5"
				for (int i = 0; i < 5; i++)
					w.Write(0);
				w.Write(0x8 | 0x1000 | 0x400000);               // complex, texture, mip map
				for (int i = 0; i < 4; i++)
					w.Write(0);
				for (int level = 0; level < levels; level++)
				{
					w.Write(Compress(pixels, width, height));
					if (level + 1 < levels)
						pixels = Halve(pixels, ref width, ref height);
				}
			}
		}

		static uint[] Halve(uint[] pixels, ref int width, ref int height)
		{
			int w = width;
			int nw = Math.Max(1, width / 2);
			int nh = Math.Max(1, height / 2);
			int right = width > 1 ? 1 : 0;
			int down = height > 1 ? width : 0;
			var half = new uint[nw * nh];
			Parallel.For(0, nh, y =>
			{
				for (int x = 0; x < nw; x++)
				{
					int i = (y * (down > 0 ? 2 : 1) * w) + (x * (right + 1));
					uint a = pixels[i];
					uint b = pixels[i + right];
					uint c = pixels[i + down];
					uint d = pixels[i + down + right];
					uint odd = (a & 0xFF00FF) + (b & 0xFF00FF) + (c & 0xFF00FF) + (d & 0xFF00FF) + 0x20002;
					uint even = ((a >> 8) & 0xFF00FF) + ((b >> 8) & 0xFF00FF) + ((c >> 8) & 0xFF00FF) + ((d >> 8) & 0xFF00FF) + 0x20002;
					half[(y * nw) + x] = ((odd >> 2) & 0xFF00FF) | (((even >> 2) & 0xFF00FF) << 8);
				}
			});
			width = nw;
			height = nh;
			return half;
		}

		static byte[] Compress(uint[] pixels, int width, int height)
		{
			int across = (width + 3) / 4;
			int rows = (height + 3) / 4;
			var data = new byte[across * rows * 16];
			Parallel.For(0, rows, by =>
			{
				var r = new int[16];
				var g = new int[16];
				var b = new int[16];
				var a = new int[16];
				for (int bx = 0; bx < across; bx++)
				{
					for (int i = 0; i < 16; i++)
					{
						uint c = pixels[(Math.Min((by * 4) + (i >> 2), height - 1) * width) + Math.Min((bx * 4) + (i & 3), width - 1)];
						r[i] = (int)(c & 255);
						g[i] = (int)((c >> 8) & 255);
						b[i] = (int)((c >> 16) & 255);
						a[i] = (int)(c >> 24);
					}
					int at = ((by * across) + bx) * 16;
					Alpha(a, data, at);
					Block(r, g, b, data, at + 8);
				}
			});
			return data;
		}

		/// <summary>The alpha of a block: its highest and lowest, and for each pixel which of eight steps from one to the other it takes.</summary>
		static void Alpha(int[] a, byte[] data, int at)
		{
			int high = 0;
			int low = 255;
			foreach (int v in a)
			{
				high = Math.Max(high, v);
				low = Math.Min(low, v);
			}
			data[at] = (byte)high;
			data[at + 1] = (byte)low;
			if (high == low)
				return;
			ulong bits = 0;
			for (int i = 0; i < 16; i++)
			{
				int step = (((high - a[i]) * 14) + (high - low)) / (2 * (high - low)); // 0: highest, 7: lowest
				ulong code = step == 0 ? 0u : step == 7 ? 1u : (uint)step + 1;
				bits |= code << (3 * i);
			}
			for (int i = 0; i < 6; i++)
				data[at + 2 + i] = (byte)(bits >> (8 * i));
		}

		/// <summary>
		/// One 4 x 4 colour block: two end colours on the line the block's colours spread along, and for each pixel which
		/// of four steps between them it takes.
		/// </summary>
		static void Block(int[] r, int[] g, int[] b, byte[] data, int at)
		{
			float mr = 0;
			float mg = 0;
			float mb = 0;
			for (int i = 0; i < 16; i++)
			{
				mr += r[i];
				mg += g[i];
				mb += b[i];
			}
			mr /= 16;
			mg /= 16;
			mb /= 16;
			float rr = 0;
			float rg = 0;
			float rb = 0;
			float gg = 0;
			float gb = 0;
			float bb = 0;
			for (int i = 0; i < 16; i++)
			{
				float x = r[i] - mr;
				float y = g[i] - mg;
				float z = b[i] - mb;
				rr += x * x;
				rg += x * y;
				rb += x * z;
				gg += y * y;
				gb += y * z;
				bb += z * z;
			}
			// from the channel that varies most, which can't be at right angles to that direction as a fixed start can
			float dr = rr >= gg && rr >= bb ? 1 : 0;
			float dg = dr == 0 && gg >= bb ? 1 : 0;
			float db = 1 - dr - dg;
			// towards the direction of greatest spread
			for (int step = 0; step < 4; step++)
			{
				float x = (rr * dr) + (rg * dg) + (rb * db);
				float y = (rg * dr) + (gg * dg) + (gb * db);
				float z = (rb * dr) + (gb * dg) + (bb * db);
				float l = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
				if (l < 1e-6f)
					break;
				dr = x / l;
				dg = y / l;
				db = z / l;
			}
			float length = (dr * dr) + (dg * dg) + (db * db);
			float low = 0;
			float high = 0;
			for (int i = 0; i < 16; i++)
			{
				float t = (((r[i] - mr) * dr) + ((g[i] - mg) * dg) + ((b[i] - mb) * db)) / length;
				low = Math.Min(low, t);
				high = Math.Max(high, t);
			}
			float inset = (high - low) / 32;
			low += inset;
			high -= inset;
			int c0 = Pack(mr + (high * dr), mg + (high * dg), mb + (high * db));
			int c1 = Pack(mr + (low * dr), mg + (low * dg), mb + (low * db));
			if (c0 < c1)
			{
				int c = c0;
				c0 = c1;
				c1 = c;
			}
			uint bits = 0;
			if (c0 != c1)
			{
				Unpack(c0, out int r0, out int g0, out int b0);
				Unpack(c1, out int r1, out int g1, out int b1);
				int vr = r0 - r1;
				int vg = g0 - g1;
				int vb = b0 - b1;
				float scale = 3f / ((vr * vr) + (vg * vg) + (vb * vb));
				for (int i = 0; i < 16; i++)
				{
					int step = (int)((scale * (((r[i] - r1) * vr) + ((g[i] - g1) * vg) + ((b[i] - b1) * vb))) + 0.5f);
					uint code = step <= 0 ? 1u : step == 1 ? 3u : step == 2 ? 2u : 0u; // 0: first colour, 1: second, 2 and 3 between
					bits |= code << (2 * i);
				}
			}
			data[at] = (byte)c0;
			data[at + 1] = (byte)(c0 >> 8);
			data[at + 2] = (byte)c1;
			data[at + 3] = (byte)(c1 >> 8);
			data[at + 4] = (byte)bits;
			data[at + 5] = (byte)(bits >> 8);
			data[at + 6] = (byte)(bits >> 16);
			data[at + 7] = (byte)(bits >> 24);
		}

		static int Pack(float r, float g, float b) => (Round(r, 31) << 11) | (Round(g, 63) << 5) | Round(b, 31);

		static int Round(float v, int top) => Math.Max(0, Math.Min(top, (int)((v * top / 255f) + 0.5f)));

		static void Unpack(int c, out int r, out int g, out int b)
		{
			r = ((c >> 11) << 3) | (c >> 13);
			g = (((c >> 5) & 63) << 2) | ((c >> 9) & 3);
			b = ((c & 31) << 3) | ((c >> 2) & 7);
		}
	}
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VRage.Render.Image;

namespace CharacterCreator
{
	/// <summary>
	/// Paints a body's colour textures from its kit's pictures and the look values: the skin (ancestry, age, tone, makeup),
	/// the hair and brows in the chosen colour, and the eyes. Each is a DDS file named after what went into it, so a
	/// texture that is there already is right. Colours are mixed in the pictures' own (sRGB) values.
	/// </summary>
	public static class Paint
	{
		/// <summary>Bumped whenever the same inputs give another picture.</summary>
		const int PaintVersion = 4;

		const string AlphaSlot = "AlphamaskTexture";

		/// <summary>The hair on the scalp is a little darker than what lies on it.</summary>
		const float RootShade = -0.15f;
		const float BrowShade = -0.3f;

		static readonly Dictionary<string, Picture> s_pictures = new Dictionary<string, Picture>(StringComparer.OrdinalIgnoreCase);
		static readonly string[] s_hairColour = { "hair-hue", "hair-saturation", "hair-brightness" };
		static readonly string[] s_beard = { "beard-amount", "beard-shade" };
		static readonly string[] s_makeup = { "blush", "shadow", "lips", "nails" };

		/// <summary>The textures a body with these values needs, painted or not, in folder.</summary>
		public static List<Texture> Plan(Kit kit, IDictionary<string, float> values, string folder)
		{
			var plan = new List<Texture>();
			Look look = kit.Look;
			if (look.Skins.Count > 0)
			{
				var names = new List<string> { "freckles", "liner", Look.Beard };
				if (look.Chosen(Look.Brows, values)?.OnSkin != null)
					names.AddRange(new[] { Look.Brows, "brow-shade" });
				if (look.Chosen(Look.Beard, values) != null)
					names.AddRange(s_beard);
				foreach (Shapes.Control c in look.Controls)
				{
					if (c.Name.StartsWith("skin-", StringComparison.Ordinal))
						names.Add(c.Name);
				}
				if (look.Skins.Exists(s => s.Scalp != null) || look.Chosen(Look.Brows, values)?.OnSkin != null || look.Chosen(Look.Beard, values)?.Picture != null)
					names.AddRange(s_hairColour);
				foreach (string m in s_makeup)
				{
					names.Add(m);
					if (look.Value(m, values) > 0) // the colour of makeup that isn't worn changes nothing
						names.AddRange(new[] { m + "-hue", m + "-saturation", m + "-brightness" });
				}
				Add("Skin", names, null, look.SkinMaterials.ToArray(), () => Skin(look, values));
			}
			Look.Choice hair = look.Chosen(Look.Hair, values);
			if (hair?.Picture != null)
				Add("Hair", new List<string>(s_hairColour), hair, new[] { hair.Material }, () => Tinted(hair.Picture, HairColour(look, values, 0)));
			if (hair?.Mask != null)
			{
				Add("HairMask", new List<string>(), hair, new[] { hair.Material }, () => Load(hair.Mask));
				plan[plan.Count - 1].Slot = AlphaSlot;
			}
			BeardCards undercoat = look.Beneath(hair);
			if (undercoat != null)
			{
				var scalp = new[] { BeardCards.UndercoatMaterial };
				Add("Undercoat", new List<string>(s_hairColour), null, scalp, () => Tinted(undercoat.Picture, HairColour(look, values, RootShade)));
				Add("UndercoatMask", new List<string>(), null, scalp, () => Load(undercoat.Mask));
				plan[plan.Count - 1].Slot = AlphaSlot;
			}
			Look.Choice brows = look.Chosen(Look.Brows, values);
			if (look.PlantedBrows(brows))
			{
				var hairs = new[] { BeardCards.BrowMaterial };
				Add("BrowHairs", new List<string>(s_hairColour) { "brow-shade" }, null, hairs, () => Tinted(look.Undercoat.Picture, BrowColour(look, values)));
				Add("UndercoatMask", new List<string>(), null, hairs, () => Load(look.Undercoat.Mask));
				plan[plan.Count - 1].Slot = AlphaSlot;
			}
			else if (brows?.Picture != null)
			{
				Add("Brows", new List<string> { "hair-hue", "hair-saturation", "hair-brightness", "brow-shade" }, brows, new[] { brows.Material }, () => Tinted(brows.Picture, BrowColour(look, values)));
			}
			Look.Choice beard = look.Chosen(Look.Beard, values);
			BeardCards cards = look.Grown(beard, look.Value(Look.BeardLength, values));
			if (cards != null)
			{
				var strips = new[] { BeardCards.Material };
				Add("Beard", new List<string>(s_hairColour) { "beard-shade" }, beard, strips, () => Tinted(cards.Picture, HairColour(look, values, look.Value("beard-shade", values))));
				Add("BeardMask", new List<string>(), beard, strips, () => Load(cards.Mask));
				plan[plan.Count - 1].Slot = AlphaSlot;
			}
			Look.Choice eyes = look.Chosen(Look.Eyes, values);
			if (eyes?.Picture != null)
				Add("Eyes", new List<string>(), eyes, new[] { eyes.Material }, () => Load(eyes.Picture));
			return plan;

			void Add(string kind, List<string> controls, Look.Choice choice, string[] materials, Func<Picture> paint)
			{
				var text = new StringBuilder();
				text.Append(PaintVersion).Append('|').Append(kit.Stamp).Append('|').Append(kind).Append('|').Append(choice?.Id ?? 0);
				foreach (string c in controls)
					text.Append('|').Append(c).Append('=').Append(look.Value(c, values).ToString("R", CultureInfo.InvariantCulture));
				plan.Add(new Texture { Materials = materials, Path = Path.Combine(folder, kind + "_" + Kit.Hash(text.ToString()) + ".dds"), Make = paint });
			}
		}

		/// <summary>Writes a planned texture unless it is there.</summary>
		public static void Make(Texture t)
		{
			if (File.Exists(t.Path))
				return;
			Picture p = t.Make();
			Directory.CreateDirectory(Path.GetDirectoryName(t.Path));
			string tmp = t.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			Dds.Write(tmp, p.Pixels, p.Width, p.Height);
			try
			{
				File.Move(tmp, t.Path);
			}
			catch (IOException) when (File.Exists(t.Path))
			{
				File.Delete(tmp); // another copy of the game painted the same meanwhile
			}
		}

		/// <summary>A picture file, kept until Forget; its alpha is 0 unless asked for.</summary>
		public static Picture Load(string file, bool alpha = false)
		{
			lock (s_pictures)
			{
				string key = alpha ? file + "|alpha" : file;
				if (s_pictures.TryGetValue(key, out Picture p))
					return p;
				IMyImage image = MyImage.Load(file, oneChannel: false);
				p = new Picture { Width = image.Size.X, Height = image.Size.Y };
				if (image.Data is uint[] colour)
				{
					p.Pixels = colour;
					for (int i = 0; i < colour.Length && !alpha; i++)
						colour[i] &= 0xFFFFFF;
				}
				else if (image.Data is byte[] grey)
				{
					p.Pixels = Array.ConvertAll(grey, v => (uint)v * 0x10101u);
				}
				else
				{
					throw new InvalidDataException("can't read the picture " + file);
				}
				s_pictures.Add(key, p);
				return p;
			}
		}

		/// <summary>Drops the pictures kept from the last paintings (some 16 MB each).</summary>
		public static void Forget()
		{
			lock (s_pictures)
				s_pictures.Clear();
		}

		/// <summary>Red, green and blue (0..1) of a hue (degrees), saturation and brightness (0..1).</summary>
		public static void Rgb(float hue, float saturation, float brightness, out float r, out float g, out float b)
		{
			r = Part(5);
			g = Part(3);
			b = Part(1);

			float Part(int n)
			{
				float k = (n + (hue / 60f)) % 6f;
				return brightness - (brightness * saturation * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))));
			}
		}

		/// <summary>The same the other way round, from 0xRRGGBB.</summary>
		public static void Hsb(int rgb, out float hue, out float saturation, out float brightness)
		{
			float r = ((rgb >> 16) & 255) / 255f;
			float g = ((rgb >> 8) & 255) / 255f;
			float b = (rgb & 255) / 255f;
			brightness = Math.Max(r, Math.Max(g, b));
			float spread = brightness - Math.Min(r, Math.Min(g, b));
			saturation = brightness > 0 ? spread / brightness : 0;
			hue = spread <= 0 ? 0 : brightness == r ? 60 * ((((g - b) / spread) + 6) % 6) : brightness == g ? 60 * (((b - r) / spread) + 2) : 60 * (((r - g) / spread) + 4);
		}

		/// <summary>The share of each ancestry: what the controls give, the rest evenly; more than all of it is scaled down.</summary>
		public static float[] Shares(float african, float asian, float caucasian)
		{
			float sum = african + asian + caucasian;
			float scale = sum > 1 ? 1 / sum : 1;
			float rest = Math.Max(0, 1 - sum) / 3;
			return new[] { (african * scale) + rest, (asian * scale) + rest, (caucasian * scale) + rest };
		}

		/// <summary>The colour a colour slider stands for, with the others of its kind as they are; null: it is no colour slider.</summary>
		public static float[] ColourOf(Look look, IDictionary<string, float> values, string control)
		{
			if (control == "brow-shade")
				return BrowColour(look, values);
			if (control == "beard-shade")
				return HairColour(look, values, look.Value("beard-shade", values));
			int dash = control.LastIndexOf('-');
			if (dash < 0 || !(control.EndsWith("-hue", StringComparison.Ordinal) || control.EndsWith("-saturation", StringComparison.Ordinal) || control.EndsWith("-brightness", StringComparison.Ordinal)))
				return null;
			string kind = control.Substring(0, dash);
			Rgb(look.Value(kind + "-hue", values), look.Value(kind + "-saturation", values), look.Value(kind + "-brightness", values), out float r, out float g, out float b);
			return new[] { r, g, b };
		}

		static float[] HairColour(Look look, IDictionary<string, float> values, float shade)
		{
			Rgb(look.Value("hair-hue", values), look.Value("hair-saturation", values), look.Value("hair-brightness", values), out float r, out float g, out float b);
			var c = new[] { r, g, b };
			for (int i = 0; i < 3; i++)
				c[i] = shade < 0 ? c[i] * (1 + (0.8f * shade)) : c[i] + (0.6f * shade * (1 - c[i]));
			return c;
		}

		/// <summary>Brows are a little darker than the hair, unless the slider says otherwise.</summary>
		static float[] BrowColour(Look look, IDictionary<string, float> values) => HairColour(look, values, Math.Max(-1, look.Value("brow-shade", values) + BrowShade));

		/// <summary>A picture of light and dark (half grey: the colour as it is) in a colour.</summary>
		static Picture Tinted(string file, float[] colour)
		{
			Picture detail = Load(file);
			var p = new Picture { Width = detail.Width, Height = detail.Height, Pixels = new uint[detail.Pixels.Length] };
			var table = new uint[256];
			for (int i = 0; i < 256; i++)
			{
				float k = 510f * (i / 255f);
				table[i] = Pack(k * colour[0], k * colour[1], k * colour[2]);
			}
			for (int i = 0; i < p.Pixels.Length; i++)
				p.Pixels[i] = table[detail.Pixels[i] & 255];
			return p;
		}

		static Picture Skin(Look look, IDictionary<string, float> values)
		{
			float[] shares = Shares(look.Value("skin-african", values), look.Value("skin-asian", values), look.Value("skin-caucasian", values));
			float age = look.Value("skin-age", values);
			var parts = new List<KeyValuePair<Picture, float>>();
			var scalps = new List<KeyValuePair<Picture, float>>();
			var bare = new float[3];
			for (int a = 0; a < shares.Length; a++)
			{
				if (shares[a] <= 0.004f)
					continue;
				Look.Skin before = null;
				Look.Skin after = null;
				foreach (Look.Skin s in look.Skins)
				{
					if (s.Ancestry != a)
						continue;
					if (s.Age <= age && (before == null || s.Age > before.Age))
						before = s;
					if (s.Age >= age && (after == null || s.Age < after.Age))
						after = s;
				}
				before = before ?? after;
				after = after ?? before;
				if (before == null)
					continue;
				float t = after.Age > before.Age ? (age - before.Age) / (after.Age - before.Age) : 0;
				if (t < 1)
					Blend(before, shares[a] * (1 - t));
				if (t > 0)
					Blend(after, shares[a] * t);
			}
			if (parts.Count == 0)
				throw new InvalidDataException("the kit has no skin for this ancestry");
			float total = 0;
			foreach (KeyValuePair<Picture, float> p in parts)
				total += p.Value;

			// Tone bends the curve, so neither white nor black clips; warmth moves red against blue.
			float bend = (float)Math.Pow(2, 0.9f * look.Value("skin-tone", values));
			float warmth = 0.08f * look.Value("skin-warmth", values);
			var curves = new[] { new float[256], new float[256], new float[256] };
			for (int i = 0; i < 256; i++)
			{
				float v = 255 * (float)Math.Pow(i / 255f, bend);
				curves[0][i] = v * (1 + warmth);
				curves[1][i] = v;
				curves[2][i] = v * (1 - (1.6f * warmth));
			}

			float[] hair = HairColour(look, values, 0);
			for (int c = 0; c < 3; c++)
				bare[c] = curves[c][(int)(bare[c] / total)];
			var layers = new List<Layer>();
			foreach (string m in new[] { "freckles", "blush", "shadow", "liner", "lips", "nails" })
			{
				float amount = look.Value(m, values);
				string mask = look.Mask(m);
				if (amount <= 0 || mask == null)
					continue;
				var layer = new Layer { Mask = Load(mask), Amount = amount };
				if (m == "liner")
					layer.Flat = 14;
				else if (m == "freckles")
					layer.Darken = new[] { 0.72f, 0.55f, 0.45f };
				else
					Rgb(look.Value(m + "-hue", values), look.Value(m + "-saturation", values), look.Value(m + "-brightness", values), out layer.R, out layer.G, out layer.B);
				layers.Add(layer);
			}

			Look.Choice brows = look.Chosen(Look.Brows, values);
			if (brows?.OnSkin != null)
			{
				float[] c = BrowColour(look, values);
				layers.Add(new Layer { Mask = Load(brows.OnSkin), Amount = 1, R = c[0], G = c[1], B = c[2] });
			}
			Look.Choice beard = look.Chosen(Look.Beard, values);
			if (beard?.Picture != null)
			{
				float[] c = HairColour(look, values, look.Value("beard-shade", values));
				layers.Add(new Layer { Mask = Load(beard.Picture), Amount = look.Value("beard-amount", values), R = c[0], G = c[1], B = c[2] });
			}

			Picture first = parts[0].Key;
			foreach (KeyValuePair<Picture, float> p in parts)
				SameSize(first, p.Key);
			foreach (KeyValuePair<Picture, float> s in scalps)
				SameSize(first, s.Key);
			foreach (Layer l in layers)
				SameSize(first, l.Mask);
			int width = first.Width;
			var result = new Picture { Width = width, Height = first.Height, Pixels = new uint[first.Pixels.Length] };
			Mix(0, first.Height, null);
			foreach (Layer l in layers)
				l.Measure(result);
			if (layers.Count > 0)
				Mix(0, first.Height, layers);
			return result;

			void Blend(Look.Skin skin, float share)
			{
				parts.Add(new KeyValuePair<Picture, float>(Load(skin.Picture), share));
				if (skin.Scalp != null)
					scalps.Add(new KeyValuePair<Picture, float>(Load(skin.Scalp), share));
				for (int c = 0; c < 3; c++)
					bare[c] += share * ((skin.Bare >> (8 * c)) & 255);
			}

			void Mix(int from, int to, List<Layer> over)
			{
				Parallel.For(from, to, y =>
				{
					for (int i = y * width; i < (y + 1) * width; i++)
					{
						if (over != null)
						{
							Cover(result.Pixels, i, over);
							continue;
						}
						float r = 0;
						float g = 0;
						float b = 0;
						for (int k = 0; k < parts.Count; k++)
						{
							uint c = parts[k].Key.Pixels[i];
							float w = parts[k].Value;
							r += w * (c & 255);
							g += w * ((c >> 8) & 255);
							b += w * ((c >> 16) & 255);
						}
						float stubble = 0; // how much of the pixel is hair; the rest is the bare skin under it
						for (int k = 0; k < scalps.Count; k++)
							stubble += scalps[k].Value * (scalps[k].Key.Pixels[i] & 255);
						stubble /= 255 * total;
						float fresh = Math.Min(1, 5 * stubble); // where there is hardly any, the pixel stays as painted
						result.Pixels[i] = Pack(
							Shade(0, r),
							Shade(1, g),
							Shade(2, b));

						float Shade(int c, float v) =>
							((1 - fresh) * curves[c][(int)(v / total)]) + (fresh * (((1 - stubble) * bare[c]) + (stubble * 255 * hair[c])));
					}
				});
			}
		}

		static void Cover(uint[] pixels, int i, List<Layer> layers)
		{
			uint c = pixels[i];
			float r = c & 255;
			float g = (c >> 8) & 255;
			float b = (c >> 16) & 255;
			bool changed = false;
			foreach (Layer l in layers)
			{
				uint mask = l.Mask.Pixels[i] & 255;
				if (mask == 0)
					continue;
				float t = l.Amount * mask / 255f;
				changed = true;
				if (l.Darken != null)
				{
					r *= 1 - (t * (1 - l.Darken[0]));
					g *= 1 - (t * (1 - l.Darken[1]));
					b *= 1 - (t * (1 - l.Darken[2]));
				}
				else if (l.Flat > 0)
				{
					r += t * (l.Flat - r);
					g += t * (l.Flat - g);
					b += t * (l.Flat - b);
				}
				else
				{
					// the colour, lit as the skin under it is lit against the makeup's average
					float k = 255 * Math.Max(0.5f, Math.Min(1.5f, Light(r, g, b) / l.Average));
					r += t * ((k * l.R) - r);
					g += t * ((k * l.G) - g);
					b += t * ((k * l.B) - b);
				}
			}
			if (changed)
				pixels[i] = Pack(r, g, b);
		}

		static float Light(float r, float g, float b) => (0.3f * r) + (0.59f * g) + (0.11f * b);

		/// <summary>Opaque in the picture's own order (red lowest), alpha 0: the alpha of a colour texture is metal.</summary>
		static uint Pack(float r, float g, float b) => Byte(r) | (Byte(g) << 8) | (Byte(b) << 16);

		static uint Byte(float v) => v <= 0 ? 0u : v >= 255 ? 255u : (uint)(v + 0.5f);

		static void SameSize(Picture a, Picture b)
		{
			if (a.Width != b.Width || a.Height != b.Height)
				throw new InvalidDataException("the kit's skins and masks are not all the same size");
		}

		/// <summary>One texture file: the materials that show it, where it is, and how it is painted.</summary>
		public sealed class Texture
		{
			public string[] Materials;
			public string Slot = "ColorMetalTexture";
			public string Path;
			public Func<Picture> Make;
		}

		/// <summary>Pixels in rows from the top, red in the lowest byte.</summary>
		public sealed class Picture
		{
			public int Width;
			public int Height;
			public uint[] Pixels;
		}

		sealed class Layer
		{
			public Picture Mask;
			public float Amount;
			public float R;
			public float G;
			public float B;
			public float Flat;
			public float[] Darken;
			public float Average = 128;

			/// <summary>How light the skin under the mask is.</summary>
			public void Measure(Picture skin)
			{
				double sum = 0;
				double weight = 0;
				for (int i = 0; i < Mask.Pixels.Length; i++)
				{
					uint m = Mask.Pixels[i] & 255;
					if (m == 0)
						continue;
					uint c = skin.Pixels[i];
					sum += m * Light(c & 255, (c >> 8) & 255, (c >> 16) & 255);
					weight += m;
				}
				if (weight > 0)
					Average = Math.Max(1, (float)(sum / weight));
			}
		}
	}
}

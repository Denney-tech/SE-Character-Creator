using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace CharacterCreator
{
	/// <summary>
	/// The colours of clothes. A piece has zones (see Clothes.Zone), and a player's choice for one is a short text: #RRGGBB, the name
	/// of a leather or a metal below, or one of the colours that belong to the character or its faction and follow them. No choice
	/// leaves the zone as it was made.
	/// </summary>
	public static class Dye
	{
		public const string Suit = "suit";
		public const string Faction = "faction";

		/// <summary>The colours leather comes in. Names are saved with outfits: only add, never rename.</summary>
		public static readonly Tone[] Leathers =
		{
			new Tone("black", "Black", 0x1C1918), new Tone("dark-brown", "Dark brown", 0x382418), new Tone("brown", "Brown", 0x5C3A24),
			new Tone("chestnut", "Chestnut", 0x6E341E), new Tone("tan", "Tan", 0xA06E42), new Tone("sand", "Sand", 0xC3A67C),
			new Tone("oxblood", "Oxblood", 0x521818), new Tone("navy", "Navy", 0x1E243A), new Tone("olive", "Olive", 0x3E3F28),
			new Tone("grey", "Grey", 0x5C5A58), new Tone("white", "White", 0xD7D2C8),
		};

		/// <summary>The same for metals.</summary>
		public static readonly Tone[] Metals =
		{
			new Tone("steel", "Steel", 0xAEB0B4), new Tone("silver", "Silver", 0xE6E4E0), new Tone("gold", "Gold", 0xF5C861),
			new Tone("rose-gold", "Rose gold", 0xE8AD98), new Tone("brass", "Brass", 0xC9A44C), new Tone("bronze", "Bronze", 0x9A6B40),
			new Tone("copper", "Copper", 0xDB8E68), new Tone("gunmetal", "Gunmetal", 0x565A62), new Tone("blackened", "Blackened", 0x26262A),
		};

		const string Version = "1";
		const float Soft = 26;          // keeps the weave of black cloth from turning into noise in a light colour

		/// <summary>What a choice comes to now; false when it is none this zone takes, or the character has no faction.</summary>
		public static bool Resolve(Clothes.Zone zone, string choice, Colours own, out Paint colour)
		{
			colour = default;
			if (string.IsNullOrEmpty(choice))
				return false;
			bool cloth = zone.Kind == Clothes.KindCloth || zone.Kind == Clothes.KindPlate;
			Tone tone = zone.Kind == Clothes.KindLeather ? Find(Leathers, choice) : zone.Kind == Clothes.KindCloth ? null : Find(Metals, choice);
			if (tone != null)
			{
				colour = new Paint { Rgb = tone.Rgb, IsMetal = zone.Kind != Clothes.KindLeather };
				return true;
			}
			int? rgb = !cloth ? null : choice == Suit ? own.Suit : choice == Faction ? own.Faction : Parse(choice);
			colour.Rgb = rgb ?? 0;
			return rgb.HasValue;
		}

		/// <summary>#RRGGBB as a number; null when it isn't one.</summary>
		public static int? Parse(string text) =>
			text != null && text.Length == 7 && text[0] == '#' && int.TryParse(text.TrimStart('#'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? rgb : (int?)null;

		public static string Write(int rgb) => "#" + rgb.ToString("X6", CultureInfo.InvariantCulture);

		/// <summary>The colour textures of these clothes that are painted, in folder.</summary>
		public static List<CharacterCreator.Paint.Texture> Plan(IEnumerable<Clothes.Worn> worn, string folder)
		{
			var plan = new List<CharacterCreator.Paint.Texture>();
			foreach (Clothes.Worn w in worn)
			{
				if (w.Dyes.Count == 0)
					continue;
				Clothes.Piece piece = w.Piece;
				Dictionary<string, Paint> dyes = w.Dyes;
				plan.Add(new CharacterCreator.Paint.Texture
				{
					Materials = new[] { piece.Material },
					Path = Path.Combine(folder, "Cloth_" + Kit.Hash(Describe(piece, dyes)) + ".dds"),
					Make = () => Make(piece, dyes),
				});
			}
			return plan;
		}

		/// <summary>For the names of caches: all that a piece's painted colours are made from. Empty when none of its zones is dyed.</summary>
		public static string Describe(Clothes.Piece piece, Dictionary<string, Paint> dyes)
		{
			if (dyes.Count == 0)
				return string.Empty;
			var text = new StringBuilder("|" + Version + "|" + Stamp(piece.Picture) + "|" + Stamp(piece.ZonePicture));
			foreach (Clothes.Zone z in piece.Zones)
			{
				text.Append('|').Append(z.Id).Append('/').Append(z.At).Append('/').Append(z.Kind).Append('/').Append(z.Colour);
				if (dyes.TryGetValue(z.Id, out Paint p))
					text.Append('=').Append(p.Rgb.ToString("X6", CultureInfo.InvariantCulture)).Append(p.IsMetal ? "m" : string.Empty);
			}
			return text.ToString();
		}

		static Tone Find(Tone[] tones, string name) => Array.Find(tones, t => t.Name == name);

		static string Stamp(string file) => file.ToLowerInvariant() + "/" + new FileInfo(file).Length + "/" + File.GetLastWriteTimeUtc(file).Ticks;

		static float Light(float r, float g, float b) => (0.3f * r) + (0.59f * g) + (0.11f * b);

		/// <summary>
		/// Puts the colours in the place of the zones' own. What a pixel is lighter or darker than its zones are on average is
		/// the cloth's folds, weave and seams, and is kept.
		/// </summary>
		static CharacterCreator.Paint.Picture Make(Clothes.Piece piece, Dictionary<string, Paint> dyes)
		{
			CharacterCreator.Paint.Picture picture = CharacterCreator.Paint.Load(piece.Picture);
			CharacterCreator.Paint.Picture map = CharacterCreator.Paint.Load(piece.ZonePicture, alpha: true);
			if (picture.Width != map.Width || picture.Height != map.Height)
				throw new InvalidDataException(piece.Picture + " and its zones are not the same size");
			int n = piece.Zones.Count;
			var shift = new int[n];
			var own = new float[n, 3];
			var next = new float[n, 3];
			var dyed = new bool[n];
			var metal = new bool[n];
			for (int z = 0; z < n; z++)
			{
				Clothes.Zone zone = piece.Zones[z];
				shift[z] = 8 * zone.At;
				dyed[z] = dyes.TryGetValue(zone.Id, out Paint p);
				metal[z] = zone.Kind == Clothes.KindMetal || p.IsMetal;
				for (int c = 0; c < 3; c++)
				{
					own[z, c] = (zone.Colour >> (16 - (8 * c))) & 255;
					next[z, c] = dyed[z] ? (p.Rgb >> (16 - (8 * c))) & 255 : own[z, c];
				}
			}
			var result = new CharacterCreator.Paint.Picture { Width = picture.Width, Height = picture.Height, Pixels = new uint[picture.Pixels.Length] };
			Parallel.For(0, picture.Height, y =>
			{
				for (int i = y * picture.Width; i < (y + 1) * picture.Width; i++)
				{
					uint at = map.Pixels[i];
					uint p = picture.Pixels[i];
					float pr = p & 255;
					float pg = (p >> 8) & 255;
					float pb = (p >> 16) & 255;
					float all = 0;
					float much = 0;
					float shine = 0;
					float expected = 0;
					for (int z = 0; z < n; z++)
					{
						float w = ((at >> shift[z]) & 255) / 255f;
						all += w;
						if (dyed[z])
							much += w;
						if (metal[z])
							shine += w;
						expected += w * Light(own[z, 0], own[z, 1], own[z, 2]);
					}
					if (much <= 0)
					{
						result.Pixels[i] = p | (Byte(255 * shine) << 24);
						continue;
					}
					float light = Light(pr, pg, pb);
					float rest = Math.Max(0, 1 - all);
					float k = (light + Soft) / (expected + (rest * light) + Soft);
					float lift = Math.Max(0, Math.Min(0.3f, 0.2f * (k - 1)));
					float r = rest * pr;
					float g = rest * pg;
					float b = rest * pb;
					float flat = Math.Min(1, 4 * much);     // beside a dyed zone, another's pixels hold some of the old colour
					for (int z = 0; z < n; z++)
					{
						float w = ((at >> shift[z]) & 255) / 255f;
						if (w <= 0)
							continue;
						float r1 = Shade(next[z, 0]);
						float g1 = Shade(next[z, 1]);
						float b1 = Shade(next[z, 2]);
						if (!dyed[z])
						{
							r1 = pr + (flat * (r1 - pr));
							g1 = pg + (flat * (g1 - pg));
							b1 = pb + (flat * (b1 - pb));
						}
						r += w * r1;
						g += w * g1;
						b += w * b1;
					}
					result.Pixels[i] = Byte(r) | (Byte(g) << 8) | (Byte(b) << 16) | (Byte(255 * shine) << 24);

					float Shade(float v)
					{
						v = Math.Min(255, v * k);
						return v + (lift * (255 - v));
					}
				}
			});
			return result;
		}

		static uint Byte(float v) => (uint)Math.Max(0, Math.Min(255, v + 0.5f));

		/// <summary>A colour as it goes on a zone.</summary>
		public struct Paint
		{
			public int Rgb;
			public bool IsMetal;
		}

		/// <summary>The colours that belong to a character, as numbers; null: it has none.</summary>
		public struct Colours
		{
			public int? Suit;
			public int? Faction;
			public string Icon;             // the faction's, a file ...
			public int Ink;                 // ... and the colour it is drawn in
		}

		/// <summary>A named colour.</summary>
		public sealed class Tone
		{
			public readonly string Name;
			public readonly string Label;
			public readonly int Rgb;

			public Tone(string name, string label, int rgb)
			{
				Name = name;
				Label = label;
				Rgb = rgb;
			}
		}
	}
}

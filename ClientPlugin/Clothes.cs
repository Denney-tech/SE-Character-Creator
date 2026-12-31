using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using VRage.Utils;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// The clothes a mod brings (&lt;mod&gt;\CharacterCreator\Clothes\Clothes.xml, written by tools/clothes.py):
	/// <code>
	/// &lt;Clothes&gt;
	///   &lt;Kit Name="Female" Order="..." /&gt;
	///   &lt;Piece Id="cc.boots" Label="Boots" Slots="Boots" Layer="15" Textures="boots"&gt;
	///     &lt;Zone Id="main" Label="Leather" Kind="leather" At="0" Colour="56 41 26" /&gt;
	///     &lt;On Kit="Female" File="Female\cc.boots.ccw" Heel="0.03" Ball="0.03" /&gt;
	///   &lt;/Piece&gt;
	/// &lt;/Clothes&gt;
	/// </code>
	/// Order is the kit's vertex order the pieces were made for. A piece takes one or more slots, lies over those of a lower Layer, and
	/// comes in a shape for each kit it fits; Loose=1 marks what hangs round the legs, as a skirt does; Heel and Ball are its sole (see Footing), Clear says its cloth can be seen through; Textures
	/// is the name of its maps in the mod's Textures\CharacterCreator\Clothes.
	/// Its zones are the parts that take a colour of the player's (see Dye): Colours\&lt;Textures&gt;.jpg is its picture, and channel At of the .png
	/// beside it says how much of each place is of that zone, whose average colour there is Colour.
	/// Ids are saved with players' outfits and stay the same for good. Read-only after loading.
	/// </summary>
	public sealed class Clothes
	{
		public const string Folder = "Clothes";
		public const string FileName = "Clothes.xml";
		public const string Boots = "Boots";    // the slot of footwear, which trousers of a lower layer are tucked into

		/// <summary>The slots of underwear. A character always has some on: where nothing else is chosen, that of its template.</summary>
		public const string Underwear = "Underwear";
		public const string UnderwearTop = "UnderwearTop";

		/// <summary>What the material names of pieces that hang loose end in.</summary>
		public const string Loose = "_Loose";

		/// <summary>What a zone is made of, and so which colours it takes: any, the leathers, the metals, or any and the metals.</summary>
		public const string KindCloth = "cloth";
		public const string KindLeather = "leather";
		public const string KindMetal = "metal";
		public const string KindPlate = "plate";

		static readonly char[] s_space = { ' ' };

		readonly Dictionary<string, Piece> m_pieces = new Dictionary<string, Piece>(StringComparer.OrdinalIgnoreCase);

		public IEnumerable<Piece> Pieces => m_pieces.Values;

		/// <summary>The clothes of these mods together. One without any is no error, one that can't be read is logged; where two have the same Id, the first one's counts.</summary>
		public static Clothes Load(IEnumerable<string> modRoots)
		{
			var all = new Clothes();
			foreach (string root in modRoots)
			{
				string folder = Path.Combine(root, Presets.Folder, Folder);
				if (!File.Exists(Path.Combine(folder, FileName)))
					continue;
				try
				{
					all.Read(folder, root);
				}
				catch (Exception e)
				{
					MyLog.Default.WriteLine("CharacterCreator: the clothes in " + folder + " can't all be read: " + e.Message);
				}
			}
			return all;
		}

		public Piece Find(string id) => m_pieces.TryGetValue(id, out Piece p) ? p : null;

		/// <summary>
		/// What of these is worn on a kit's body, innermost first. Left out: Ids nobody knows, pieces that don't come for this kit
		/// or were made for another version of it, and any whose slot an earlier one has taken. Slots nothing is chosen for get what is worn
		/// there by default. That is on the body's template already, so it is left out unless it is dyed; all: it is told too.
		/// </summary>
		public List<Worn> On(Kit kit, IEnumerable<string> ids, Outfit colours = null, Dye.Colours own = default, bool all = false)
		{
			var worn = new List<Worn>();
			var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string id in ids.Concat(m_pieces.Values.Where(p => p.IsDefault).Select(p => p.Id)))
			{
				Piece p = Find(id);
				if (p == null || !p.Fits(kit, out Shape shape) || taken.Overlaps(p.Slots) || !File.Exists(shape.File))
					continue;
				taken.UnionWith(p.Slots);
				var w = new Worn { Piece = p, Shape = shape };
				foreach (Zone z in p.Zones)
				{
					if (colours != null && Dye.Resolve(z, colours.Colour(p.Id, z.Id), own, out Dye.Paint paint))
						w.Dyes.Add(z.Id, paint);
				}
				if (all || !p.IsDefault || w.Dyes.Count > 0)
					worn.Add(w);
			}
			worn.Sort((a, b) => a.Piece.Layer != b.Piece.Layer ? a.Piece.Layer.CompareTo(b.Piece.Layer) : string.CompareOrdinal(a.Piece.Id, b.Piece.Id));
			return worn;
		}

		static string Required(XElement e, string attribute, string path)
		{
			string v = (string)e.Attribute(attribute);
			return string.IsNullOrWhiteSpace(v) ? throw new InvalidDataException(path + ": a " + e.Name + " has no " + attribute) : v.Trim();
		}

		/// <summary>A zone, or null for one of a kind this version doesn't know.</summary>
		static Zone ReadZone(XElement e, string path)
		{
			string kind = Required(e, "Kind", path);
			string[] colour = Required(e, "Colour", path).Split(s_space, StringSplitOptions.RemoveEmptyEntries);
			int at = (int)e.Attribute("At");
			if (at < 0 || at > 3 || colour.Length != 3 || (kind != KindCloth && kind != KindLeather && kind != KindMetal && kind != KindPlate))
				return null;
			return new Zone
			{
				Id = Required(e, "Id", path),
				Label = Required(e, "Label", path),
				Kind = kind,
				At = at,
				Colour = (byte.Parse(colour[0], CultureInfo.InvariantCulture) << 16) | (byte.Parse(colour[1], CultureInfo.InvariantCulture) << 8) | byte.Parse(colour[2], CultureInfo.InvariantCulture),
			};
		}

		static float Number(XElement e, string attribute) =>
			float.TryParse((string)e.Attribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0;

		void Read(string folder, string root)
		{
			string path = Path.Combine(folder, FileName);
			XElement xml = XDocument.Load(path).Root;
			var orders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (XElement e in xml.Elements("Kit"))
				orders[Required(e, "Name", path)] = Required(e, "Order", path);
			foreach (XElement e in xml.Elements("Piece"))
			{
				var p = new Piece
				{
					Id = Required(e, "Id", path),
					Label = Required(e, "Label", path),
					Slots = Required(e, "Slots", path).Split(s_space, StringSplitOptions.RemoveEmptyEntries),
					Layer = (int)e.Attribute("Layer"),
					IsLoose = (string)e.Attribute("Loose") == "1",
					Clear = (string)e.Attribute("Clear") == "1",
					Hard = Number(e, "Hard"),
					IsDefault = (string)e.Attribute("Default") == "1",
					IsFitted = (string)e.Attribute("Fitted") == "1",
					IsSized = (string)e.Attribute("Sized") == "1",
					Textures = Path.Combine(root, "Textures", Presets.Folder, Folder, Required(e, "Textures", path)),
					Picture = Path.Combine(folder, "Colours", Required(e, "Textures", path)),
				};
				p.ZonePicture = p.Picture + ".png";
				p.Picture += ".jpg";
				if (File.Exists(p.Picture) && File.Exists(p.ZonePicture))
					p.Zones.AddRange(e.Elements("Zone").Select(z => ReadZone(z, path)).Where(z => z != null));
				foreach (XElement on in e.Elements("On"))
				{
					string kit = Required(on, "Kit", path);
					p.Shapes[kit] = new Shape
					{
						File = Path.Combine(folder, Required(on, "File", path)),
						Order = orders.TryGetValue(kit, out string order) ? order : null,
						Sole = new Footing(Number(on, "Heel"), Number(on, "Ball")),
					};
				}
				if (Find(p.Id) == null)
					m_pieces.Add(p.Id, p);
			}
		}

		/// <summary>One piece of clothing.</summary>
		public sealed class Piece
		{
			public readonly Dictionary<string, Shape> Shapes = new Dictionary<string, Shape>(StringComparer.OrdinalIgnoreCase);    // by kit
			public readonly List<Zone> Zones = new List<Zone>();
			public string Id;
			public string Label;
			public string[] Slots;
			public int Layer;
			public bool Clear;
			public bool IsDefault;          // the underwear on the body's template: worn when nothing else is
			public float Hard;              // m: its parts up to this size are hard (pouches, buckles, plates) and never bend
			public bool IsSized;            // those come in the wearer's size, as armour does
			public bool IsFitted;           // it is drawn in under the chest
			public bool IsLoose;            // it hangs round the legs, as a skirt or a coat does
			public string Textures;         // their path, up to what each map's name ends in
			public string Picture;          // what its colours are painted from
			public string ZonePicture;

			/// <summary>Named after the slot, so the game's lists of materials to hide in first person can name it.</summary>
			public string Material => Cloth.MaterialPrefix + Slots[0] + (IsLoose ? Loose : string.Empty);

			public bool IsUnderwear => Takes(Underwear) || Takes(UnderwearTop);

			public bool Takes(string slot) => Array.Exists(Slots, s => string.Equals(s, slot, StringComparison.OrdinalIgnoreCase));

			/// <summary>Whether it comes for this kit, and for this version of it.</summary>
			public bool Fits(Kit kit, out Shape shape) => Shapes.TryGetValue(kit.Name, out shape) && shape.Order == kit.Order;

			public MyMaterialDescriptor Look()
			{
				var look = new MyMaterialDescriptor(Material) { TechniqueEnum = Clear ? MyMeshDrawTechnique.ALPHA_MASKED : MyMeshDrawTechnique.MESH };
				look.Textures["ColorMetalTexture"] = Textures + "_cm.dds";
				look.Textures["NormalGlossTexture"] = Textures + "_ng.dds";
				look.Textures["AddMapsTexture"] = Textures + "_add.dds";
				if (Clear)
					look.Textures["AlphamaskTexture"] = Textures + "_alphamask.dds";
				return look;
			}
		}

		/// <summary>A part of a piece that takes one colour.</summary>
		public sealed class Zone
		{
			public string Id;
			public string Label;
			public string Kind;
			public int At;                  // its channel in the zones' picture: 0 red, 1 green, 2 blue, 3 alpha
			public int Colour;              // 0xRRGGBB
		}

		/// <summary>A piece's shape for one kit.</summary>
		public sealed class Shape
		{
			public string File;
			public string Order;
			public Footing Sole;
		}

		/// <summary>A piece on a kit's body.</summary>
		public sealed class Worn
		{
			public readonly Dictionary<string, Dye.Paint> Dyes = new Dictionary<string, Dye.Paint>(StringComparer.Ordinal);    // by zone; none: as it was made
			public Piece Piece;
			public Shape Shape;

			/// <summary>For the model's cache name: changes with whatever of the piece shows in a bake.</summary>
			public string Stamp => Piece.Id.ToLowerInvariant() + "/" + new FileInfo(Shape.File).Length + "/" + File.GetLastWriteTimeUtc(Shape.File).Ticks
				+ "/" + Shape.Sole.Heel.ToString("R", CultureInfo.InvariantCulture) + "/" + Shape.Sole.Ball.ToString("R", CultureInfo.InvariantCulture)
				+ "/" + Piece.Textures.ToLowerInvariant() + "/" + string.Join("+", Piece.Slots).ToLowerInvariant()
				+ "/" + Piece.Layer.ToString(CultureInfo.InvariantCulture) + (Piece.Clear ? "/clear" : string.Empty) + (Piece.IsLoose ? "/loose" : string.Empty) + "/" + Piece.Hard.ToString("R", CultureInfo.InvariantCulture) + (Piece.IsSized ? "/sized" : string.Empty) + (Piece.IsFitted ? "/fitted" : string.Empty) + Dye.Describe(Piece, Dyes);
		}
	}
}

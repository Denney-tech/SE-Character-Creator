using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace CharacterCreator
{
	/// <summary>
	/// What a kit offers besides shapes (Look.xml in its folder): hairstyles, brows, lashes and eyes to choose from,
	/// and the pictures its skin, makeup and hair colours are painted from (see Paint):
	/// <code>
	/// &lt;Look&gt;
	///   &lt;Choice Control="hair" Id="1" Label="Ponytail" Material="CC_Hair_Ponytail01" Picture="Hair\ponytail01.png" /&gt;
	///   &lt;Hang Hair="1" Strands="1" Links="6" Top="0.02" Loose="0.1" /&gt;
	///   &lt;SkinMaterial Name="CC_Head_Skin" /&gt;
	///   &lt;Skin Ancestry="african" Age="0" Picture="Skins\young_african.png" /&gt;
	///   &lt;Mask Name="lips" Picture="Masks\lips.png" /&gt;
	/// &lt;/Look&gt;
	/// </code>
	/// An add-on's (see AddOns) has only choices and names the kit's vertex Order it was made for. Its hairstyles bring a
	/// Mesh (see HairMesh) and a Mask (which pixels are hair), and Groups, the ethnicities they are typical for (see Heritage);
	/// Under is the choice of the kit whose picture is painted on the skin beneath a beard.
	/// A hairstyle's Undercoat is the kit's short hair that covers the scalp beneath it and softens its hairline.
	/// Each look control is a number kept with the shape values, a choice's Id included, so presets, saved bodies and the
	/// model cache treat them all alike. Ids stay the same for good; 0 is none. Read-only after loading.
	/// </summary>
	public sealed class Look
	{
		public const string FileName = "Look.xml";

		public const string Hair = "hair";
		public const string Brows = "brows";
		public const string Lashes = "lashes";
		public const string Eyes = "eyes";
		public const string Beard = "beard";
		public const string BeardLength = "beard-length";

		public static readonly string[] Ancestries = { "african", "asian", "caucasian" };

		static readonly char[] s_space = { ' ' };

		/// <summary>Every look control there is; a kit has those its pictures and choices allow.</summary>
		static readonly Shapes.Control[] s_all =
		{
			Control(Hair, 0, 1, 1000), Control(Brows, 0, 1, 1000), Control(Lashes, 0, 1, 1000), Control(Eyes, 0, 1, 1000),
			Control("hair-hue", 0, 24, 360), Control("hair-saturation", 0, 0.5f, 1), Control("hair-brightness", 0, 0.35f, 1),
			Control("brow-shade", -1, 0, 1),
			Control(Beard, 0, 0, 1000), Control("beard-amount", 0, 0.85f, 1), Control(BeardLength, 0, 0.2f, 1), Control("beard-shade", -1, 0, 1),
			Control("skin-african", 0, 0, 1), Control("skin-asian", 0, 0, 1), Control("skin-caucasian", 0, 0, 1),
			Control("skin-age", 0, 0, 1), Control("skin-tone", -1, 0, 1), Control("skin-warmth", -1, 0, 1), Control("freckles", 0, 0, 1),
			Control("lips", 0, 0, 1), Control("lips-hue", 0, 350, 360), Control("lips-saturation", 0, 0.7f, 1), Control("lips-brightness", 0, 0.65f, 1),
			Control("shadow", 0, 0, 1), Control("shadow-hue", 0, 20, 360), Control("shadow-saturation", 0, 0.45f, 1), Control("shadow-brightness", 0, 0.35f, 1),
			Control("liner", 0, 0, 1),
			Control("blush", 0, 0, 1), Control("blush-hue", 0, 355, 360), Control("blush-saturation", 0, 0.5f, 1), Control("blush-brightness", 0, 0.8f, 1),
			Control("nails", 0, 0, 1), Control("nails-hue", 0, 350, 360), Control("nails-saturation", 0, 0.8f, 1), Control("nails-brightness", 0, 0.6f, 1),
		};

		readonly Dictionary<string, List<Choice>> m_choices = new Dictionary<string, List<Choice>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, string> m_masks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		readonly List<Shapes.Control> m_controls = new List<Shapes.Control>();

		public IReadOnlyList<Shapes.Control> Controls => m_controls;

		/// <summary>Whose animations the kit's characters use: Female or Male, for the skeleton they were made on (see Rig).</summary>
		public string Base { get; private set; } = Rig.Female;

		public List<Skin> Skins { get; } = new List<Skin>();

		/// <summary>How each hairstyle that needs bones of its own hangs, by its choice's Id (see HairRig).</summary>
		public Dictionary<int, Hang> Hangs { get; } = new Dictionary<int, Hang>();

		/// <summary>The vertex order of the kit an add-on's look was made for; null in a kit's own.</summary>
		public string Order { get; private set; }

		/// <summary>Facial hair with volume, a set per file.</summary>
		public List<BeardCards> Beards { get; } = new List<BeardCards>();

		/// <summary>The short hair on the scalp that hairstyles can have under them; null when the kit has none.</summary>
		public BeardCards Undercoat { get; private set; }

		public List<string> SkinMaterials { get; } = new List<string>();

		/// <summary>Every file the look is painted from, for the kit's stamp.</summary>
		public List<string> Files { get; } = new List<string>();

		/// <summary>Whether there is no going without: brows, lashes and eyes.</summary>
		public static bool HasAlways(string control) => control == Brows || control == Lashes || control == Eyes;

		/// <summary>The kit's look; one with nothing in it when the kit has no Look.xml. Throws on a malformed file.</summary>
		public static Look Load(string folder)
		{
			var look = new Look();
			string path = Path.Combine(folder, FileName);
			if (!File.Exists(path))
				return look;
			look.Files.Add(path);
			XElement root = XDocument.Load(path).Root;
			look.Base = (string)root.Attribute("Base") ?? look.Base;
			look.Order = (string)root.Attribute("Order");
			foreach (XElement e in root.Elements("Hang"))
			{
				var hang = new Hang { Strands = (int)Number(e, "Strands", path) };
				if (hang.Strands > 0)
				{
					hang.Links = (int)Number(e, "Links", path);
					hang.Top = Number(e, "Top", path);
					hang.Loose = Number(e, "Loose", path);
				}
				hang.Front = (string)e.Attribute("Front") == "1";
				look.Hangs.Add((int)Number(e, "Hair", path), hang);
			}
			foreach (XElement e in root.Elements("Choice"))
			{
				string control = Required(e, "Control", path);
				if (!look.m_choices.TryGetValue(control, out List<Choice> list))
					look.m_choices.Add(control, list = new List<Choice>());
				int id = (int)Number(e, "Id", path);
				if (list.Exists(o => o.Id == id))
					throw new InvalidDataException(path + ": " + control + " " + id + " is there twice");
				list.Add(new Choice
				{
					Id = id,
					Label = Required(e, "Label", path),
					Material = (string)e.Attribute("Material"),
					Picture = look.Picture(e, folder, path, required: false),
					Round = (string)e.Attribute("Round") == "1",
					Mesh = look.Picture(e, folder, path, required: false, attribute: "Mesh"),
					Mask = look.Picture(e, folder, path, required: false, attribute: "Mask"),
					Cover = look.Picture(e, folder, path, required: false, attribute: "Cover"),
					OnSkin = look.Picture(e, folder, path, required: false, attribute: "OnSkin"),
					Retired = (string)e.Attribute("Retired") == "1",
					Under = (int?)e.Attribute("Under") ?? 0,
					Undercoat = (int?)e.Attribute("Undercoat") ?? 0,
					Groups = Array.ConvertAll(((string)e.Attribute("Groups") ?? string.Empty).Split(s_space, StringSplitOptions.RemoveEmptyEntries), int.Parse),
				});
			}
			foreach (XElement e in root.Elements("SkinMaterial"))
				look.SkinMaterials.Add(Required(e, "Name", path));
			foreach (XElement e in root.Elements("Skin"))
			{
				int ancestry = Array.IndexOf(Ancestries, Required(e, "Ancestry", path));
				if (ancestry < 0)
					throw new InvalidDataException(path + ": a skin has an unknown ancestry");
				look.Skins.Add(new Skin { Ancestry = ancestry, Age = Number(e, "Age", path), Picture = look.Picture(e, folder, path, required: true), Scalp = look.Picture(e, folder, path, required: false, attribute: "Scalp"), Bare = Colour(Required(e, "Bare", path)) });
			}
			foreach (XElement e in root.Elements("Mask"))
				look.m_masks[Required(e, "Name", path)] = look.Picture(e, folder, path, required: true);
			XElement cards = root.Element("BeardCards");
			if (cards != null)
				look.Beards.Add(look.Planted(cards, folder, path));
			XElement undercoat = root.Element("Undercoat");
			if (undercoat != null)
				look.Undercoat = look.Planted(undercoat, folder, path);
			foreach (Shapes.Control c in s_all)
			{
				if (look.Offers(c.Name))
					look.m_controls.Add(c);
			}
			return look;
		}

		/// <summary>Adds another look's choices for the controls this one has. Throws, changing nothing, when an Id is taken.</summary>
		public void Join(Look more)
		{
			foreach (KeyValuePair<string, List<Choice>> list in more.m_choices)
			{
				foreach (Choice c in list.Value)
				{
					foreach (Choice own in Choices(list.Key))
					{
						if (own.Id == c.Id)
							throw new InvalidDataException(list.Key + " " + c.Id + " (" + c.Label + ") is there already: " + own.Label);
						if (own.Id == c.Under)
							c.Picture = own.Picture;
					}
				}
			}
			foreach (KeyValuePair<string, List<Choice>> list in more.m_choices)
			{
				if (m_choices.TryGetValue(list.Key, out List<Choice> own))
					own.AddRange(list.Value);
			}
			foreach (KeyValuePair<int, Hang> h in more.Hangs)
				Hangs[h.Key] = h.Value;
			Beards.AddRange(more.Beards);
			Files.AddRange(more.Files);
		}

		/// <summary>The set a facial hair style grows from at this length; null when it is only painted.</summary>
		public BeardCards Grown(Choice beard, float length) => beard == null ? null : Beards.Find(b => b.Grows(beard.Id, length));

		/// <summary>The set a hairstyle's undercoat grows from; null when it has none.</summary>
		public BeardCards Beneath(Choice hair) => hair != null && Undercoat != null && Undercoat.Grows(hair.Undercoat, 1) ? Undercoat : null;

		/// <summary>Whether a pair of brows is made of planted hairs and paint; its flat mesh then stays out.</summary>
		public bool PlantedBrows(Choice brows) => brows != null && Undercoat != null && Undercoat.Grows(BeardCards.Brows + brows.Id, 1);

		public Shapes.Control Find(string name) => m_controls.Find(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

		/// <summary>What there is to choose for a control; empty for a control that is no choice.</summary>
		public IReadOnlyList<Choice> Choices(string control) => m_choices.TryGetValue(control, out List<Choice> c) ? (IReadOnlyList<Choice>)c : Array.Empty<Choice>();

		public string Mask(string name) => m_masks.TryGetValue(name, out string p) ? p : null;

		/// <summary>
		/// The chosen one, or null for none. An Id that isn't there (its add-on is gone) is none too, but for hair the kit's own
		/// first choice: nobody goes bald over a missing mod, and the saved number stays. What everybody has is never none.
		/// </summary>
		public Choice Chosen(string control, IDictionary<string, float> values)
		{
			int id = (int)Math.Round(Value(control, values));
			foreach (Choice c in Choices(control))
			{
				if (c.Id == id)
					return c;
			}
			return Choices(control).Count > 0 && (HasAlways(control) || (id != 0 && control == Hair)) ? Choices(control)[0] : null;
		}

		/// <summary>A look control's value: the one given, or its base.</summary>
		public float Value(string control, IDictionary<string, float> values)
		{
			Shapes.Control c = Find(control);
			if (c == null)
				return 0;
			return values != null && values.TryGetValue(control, out float v) ? Math.Max(c.Low, Math.Min(c.High, v)) : c.Base;
		}

		/// <summary>The materials that stay out of a model with these values: every style that isn't chosen.</summary>
		public HashSet<string> Hidden(IDictionary<string, float> values)
		{
			var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string control in m_choices.Keys)
			{
				Choice chosen = Chosen(control, values);
				foreach (Choice c in Choices(control))
				{
					if (c.Material != null && (chosen == null || c.Material != chosen.Material || (control == Brows && PlantedBrows(chosen))))
						hidden.Add(c.Material);
				}
			}
			return hidden;
		}

		static Shapes.Control Control(string name, float low, float middle, float high) => new Shapes.Control { Name = name, Low = low, Base = middle, High = high };

		static string Required(XElement e, string attribute, string path)
		{
			string v = (string)e.Attribute(attribute);
			if (string.IsNullOrWhiteSpace(v))
				throw new InvalidDataException(path + ": a " + e.Name + " has no " + attribute);
			return v.Trim();
		}

		static float Number(XElement e, string attribute, string path) =>
			float.TryParse(Required(e, attribute, path), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
				? v : throw new InvalidDataException(path + ": a " + e.Name + "'s " + attribute + " is no number");

		static uint Colour(string rgb)
		{
			uint c = uint.Parse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			return (c >> 16) | (c & 0xFF00) | ((c & 0xFF) << 16);
		}

		bool Offers(string control)
		{
			if (Array.IndexOf(new[] { Hair, Brows, Lashes, Eyes, Beard }, control) >= 0)
				return Choices(control).Count > 0;
			if (control.StartsWith("hair-", StringComparison.Ordinal))
				return Choices(Hair).Count > 0;
			if (control == BeardLength)
				return Beards.Count > 0;
			if (control.StartsWith("beard-", StringComparison.Ordinal))
				return Choices(Beard).Count > 0;
			if (control == "brow-shade")
				return Choices(Brows).Count > 0;
			if (control.StartsWith("skin-", StringComparison.Ordinal))
				return Skins.Count > 0;
			return Skins.Count > 0 && Mask(control.Split('-')[0]) != null;
		}

		BeardCards Planted(XElement e, string folder, string path)
		{
			BeardCards cards = BeardCards.Load(Picture(e, folder, path, required: true, attribute: "File"));
			cards.Picture = Picture(e, folder, path, required: true);
			cards.Mask = Picture(e, folder, path, required: true, attribute: "Mask");
			return cards;
		}

		string Picture(XElement e, string folder, string path, bool required, string attribute = "Picture")
		{
			if (!required && e.Attribute(attribute) == null)
				return null;
			string file = Path.GetFullPath(Path.Combine(folder, Required(e, attribute, path)));
			if (!File.Exists(file))
				throw new FileNotFoundException(path + " names " + file + ", which is missing");
			if (!Files.Contains(file))
				Files.Add(file);
			return file;
		}

		/// <summary>One hairstyle, pair of brows, set of lashes or eye colour.</summary>
		public sealed class Choice
		{
			public int Id;
			public string Label;
			public string Material;     // null: painted on the skin (facial hair)
			public string Picture;      // what its colour texture is painted from; null: the model's own texture stays
			public bool Round;          // a hairstyle lit as one round shape (see Baker.Round)
			public string Mesh;         // a hairstyle that isn't in the template: its file
			public string Mask;         // which pixels of its picture are hair; null: as the template has it
			public string Cover;        // the same, small, for how a hairstyle lies over the scalp (see HairCover)
			public string OnSkin;       // brows: where they are painted on the skin beneath their hairs
			public bool Retired;        // no longer offered, but still there for bodies saved with it
			public int Under;           // an add-on's beard: the kit's own style painted beneath it
			public int Undercoat;       // the short hair on the scalp beneath a hairstyle, a style of the kit's; 0: none
			public int[] Groups;        // an add-on's hairstyle: the ethnicities it is typical for
		}

		/// <summary>
		/// How a hairstyle hangs: strands side by side, each a row of links, from Top above the head bone's pivot (m) down to
		/// its ends. No strands: the whole of it moves with the head.
		/// </summary>
		public sealed class Hang
		{
			public int Strands;
			public int Links;
			public float Top;
			public bool Front;      // the last two strands are for locks in front of the shoulders, left and right
			public float Loose;     // cards that end less than this below Top (m) stay with the head
		}

		/// <summary>A skin picture: an ancestry (index into Ancestries) at an age (0 young, 1 old).</summary>
		public sealed class Skin
		{
			public int Ancestry;
			public float Age;
			public string Picture;
			public uint Bare;       // the colour of its forehead, which is under the stubble; red in the lowest byte
			public string Scalp;    // how much of each pixel is hair stubble, which takes the hair's colour; null: it stays as painted
		}
	}
}

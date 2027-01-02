using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using VRage.FileSystem;

namespace CharacterCreator
{
	/// <summary>
	/// The player's own appearance and presets, per kit, in &lt;user data&gt;\CharacterCreator\Appearance.xml:
	/// <code>
	/// &lt;Appearance&gt;
	///   &lt;Body Kit="Female"&gt;&lt;Value Name="muscle" Value="0.7" /&gt;...&lt;/Body&gt;
	///   &lt;Preset Kit="Female" Name="Mine"&gt;...&lt;/Preset&gt;
	///   &lt;Outfit Kit="Female" Suit="0"&gt;&lt;Wear Id="cc.tee" /&gt;...&lt;Colour Of="cc.tee" Zone="main" Is="#A02020" /&gt;...&lt;Emblem At="chest-left" As="round" /&gt;...&lt;/Outfit&gt;
	///   &lt;OutfitPreset Kit="Female" Name="Work" Suit="0"&gt;...&lt;/OutfitPreset&gt;
	/// &lt;/Appearance&gt;
	/// </code>
	/// Values left out are the character's own (see Presets). Used from the game's main thread only.
	/// </summary>
	public sealed class Appearance
	{
		readonly Dictionary<string, Dictionary<string, float>> m_bodies = new Dictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, SortedDictionary<string, Dictionary<string, float>>> m_presets = new Dictionary<string, SortedDictionary<string, Dictionary<string, float>>>(StringComparer.OrdinalIgnoreCase);

		readonly Dictionary<string, Outfit> m_outfits = new Dictionary<string, Outfit>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, SortedDictionary<string, Outfit>> m_outfitPresets = new Dictionary<string, SortedDictionary<string, Outfit>>(StringComparer.OrdinalIgnoreCase);

		public static string FilePath => Path.Combine(MyFileSystem.UserDataPath, "CharacterCreator", "Appearance.xml");

		/// <summary>The saved file, or an empty one when there is none. Throws on a malformed file.</summary>
		public static Appearance Load()
		{
			var a = new Appearance();
			string path = FilePath;
			if (!File.Exists(path))
				return a;
			XElement root = XDocument.Load(path).Root;
			foreach (XElement e in root.Elements("Body"))
				a.m_bodies[Attribute(e, "Kit")] = ReadValues(e);
			foreach (XElement e in root.Elements("Preset"))
				a.PresetsOf(Attribute(e, "Kit"))[Attribute(e, "Name")] = ReadValues(e);
			foreach (XElement e in root.Elements("Outfit"))
				a.m_outfits[Attribute(e, "Kit")] = ReadOutfit(e);
			foreach (XElement e in root.Elements("OutfitPreset"))
				a.OutfitsOf(Attribute(e, "Kit"))[Attribute(e, "Name")] = ReadOutfit(e);
			return a;
		}

		/// <summary>The character's own values with the player's over them, so what is new in a kit doesn't change a saved body.</summary>
		public static IDictionary<string, float> Over(IDictionary<string, float> own, IDictionary<string, float> players)
		{
			if (players == null)
				return own;
			var values = new Dictionary<string, float>(own, StringComparer.OrdinalIgnoreCase);
			foreach (KeyValuePair<string, float> v in players)
				values[v.Key] = v.Value;
			return values;
		}

		/// <summary>Writes the file (through a temporary one, so a crash never leaves half of it).</summary>
		public void Save()
		{
			var root = new XElement("Appearance");
			foreach (KeyValuePair<string, Dictionary<string, float>> b in m_bodies)
				root.Add(new XElement("Body", new XAttribute("Kit", b.Key), WriteValues(b.Value)));
			foreach (KeyValuePair<string, SortedDictionary<string, Dictionary<string, float>>> kit in m_presets)
			{
				foreach (KeyValuePair<string, Dictionary<string, float>> p in kit.Value)
					root.Add(new XElement("Preset", new XAttribute("Kit", kit.Key), new XAttribute("Name", p.Key), WriteValues(p.Value)));
			}
			foreach (KeyValuePair<string, Outfit> o in m_outfits)
				root.Add(new XElement("Outfit", new XAttribute("Kit", o.Key), WriteOutfit(o.Value)));
			foreach (KeyValuePair<string, SortedDictionary<string, Outfit>> kit in m_outfitPresets)
			{
				foreach (KeyValuePair<string, Outfit> o in kit.Value)
					root.Add(new XElement("OutfitPreset", new XAttribute("Kit", kit.Key), new XAttribute("Name", o.Key), WriteOutfit(o.Value)));
			}
			string path = FilePath;
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string tmp = path + ".tmp";
			new XDocument(root).Save(tmp);
			if (File.Exists(path))
				File.Replace(tmp, path, null);
			else
				File.Move(tmp, path);
		}

		/// <summary>The player's body for a kit; null when never set.</summary>
		public IDictionary<string, float> Body(string kit) => m_bodies.TryGetValue(kit, out Dictionary<string, float> v) ? v : null;

		public void SetBody(string kit, IDictionary<string, float> values) => m_bodies[kit] = new Dictionary<string, float>(values, StringComparer.OrdinalIgnoreCase);

		public void ForgetBody(string kit) => m_bodies.Remove(kit);

		/// <summary>The player's own presets for a kit, by name.</summary>
		public SortedDictionary<string, Dictionary<string, float>> PresetsOf(string kit)
		{
			if (!m_presets.TryGetValue(kit, out SortedDictionary<string, Dictionary<string, float>> p))
			{
				p = new SortedDictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);
				m_presets.Add(kit, p);
			}
			return p;
		}

		/// <summary>What the player's character of a kit wears; null when never chosen.</summary>
		public Outfit Outfit(string kit) => m_outfits.TryGetValue(kit, out Outfit o) ? o : null;

		public void SetOutfit(string kit, Outfit outfit) => m_outfits[kit] = outfit.Copy();

		/// <summary>The outfits the player has named for a kit.</summary>
		public SortedDictionary<string, Outfit> OutfitsOf(string kit)
		{
			if (!m_outfitPresets.TryGetValue(kit, out SortedDictionary<string, Outfit> o))
			{
				o = new SortedDictionary<string, Outfit>(StringComparer.OrdinalIgnoreCase);
				m_outfitPresets.Add(kit, o);
			}
			return o;
		}

		static object[] WriteOutfit(Outfit outfit)
		{
			var all = new List<object> { new XAttribute("Suit", outfit.Suit ? "1" : "0") };
			all.AddRange(outfit.Pieces.Select(id => new XElement("Wear", new XAttribute("Id", id))));
			all.AddRange(outfit.Colours.SelectMany(p => p.Value.Select(z => new XElement("Colour", new XAttribute("Of", p.Key), new XAttribute("Zone", z.Key), new XAttribute("Is", z.Value)))));
			all.AddRange(outfit.Emblems.Select(m => new XElement("Emblem", new XAttribute("At", m.Key), new XAttribute("As", m.Value))));
			return all.ToArray();
		}

		static Outfit ReadOutfit(XElement e)
		{
			var outfit = new Outfit { Suit = (string)e.Attribute("Suit") == "1" };
			outfit.Pieces.AddRange(e.Elements("Wear").Select(w => Attribute(w, "Id")));
			foreach (XElement c in e.Elements("Colour"))
				outfit.SetColour(Attribute(c, "Of"), Attribute(c, "Zone"), Attribute(c, "Is"));
			foreach (XElement m in e.Elements("Emblem"))
				outfit.Emblems[Attribute(m, "At")] = Attribute(m, "As");
			return outfit;
		}

		static IEnumerable<XElement> WriteValues(Dictionary<string, float> values) =>
			values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => new XElement("Value", new XAttribute("Name", v.Key), new XAttribute("Value", v.Value.ToString("R", CultureInfo.InvariantCulture))));

		static Dictionary<string, float> ReadValues(XElement e)
		{
			var values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			foreach (XElement v in e.Elements("Value"))
			{
				if (float.TryParse(Attribute(v, "Value"), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && !float.IsNaN(value) && !float.IsInfinity(value))
					values[Attribute(v, "Name")] = value;
			}
			return values;
		}

		static string Attribute(XElement e, string name) =>
			(string)e.Attribute(name) ?? throw new InvalidDataException(FilePath + ": a " + e.Name + " has no " + name);
	}
}

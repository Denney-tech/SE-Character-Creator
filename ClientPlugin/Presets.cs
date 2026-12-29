using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace CharacterCreator
{
	/// <summary>
	/// A mod's presets and which character is built from which (&lt;mod&gt;\CharacterCreator\Presets.xml):
	/// <code>
	/// &lt;CharacterCreator&gt;
	///   &lt;Preset Kit="Female" Name="Athletic"&gt;&lt;Value Name="muscle" Value="0.7" /&gt;...&lt;/Preset&gt;
	///   &lt;Character Name="CC_Female" Kit="Female" Preset="Athletic"&gt;&lt;Value Name="hair" Value="6" /&gt;...&lt;/Character&gt;
	/// &lt;/CharacterCreator&gt;
	/// </code>
	/// A character is a character definition's subtype; its kit is a folder beside this file. Its own values add to its
	/// preset's: a preset is a body type, and the face, skin and hair a character starts with are the character's. What
	/// both leave out is at the kit's base.
	/// </summary>
	public sealed class Presets
	{
		public const string Folder = "CharacterCreator";
		public const string FileName = "Presets.xml";

		readonly Dictionary<string, Dictionary<string, float>> m_presets = new Dictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, Body> m_bodies = new Dictionary<string, Body>(StringComparer.OrdinalIgnoreCase);

		readonly Dictionary<string, List<string>> m_names = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, List<Heritage>> m_heritages = new Dictionary<string, List<Heritage>>(StringComparer.OrdinalIgnoreCase);

		/// <summary>The mod's table, or null when it has none. Throws on a malformed file.</summary>
		public static Presets Load(string modRoot)
		{
			string path = Path.Combine(modRoot, Folder, FileName);
			if (!File.Exists(path))
				return null;
			var p = new Presets();
			XElement root = XDocument.Load(path).Root;
			foreach (XElement e in root.Elements("Preset"))
			{
				string name = Required(e, "Name", path);
				string kit = Required(e, "Kit", path);
				p.m_presets[Key(kit, name)] = ReadValues(e, name, path);
				if (!p.m_names.TryGetValue(kit, out List<string> names))
					p.m_names.Add(kit, names = new List<string>());
				names.Add(name);
			}
			foreach (XElement e in root.Elements("Character"))
			{
				var body = new Body
				{
					Character = Required(e, "Name", path),
					Kit = Required(e, "Kit", path),
					Preset = Required(e, "Preset", path),
					Own = ReadValues(e, Required(e, "Name", path), path),
				};
				if (!p.m_presets.ContainsKey(Key(body.Kit, body.Preset)))
					throw new InvalidDataException(path + ": character " + body.Character + " names an unknown preset " + body.Preset);
				p.m_bodies[body.Character] = body;
				if (!p.m_heritages.ContainsKey(body.Kit))
					p.m_heritages.Add(body.Kit, Heritage.Load(Path.Combine(modRoot, Folder, body.Kit)));
			}
			return p;
		}

		/// <summary>The ethnicities a kit offers (see Heritage).</summary>
		public List<Heritage> Heritages(string kit) => m_heritages.TryGetValue(kit, out List<Heritage> g) ? g : new List<Heritage>();

		public IReadOnlyList<string> PresetNames(string kit) => m_names.TryGetValue(kit, out List<string> n) ? n : new List<string>();

		public Body Find(string character) => character != null && m_bodies.TryGetValue(character, out Body b) ? b : null;

		public IDictionary<string, float> Values(string kit, string preset) => m_presets.TryGetValue(Key(kit, preset), out Dictionary<string, float> v) ? v : null;

		/// <summary>What a character starts with: its preset's values and its own.</summary>
		public IDictionary<string, float> Values(Body body)
		{
			var values = new Dictionary<string, float>(m_presets[Key(body.Kit, body.Preset)], StringComparer.OrdinalIgnoreCase);
			foreach (KeyValuePair<string, float> v in body.Own)
				values[v.Key] = v.Value;
			return values;
		}

		static string Key(string kit, string preset) => kit + "|" + preset;

		static Dictionary<string, float> ReadValues(XElement e, string name, string path)
		{
			var values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			foreach (XElement v in e.Elements("Value"))
			{
				string control = Required(v, "Name", path);
				string text = Required(v, "Value", path);
				if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || float.IsNaN(value) || float.IsInfinity(value))
					throw new InvalidDataException(path + ": " + name + " gives " + control + " the value " + text + ", which is no number");
				values[control] = value;
			}
			return values;
		}

		static string Required(XElement e, string attribute, string path)
		{
			string v = (string)e.Attribute(attribute);
			if (string.IsNullOrWhiteSpace(v))
				throw new InvalidDataException(path + ": a " + e.Name + " has no " + attribute);
			return v.Trim();
		}

		/// <summary>One character built by the character creator.</summary>
		public sealed class Body
		{
			public string Character;
			public string Kit;
			public string Preset;
			public Dictionary<string, float> Own;
		}
	}
}

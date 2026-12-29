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
	/// &lt;/Appearance&gt;
	/// </code>
	/// Values left out are the character's own (see Presets). Used from the game's main thread only.
	/// </summary>
	public sealed class Appearance
	{
		readonly Dictionary<string, Dictionary<string, float>> m_bodies = new Dictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, SortedDictionary<string, Dictionary<string, float>>> m_presets = new Dictionary<string, SortedDictionary<string, Dictionary<string, float>>>(StringComparer.OrdinalIgnoreCase);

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

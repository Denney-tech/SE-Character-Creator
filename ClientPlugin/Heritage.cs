using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CharacterCreator
{
	/// <summary>
	/// The ethnicities to choose from (Heritage.xml in a kit's folder, written by tools/heritage.py). Each is a
	/// starting point for the face, skin, hair and eyes, and the range they stay in while it is chosen:
	/// <code>
	/// &lt;Group Id="1" Name="..." Hair="1 2 3" HairColours="Black,Brown" Eyes="1 2"&gt;
	///   &lt;Control Name="skin-tone" Start="0.1" Low="-0.5" High="0.6" /&gt;
	/// &lt;/Group&gt;
	/// </code>
	/// The choice is saved with a body as a number like any other; 0 is any ethnicity,
	/// with only the limits every body of the kit has: what sets women and men apart.
	/// </summary>
	public sealed class Heritage
	{
		public const string FileName = "Heritage.xml";

		/// <summary>The name the chosen group's Id is saved under.</summary>
		public const string Control = "heritage";

		readonly Dictionary<string, Range> m_ranges = new Dictionary<string, Range>(StringComparer.OrdinalIgnoreCase);
		readonly List<int> m_hair = new List<int>();
		readonly List<int> m_eyes = new List<int>();

		public int Id { get; private set; }

		public string Name { get; private set; }

		/// <summary>The names of its most common hair colours, the most typical first. Every colour can be chosen.</summary>
		public IReadOnlyList<string> HairColours { get; private set; } = Array.Empty<string>();

		/// <summary>Its most common eye colours, the most typical first. Every one can be chosen.</summary>
		public IReadOnlyList<int> EyeColours => m_eyes;

		public IReadOnlyDictionary<string, Range> Ranges => m_ranges;

		/// <summary>The kit's groups in their order; none when it has no such file. Throws on a malformed one.</summary>
		public static List<Heritage> Load(string folder)
		{
			var groups = new List<Heritage>();
			string path = Path.Combine(folder, FileName);
			if (!File.Exists(path))
				return groups;
			foreach (XElement e in XDocument.Load(path).Root.Elements("Group"))
			{
				var g = new Heritage
				{
					Id = (int)Number(e, "Id", path),
					Name = Text(e, "Name", path),
				};
				if (g.Id != 0)
				{
					g.HairColours = Text(e, "HairColours", path).Split(',');
					g.m_hair.AddRange(Text(e, "Hair", path).Split(' ').Select(int.Parse));
					g.m_eyes.AddRange(Text(e, "Eyes", path).Split(' ').Select(int.Parse));
				}
				foreach (XElement c in e.Elements("Control"))
				{
					bool limited = c.Attribute("Low") != null;
					if (limited && Number(c, "Low", path) > Number(c, "High", path))
						throw new InvalidDataException(path + ": " + g.Name + "'s range for " + Text(c, "Name", path) + " is the wrong way round");
					g.m_ranges.Add(Text(c, "Name", path), new Range
					{
						Start = c.Attribute("Start") != null ? Number(c, "Start", path) : (float?)null,
						Low = limited ? Number(c, "Low", path) : float.MinValue,
						High = limited ? Number(c, "High", path) : float.MaxValue,
					});
				}
				if (g.Id < 0 || groups.Exists(o => o.Id == g.Id))
					throw new InvalidDataException(path + ": " + g.Name + " needs an Id of its own, 0 or above");
				groups.Add(g);
			}
			return groups;
		}

		/// <summary>Adds hairstyles that name the group among their own.</summary>
		public void Join(IEnumerable<Look.Choice> hair) => m_hair.AddRange(hair.Where(c => c.Groups != null && c.Groups.Contains(Id) && !m_hair.Contains(c.Id)).Select(c => c.Id));

		/// <summary>The style of a control most typical for the group, or 0 when that doesn't matter.</summary>
		public int Typical(string control) => control == Look.Hair && m_hair.Count > 0 ? m_hair[0] : 0;

		/// <summary>Whether a style is among the group's: any is but for hairstyles, and no hair at all always is.</summary>
		public bool Allows(string control, int id) => id == 0 || Id == 0 || control != Look.Hair || m_hair.Contains(id);

		/// <summary>The value kept within the control's range.</summary>
		public float Within(string control, float value) =>
			m_ranges.TryGetValue(control, out Range r) ? Math.Max(r.Low, Math.Min(r.High, value)) : value;

		static string Text(XElement e, string attribute, string path)
		{
			string v = (string)e.Attribute(attribute);
			if (string.IsNullOrWhiteSpace(v))
				throw new InvalidDataException(path + ": a " + e.Name + " has no " + attribute);
			return v.Trim();
		}

		static float Number(XElement e, string attribute, string path) =>
			float.TryParse(Text(e, attribute, path), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
				? v : throw new InvalidDataException(path + ": a " + e.Name + "'s " + attribute + " is no number");

		public struct Range
		{
			public float? Start;    // where choosing the group puts it; null: it stays where it is
			public float Low;
			public float High;
		}
	}
}

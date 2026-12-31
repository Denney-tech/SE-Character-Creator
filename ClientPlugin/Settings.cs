using System;
using System.Globalization;

namespace CharacterCreator
{
	/// <summary>
	/// What the plugin does. Defaults for now; the environment variable CHARACTER_CREATOR overrides them for headless
	/// comparisons, as "posture=0.5,stance=1,clips=1,neck=1,armik=1,legik=1,contact=1,gap=0.006,hair=1,bake=1,off=0".
	/// </summary>
	public sealed class Settings
	{
		public const string EnvironmentVariable = "CHARACTER_CREATOR";
		public const string ClipsVariable = "CHARACTER_CREATOR_CLIPS";

		public bool Enabled = true;
		public bool Neck = true;
		public double Posture = 0.5;   // share of the chest's forward bend taken out
		public bool Stance = true;     // without the space suit a body stands upright, not as if it carried one
		public bool Clips = true;      // ... and moves with our clips where there are some
		public bool ArmIk = true;
		public bool LegIk = true;
		public bool Contact = true;
		public double Gap = 0.006;     // m between arm and leg skin after the contact step
		public bool Hair = true;       // long hair swings and lies on the body
		public bool Bake = true;       // draw our characters with models baked from their presets

		/// <summary>A mod's folder to read clips from when no character says which mod it is of (headless comparisons); else null.</summary>
		public string ClipsFrom;

		public static Settings Load()
		{
			var s = new Settings { ClipsFrom = Environment.GetEnvironmentVariable(ClipsVariable) };
			string text = Environment.GetEnvironmentVariable(EnvironmentVariable);
			if (string.IsNullOrWhiteSpace(text))
				return s;
			foreach (string item in text.Split(','))
			{
				string[] kv = item.Split('=');
				if (kv.Length != 2 || !double.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || double.IsInfinity(v))
					continue;
				switch (kv[0].Trim().ToLowerInvariant())
				{
					case "off":
						s.Enabled = v == 0;
						break;
					case "neck":
						s.Neck = v != 0;
						break;
					case "posture":
						s.Posture = v;
						break;
					case "stance":
						s.Stance = v != 0;
						break;
					case "clips":
						s.Clips = v != 0;
						break;
					case "armik":
						s.ArmIk = v != 0;
						break;
					case "legik":
						s.LegIk = v != 0;
						break;
					case "contact":
						s.Contact = v != 0;
						break;
					case "gap":
						s.Gap = v;
						break;
					case "hair":
						s.Hair = v != 0;
						break;
					case "bake":
						s.Bake = v != 0;
						break;
				}
			}
			return s;
		}

		public override string ToString() => string.Format(
			CultureInfo.InvariantCulture,
			"{0}, neck {1}, posture {2}, stance {9}, clips {10}, arm IK {3}, leg IK {4}, contact {5} (gap {6} m), hair {7}, baked models {8}",
			OnOff(Enabled),
			OnOff(Neck),
			Posture,
			OnOff(ArmIk),
			OnOff(LegIk),
			OnOff(Contact),
			Gap,
			OnOff(Hair),
			OnOff(Bake),
			OnOff(Stance),
			OnOff(Clips));

		static string OnOff(bool b) => b ? "on" : "off";
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.Game.World;
using VRage.Game;
using VRage.Utils;

namespace CharacterCreator
{
	/// <summary>
	/// Mods that add styles to the kits of another: one with a folder CharacterCreator\Extras\&lt;kit&gt;\ holding a Look.xml
	/// of more choices. A world uses those of all its mods.
	/// </summary>
	public static class AddOns
	{
		public const string Folder = "Extras";

		/// <summary>The roots of this world's mods with styles or clothes to add, in the world's order.</summary>
		public static List<string> Find()
		{
			var found = new List<string>();
			foreach (MyObjectBuilder_Checkpoint.ModItem mod in MySession.Static?.Mods ?? new List<MyObjectBuilder_Checkpoint.ModItem>())
			{
				try
				{
					string root = mod.GetModContext()?.ModPath;
					if (string.IsNullOrEmpty(root))
						continue;
					string ours = Path.Combine(root, Presets.Folder);
					if (Directory.Exists(Path.Combine(ours, Folder)) || File.Exists(Path.Combine(ours, Clothes.Folder, Clothes.FileName)))
						found.Add(root);
				}
				catch (Exception e)
				{
					MyLog.Default.WriteLine("CharacterCreator: could not look for more styles in the mod " + mod.FriendlyName + ": " + e.Message);
				}
			}
			return found;
		}

		/// <summary>
		/// Adds each mod's styles for a kit to its look. One that can't be read, or was made for another version of the kit, is
		/// left out whole and logged: the character then does without it.
		/// </summary>
		public static void Join(Look look, string kit, string order, IEnumerable<string> mods)
		{
			foreach (string root in mods)
			{
				string folder = Path.Combine(root, Presets.Folder, Folder, kit);
				if (!File.Exists(Path.Combine(folder, Look.FileName)))
					continue;
				try
				{
					Look more = Look.Load(folder);
					if (more.Order != order)
						throw new InvalidDataException("it was made for another version of the kit " + kit);
					look.Join(more);
				}
				catch (Exception e)
				{
					MyLog.Default.WriteLine("CharacterCreator: the styles in " + folder + " are left out: " + e.Message);
				}
			}
		}
	}
}

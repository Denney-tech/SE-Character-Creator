using System;
using System.Collections.Generic;
using System.IO;
using VRage.FileSystem;

namespace CharacterCreator
{
	/// <summary>An outfit as a kit's body is baked with it: the pieces there are for it, or the suit's model.</summary>
	public sealed class Dress
	{
		public static readonly Dress None = new Dress(null, new List<Clothes.Worn>(), new List<Emblem>());

		Dress(string suit, List<Clothes.Worn> worn, List<Emblem> emblems)
		{
			Emblems = emblems;
			Suit = suit;
			Worn = worn;
		}

		/// <summary>The model file of the game's suit; null: not worn.</summary>
		public string Suit { get; }

		/// <summary>The clothes, innermost first; none under the suit, which hides them.</summary>
		public List<Clothes.Worn> Worn { get; }

		/// <summary>What lies on the clothes.</summary>
		public List<Emblem> Emblems { get; }

		public bool IsBare => Suit == null && Worn.Count == 0;

		/// <summary>What of an outfit this kit's body can wear in this world.</summary>
		public static Dress For(Kit kit, Clothes clothes, Outfit outfit, Dye.Colours own)
		{
			if (outfit == null)
				return None;
			string suit = outfit.Suit ? SuitFile(kit) : null;
			return suit != null ? new Dress(suit, new List<Clothes.Worn>(), new List<Emblem>()) : new Dress(null, clothes.On(kit, outfit.Pieces, outfit, own), Emblem.For(outfit, own));
		}

		/// <summary>Whether there is a suit for a kit's body.</summary>
		public static bool HasSuit(Kit kit) => SuitFile(kit) != null;

		/// <summary>The game's own suit model for a kit; null when the game doesn't have it.</summary>
		static string SuitFile(Kit kit)
		{
			string folder = Path.Combine(MyFileSystem.ContentPath, "Models", "Characters", "Astronaut");
			if (!string.Equals(kit.Look.Base, "Male", StringComparison.OrdinalIgnoreCase))
				folder = Path.Combine(folder, "Female");
			string file = Path.Combine(folder, "SE_astronaut_LOD0.mwm");
			return File.Exists(file) ? file : null;
		}
	}
}

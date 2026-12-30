using System;
using System.Collections.Generic;

namespace CharacterCreator
{
	/// <summary>
	/// What a character has on: the space suit or not, and the clothes, by Id. The clothes stay chosen while the suit hides them.
	/// Says nothing of where or by whom it is changed: that is up to the screens. Used from the game's main thread only.
	/// </summary>
	public sealed class Outfit
	{
		/// <summary>The latest chosen first: where two take the same slot, the first is worn (see Clothes.On).</summary>
		public readonly List<string> Pieces = new List<string>();

		public bool Suit;

		public Outfit Copy()
		{
			var copy = new Outfit { Suit = Suit };
			copy.Pieces.AddRange(Pieces);
			return copy;
		}

		/// <summary>Puts a piece on and takes off whatever else is in its slots.</summary>
		public void PutOn(Clothes clothes, Clothes.Piece piece)
		{
			foreach (string slot in piece.Slots)
				TakeOff(clothes, slot);
			Pieces.Insert(0, piece.Id);
		}

		/// <summary>Takes off what is in a slot. Pieces of a mod that isn't loaded stay: they come back with it.</summary>
		public void TakeOff(Clothes clothes, string slot) => Pieces.RemoveAll(id => clothes.Find(id)?.Takes(slot) == true);

		public bool Same(Outfit other)
		{
			if (other == null || Suit != other.Suit || Pieces.Count != other.Pieces.Count)
				return false;
			return new HashSet<string>(Pieces, StringComparer.OrdinalIgnoreCase).SetEquals(other.Pieces);
		}
	}
}

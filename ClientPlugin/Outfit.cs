using System;
using System.Collections.Generic;
using System.Linq;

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

		/// <summary>The faction's emblem on the clothes: by place the style (see Emblem).</summary>
		public readonly SortedDictionary<string, string> Emblems = new SortedDictionary<string, string>(StringComparer.Ordinal);

		public bool Suit;

		readonly SortedDictionary<string, SortedDictionary<string, string>> m_colours = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

		/// <summary>The chosen colours by piece and zone (see Dye). Those of pieces that aren't worn stay: they come back with them.</summary>
		public IEnumerable<KeyValuePair<string, SortedDictionary<string, string>>> Colours => m_colours;

		public Outfit Copy()
		{
			var copy = new Outfit { Suit = Suit };
			copy.Take(this);
			return copy;
		}

		/// <summary>Becomes the same as another.</summary>
		public void Take(Outfit other)
		{
			Suit = other.Suit;
			Pieces.Clear();
			Pieces.AddRange(other.Pieces);
			Emblems.Clear();
			foreach (KeyValuePair<string, string> e in other.Emblems)
				Emblems.Add(e.Key, e.Value);
			m_colours.Clear();
			foreach (KeyValuePair<string, SortedDictionary<string, string>> c in other.m_colours)
				m_colours.Add(c.Key, new SortedDictionary<string, string>(c.Value, StringComparer.Ordinal));
		}

		/// <summary>What was chosen for a zone of a piece; null: nothing.</summary>
		public string Colour(string piece, string zone) =>
			m_colours.TryGetValue(piece, out SortedDictionary<string, string> zones) && zones.TryGetValue(zone, out string choice) ? choice : null;

		/// <summary>Chooses for a zone; null takes the choice back.</summary>
		public void SetColour(string piece, string zone, string choice)
		{
			if (!m_colours.TryGetValue(piece, out SortedDictionary<string, string> zones))
			{
				if (choice == null)
					return;
				m_colours.Add(piece, zones = new SortedDictionary<string, string>(StringComparer.Ordinal));
			}
			if (choice != null)
				zones[zone] = choice;
			else
				zones.Remove(zone);
			if (zones.Count == 0)
				m_colours.Remove(piece);
		}

		/// <summary>Puts a piece on and takes off whatever else is in its slots. What is worn by default needs no more than that.</summary>
		public void PutOn(Clothes clothes, Clothes.Piece piece)
		{
			foreach (string slot in piece.Slots)
				TakeOff(clothes, slot);
			if (!piece.IsDefault)
				Pieces.Insert(0, piece.Id);
		}

		/// <summary>Takes off what is in a slot. Pieces of a mod that isn't loaded stay: they come back with it.</summary>
		public void TakeOff(Clothes clothes, string slot) => Pieces.RemoveAll(id => clothes.Find(id)?.Takes(slot) == true);

		/// <summary>Whether both look the same on a kit's body: the order counts only between pieces that share a slot, where the first is worn, and
		/// the colours of what isn't worn don't count.</summary>
		public bool Same(Clothes clothes, Kit kit, Outfit other)
		{
			if (other == null || Suit != other.Suit || Pieces.Count != other.Pieces.Count || !Emblems.SequenceEqual(other.Emblems))
				return false;
			List<int> there = Pieces.ConvertAll(id => other.Pieces.FindIndex(o => string.Equals(o, id, StringComparison.OrdinalIgnoreCase)));
			if (there.Contains(-1) || !Pieces.TrueForAll(p => SameColours(p, other)))
				return false;
			if (!clothes.On(kit, Pieces, all: true).Where(w => w.Piece.IsDefault).All(w => SameColours(w.Piece.Id, other)))
				return false;
			for (int i = 0; i < Pieces.Count; i++)
			{
				Clothes.Piece piece = clothes.Find(Pieces[i]);
				for (int j = i + 1; piece != null && j < Pieces.Count; j++)
				{
					if (there[j] < there[i] && clothes.Find(Pieces[j])?.Slots.Any(piece.Takes) == true)
						return false;
				}
			}
			return true;
		}

		bool SameColours(string piece, Outfit other)
		{
			bool any = m_colours.TryGetValue(piece, out SortedDictionary<string, string> mine);
			if (other.m_colours.TryGetValue(piece, out SortedDictionary<string, string> theirs) != any)
				return false;
			return !any || (mine.Count == theirs.Count && mine.All(c => theirs.TryGetValue(c.Key, out string choice) && choice == c.Value));
		}
	}
}

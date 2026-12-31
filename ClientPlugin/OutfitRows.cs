using System;
using System.Collections.Generic;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// The choice of what is worn, a list per slot, for any screen: it changes an Outfit and tells the screen. The slots are those of
	/// the pieces there are, so a mod can bring others.
	/// </summary>
	public sealed class OutfitRows
	{
		public const float RowHeight = 0.05f;
		public const int Pause = 250;           // each outfit is a new model, so one per pause of the keys, not one per step
		const float ListAt = 0.13f;
		const float ButtonWidth = 0.09f;

		/// <summary>In this order, and by these names; a mod's own slots follow by theirs.</summary>
		static readonly string[] s_slots = { "Top", "Coat", "Armour", "Bottoms", "Gloves", "Boots" };
		static readonly string[] s_labels = { "Top", "Coat", "Over it", "Legs", "Gloves", "Shoes" };

		static readonly string[] s_offOn = { "Off", "On" };

		readonly Clothes m_clothes;
		readonly Outfit m_outfit;
		readonly bool m_suitAllowed;
		readonly Action m_changed;
		readonly Vector2 m_middle;
		readonly List<Row> m_rows = new List<Row>();
		MyGuiControlCombobox m_suit;
		MyGuiControlLabel m_note;

		/// <summary>suitAllowed: whether the space suit may be put on or taken off here. middle: where a piece's colours open, on the screen.</summary>
		public OutfitRows(Kit kit, Outfit outfit, bool suitAllowed, Action changed, Vector2 middle)
		{
			m_clothes = Bodies.ClothesFor(kit);
			m_outfit = outfit;
			m_suitAllowed = suitAllowed;
			m_changed = changed;
			m_middle = middle;
			var bySlot = new Dictionary<string, List<Clothes.Piece>>(StringComparer.OrdinalIgnoreCase);
			foreach (Clothes.Piece p in m_clothes.Pieces)
			{
				if (!p.Fits(kit, out _))
					continue;
				foreach (string slot in p.Slots)
				{
					if (!bySlot.TryGetValue(slot, out List<Clothes.Piece> there))
						bySlot.Add(slot, there = new List<Clothes.Piece>());
					there.Add(p);
				}
			}
			var slots = new List<string>(bySlot.Keys);
			slots.Sort((a, b) => Place(a) != Place(b) ? Place(a).CompareTo(Place(b)) : StringComparer.OrdinalIgnoreCase.Compare(a, b));
			foreach (string slot in slots)
			{
				List<Clothes.Piece> pieces = bySlot[slot];
				pieces.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Label, b.Label));
				m_rows.Add(new Row { Slot = slot, Pieces = pieces });
			}
		}

		public float Height => (m_rows.Count + 2) * RowHeight;

		/// <summary>Whether a kit has any clothes in this world.</summary>
		public static bool Any(Kit kit)
		{
			foreach (Clothes.Piece p in Bodies.ClothesFor(kit).Pieces)
			{
				if (p.Fits(kit, out _))
					return true;
			}
			return false;
		}

		/// <summary>Adds the lists, from this corner down.</summary>
		public void AddTo(MyGuiControls controls, Vector2 corner, float width)
		{
			m_suit = List(0, "Space suit", s_offOn, m_suitAllowed ? "The game's own suit, fitted to this body. It hides the clothes." : "The suit can only be changed at a medical room or a locker.");
			m_suit.Enabled = m_suitAllowed;
			m_suit.ItemSelected += () =>
			{
				bool on = m_suit.GetSelectedKey() == 1;
				if (on == m_outfit.Suit)
					return;
				m_outfit.Suit = on;
				Changed();
			};
			for (int i = 0; i < m_rows.Count; i++)
			{
				Row row = m_rows[i];
				var names = new List<string> { "Nothing" };
				names.AddRange(row.Pieces.ConvertAll(p => p.Slots.Length > 1 ? p.Label + " (" + Others(p, row.Slot) + ")" : p.Label));
				row.List = List(i + 1, Label(row.Slot), names, null);
				row.List.ItemSelected += () => Pick(row);
				row.Colours = CharacterPanel.Button(new Vector2(corner.X + width - (ButtonWidth / 2), row.List.Position.Y), "Colours", "Change the colours of what is worn here", b => Colour(row));
				row.Colours.CustomStyle = CharacterPanel.TabStyle(new Vector2(ButtonWidth, 0.036f));
				controls.Add(row.Colours);
			}
			m_note = new MyGuiControlLabel(corner + new Vector2(0, ((m_rows.Count + 1) * RowHeight) + (RowHeight / 2)), text: string.Empty, textScale: 0.65f);
			controls.Add(m_note);
			Show();

			MyGuiControlCombobox List(int at, string label, IReadOnlyList<string> names, string tip)
			{
				float y = corner.Y + (at * RowHeight) + (RowHeight / 2);
				controls.Add(new MyGuiControlLabel(new Vector2(corner.X, y), text: label));
				var list = new StepList(new Vector2(corner.X + ListAt, y), new Vector2(width - ListAt - ButtonWidth - 0.008f, 0.04f), openItems: 12) { Pause = Pause };
				if (tip != null)
					list.SetToolTip(tip);
				for (int i = 0; i < names.Count; i++)
					list.AddItem(i, names[i], sort: false);
				controls.Add(list);
				return list;
			}
		}

		/// <summary>Shows what the outfit has on, after a change from outside.</summary>
		public void Show()
		{
			m_suit.SelectItemByKey(m_outfit.Suit ? 1 : 0, sendEvent: false);
			foreach (Row row in m_rows)
			{
				int worn = Worn(row);
				row.List.SelectItemByKey(worn, sendEvent: false);
				row.Colours.Enabled = worn > 0 && row.Pieces[worn - 1].Zones.Count > 0;
			}
			m_note.Text = m_outfit.Suit ? "The clothes are under the suit. They show once it is off." : string.Empty;
		}

		static int Place(string slot)
		{
			int i = Array.FindIndex(s_slots, s => string.Equals(s, slot, StringComparison.OrdinalIgnoreCase));
			return i < 0 ? s_slots.Length : i;
		}

		static string Label(string slot) => Place(slot) < s_slots.Length ? s_labels[Place(slot)] : slot;

		static string Others(Clothes.Piece p, string slot)
		{
			var others = new List<string>();
			foreach (string s in p.Slots)
			{
				if (!string.Equals(s, slot, StringComparison.OrdinalIgnoreCase))
					others.Add(Label(s).ToLowerInvariant());
			}
			return "also " + string.Join(", ", others);
		}

		/// <summary>The row's entry that is worn: 0 for nothing, then its pieces. The first of the outfit's counts, as when it is baked.</summary>
		int Worn(Row row)
		{
			foreach (string id in m_outfit.Pieces)
			{
				int i = row.Pieces.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
				if (i >= 0)
					return i + 1;
			}
			return 0;
		}

		void Pick(Row row)
		{
			int picked = (int)row.List.GetSelectedKey();
			if (picked == Worn(row))
				return;
			if (picked == 0)
				m_outfit.TakeOff(m_clothes, row.Slot);
			else
				m_outfit.PutOn(m_clothes, row.Pieces[picked - 1]);
			Changed();
		}

		void Colour(Row row)
		{
			int worn = Worn(row);
			if (worn > 0)
				MyGuiSandbox.AddScreen(new ColourScreen(m_middle, row.Pieces[worn - 1], m_outfit, Changed));
		}

		void Changed()
		{
			Show();
			m_changed();
		}

		sealed class Row
		{
			public string Slot;
			public List<Clothes.Piece> Pieces;
			public MyGuiControlCombobox List;
			public MyGuiControlButton Colours;
		}
	}
}

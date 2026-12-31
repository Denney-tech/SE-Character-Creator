using System;
using System.Collections.Generic;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// The colours of one piece of clothing, over the screen it is chosen on: a list for each of its zones, and sliders to mix a
	/// colour for the one chosen last. The outfit changes at once, and whoever opened this is told when the controls come to rest.
	/// </summary>
	public sealed class ColourScreen : MyGuiScreenBase
	{
		const float Left = 0.035f;
		const float Top = 0.085f;
		const float RowHeight = 0.048f;
		const float ListAt = 0.15f;
		const float ListWidth = 0.2f;
		const int RestMilliseconds = 200;
		const string Own = "own";
		const string Made = "";

		readonly Clothes.Piece m_piece;
		readonly Outfit m_outfit;
		readonly Action m_changed;
		readonly Dye.Colours m_colours;
		readonly List<Row> m_rows = new List<Row>();
		readonly NumberSlider[] m_sliders = new NumberSlider[3];
		readonly MyGuiControlLabel[] m_numbers = new MyGuiControlLabel[3];
		MyGuiControlLabel m_mixing;
		Row m_mixed;            // whose colour the sliders are
		bool m_filling;
		int? m_changedAt;

		internal ColourScreen(Vector2 middle, Clothes.Piece piece, Outfit outfit, Action changed)
			: base(middle, MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.46f, Top + ((piece.Zones.Count + 4) * RowHeight) + 0.1f))
		{
			m_piece = piece;
			m_outfit = outfit;
			m_changed = changed;
			m_colours = OwnBody.ColoursOf(MySession.Static?.LocalCharacter);
			CanHideOthers = false;
			// The game draws what is under a screen that has the focus only if it fades it, and what is under this one draws the
			// character. The fade can't be seen: it would change the colours.
			EnabledBackgroundFade = true;
			m_backgroundFadeColor = Color.Transparent;
			CloseButtonEnabled = true;
			RecreateControls(constructor: true);
		}

		public override string GetFriendlyName() => "CharacterCreatorColourScreen";

		public override bool Update(bool hasFocus)
		{
			if (m_changedAt.HasValue && Environment.TickCount - m_changedAt.Value > RestMilliseconds && !VRage.Input.MyInput.Static.IsLeftMousePressed())
				Settle();
			return base.Update(hasFocus);
		}

		public override void RecreateControls(bool constructor)
		{
			base.RecreateControls(constructor);
			m_rows.Clear();
			Vector2 corner = -Size.Value / 2;
			Controls.Add(new MyGuiControlLabel(new Vector2(0, corner.Y + 0.035f), text: m_piece.Label, font: "ScreenCaption", originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER));
			float y = corner.Y + Top;
			foreach (Clothes.Zone zone in m_piece.Zones)
			{
				var row = new Row { Zone = zone, Choices = ChoicesFor(zone) };
				Controls.Add(new MyGuiControlLabel(new Vector2(corner.X + Left, y), text: zone.Label));
				row.List = new StepList(new Vector2(corner.X + ListAt, y), new Vector2(ListWidth, 0.04f), openItems: 12);
				for (int i = 0; i < row.Choices.Count; i++)
					row.List.AddItem(i, row.Choices[i].Value, sort: false);
				string now = m_outfit.Colour(m_piece.Id, zone.Id) ?? Made;
				int at = row.Choices.FindIndex(c => c.Key == (Dye.Parse(now).HasValue ? Own : now));
				row.List.SelectItemByKey(Math.Max(0, at), sendEvent: false);
				row.List.ItemSelected += () => Pick(row);
				row.Box = new ColourBox(new Vector2(corner.X + ListAt + ListWidth + 0.012f, y), new Vector2(0.03f, 0.03f));
				Controls.Add(row.List);
				Controls.Add(row.Box);
				m_rows.Add(row);
				Show(row);
				y += RowHeight;
			}
			m_mixing = new MyGuiControlLabel(new Vector2(corner.X + Left, y), text: string.Empty, textScale: 0.7f);
			Controls.Add(m_mixing);
			y += 0.8f * RowHeight;
			string[] labels = { "Hue", "Saturation", "Brightness" };
			for (int i = 0; i < 3; i++)
			{
				float scale = i == 0 ? 1 : 100;
				Controls.Add(new MyGuiControlLabel(new Vector2(corner.X + Left, y), text: labels[i]));
				m_sliders[i] = new NumberSlider(new Vector2(corner.X + ListAt, y), 0, i == 0 ? 360 : 1, ListWidth, 0, whole: false, label: labels[i], shown: v => v * scale, value: n => n / scale) { ValueChanged = s => Mix() };
				m_numbers[i] = new MyGuiControlLabel(new Vector2(corner.X + ListAt + ListWidth + 0.055f, y), text: string.Empty, originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
				Controls.Add(m_sliders[i]);
				Controls.Add(m_numbers[i]);
				y += 0.8f * RowHeight;
			}
			TakeUp(m_rows.Find(r => Chosen(r) == Own));
			float bottom = -corner.Y - 0.05f;
			Controls.Add(CharacterPanel.Button(new Vector2(-0.1f, bottom), "Done", null, b => CloseScreen()));
			Controls.Add(CharacterPanel.Button(new Vector2(0.1f, bottom), "As made", "Every part in the colour it came in", b => Reset()));
			FocusedControl = m_rows.Count > 0 ? m_rows[0].List : null;
		}

		protected override void OnClosed()
		{
			Settle();
			base.OnClosed();
		}

		/// <summary>What the list of a zone offers: what is saved for it (see Dye), and its name.</summary>
		static List<KeyValuePair<string, string>> ChoicesFor(Clothes.Zone zone)
		{
			var all = new List<KeyValuePair<string, string>> { Choice(Made, "As made") };
			if (zone.Kind == Clothes.KindCloth || zone.Kind == Clothes.KindPlate)
			{
				all.Add(Choice(Own, "Mix a colour"));
				all.Add(Choice(Dye.Suit, "My suit's colour"));
				all.Add(Choice(Dye.Faction, "My faction's colour"));
				all.Add(Choice(Dye.FactionIcon, "My faction's icon colour"));
			}
			if (zone.Kind != Clothes.KindCloth)
			{
				foreach (Dye.Tone t in zone.Kind == Clothes.KindLeather ? Dye.Leathers : Dye.Metals)
					all.Add(Choice(t.Name, t.Label));
			}
			return all;

			KeyValuePair<string, string> Choice(string saved, string label) => new KeyValuePair<string, string>(saved, label);
		}

		static string Chosen(Row row) => row.Choices[(int)row.List.GetSelectedKey()].Key;

		/// <summary>The colour a zone has now: the one chosen, or its own.</summary>
		int Now(Row row) => Dye.Resolve(row.Zone, m_outfit.Colour(m_piece.Id, row.Zone.Id), m_colours, out Dye.Paint p) ? p.Rgb : row.Zone.Colour;

		void Show(Row row)
		{
			int rgb = Now(row);
			row.Box.Colour = new[] { (rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f };
		}

		void Pick(Row row)
		{
			string choice = Chosen(row);
			if (choice == Own)
				choice = Dye.Write(Now(row));       // starts from what it is
			m_outfit.SetColour(m_piece.Id, row.Zone.Id, choice == Made ? null : choice);
			Show(row);
			TakeUp(Chosen(row) == Own ? row : m_mixed == row ? m_rows.Find(r => Chosen(r) == Own) : m_mixed);
			m_changedAt = Environment.TickCount;
		}

		/// <summary>Gives the sliders to a zone; null: there is none to mix for.</summary>
		void TakeUp(Row row)
		{
			m_mixed = row;
			m_mixing.Text = row != null ? "Colour of: " + row.Zone.Label : m_rows.Exists(r => r.Choices.Exists(c => c.Key == Own)) ? "Choose \"Mix a colour\" to use the sliders." : string.Empty;
			m_filling = true;
			Paint.Hsb(row == null ? 0 : Now(row), out float hue, out float saturation, out float brightness);
			var values = new[] { hue, saturation, brightness };
			for (int i = 0; i < 3; i++)
			{
				m_sliders[i].Enabled = row != null;
				m_sliders[i].Value = values[i];
			}
			m_filling = false;
			ShowNumbers();
		}

		void ShowNumbers()
		{
			for (int i = 0; i < 3; i++)
				m_numbers[i].Text = m_mixed == null ? string.Empty : i == 0 ? (int)Math.Round(m_sliders[i].Value) + "\u00B0" : (int)Math.Round(100 * m_sliders[i].Value) + "%";
		}

		void Mix()
		{
			if (m_filling || m_mixed == null)
				return;
			Paint.Rgb(m_sliders[0].Value, m_sliders[1].Value, m_sliders[2].Value, out float r, out float g, out float b);
			m_outfit.SetColour(m_piece.Id, m_mixed.Zone.Id, Dye.Write(((int)Math.Round(255 * r) << 16) | ((int)Math.Round(255 * g) << 8) | (int)Math.Round(255 * b)));
			Show(m_mixed);
			ShowNumbers();
			m_changedAt = Environment.TickCount;
		}

		void Reset()
		{
			foreach (Row row in m_rows)
			{
				m_outfit.SetColour(m_piece.Id, row.Zone.Id, null);
				row.List.SelectItemByKey(0, sendEvent: false);
				Show(row);
			}
			TakeUp(null);
			m_changedAt = Environment.TickCount;
		}

		void Settle()
		{
			if (!m_changedAt.HasValue)
				return;
			m_changedAt = null;
			m_changed();
		}

		sealed class Row
		{
			public Clothes.Zone Zone;
			public List<KeyValuePair<string, string>> Choices;
			public StepList List;
			public ColourBox Box;
		}
	}
}

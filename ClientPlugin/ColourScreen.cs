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
	/// The colours of one piece of clothing, over the screen it is chosen on: for each of its zones a list, and sliders of its own to
	/// mix a colour where any will do. The outfit changes at once, and whoever opened this is told when the controls come to rest.
	/// </summary>
	public sealed class ColourScreen : MyGuiScreenBase
	{
		const float Left = 0.035f;
		const float Top = 0.085f;
		const float RowHeight = 0.045f;
		const float SliderHeight = 0.034f;
		const float Between = 0.012f;
		const float ListAt = 0.15f;
		const float ListWidth = 0.2f;
		const int RestMilliseconds = 200;
		const string Own = "own";
		const string Made = "";

		static readonly string[] s_labels = { "Hue", "Saturation", "Brightness" };

		readonly Clothes.Piece m_piece;
		readonly Outfit m_outfit;
		readonly Action m_changed;
		readonly CharacterPanel m_view;
		readonly Dye.Colours m_colours;
		readonly List<Row> m_rows = new List<Row>();
		bool m_filling;
		int? m_changedAt;

		/// <summary>view: the screen below, when it shows the character, which can then be turned and zoomed from here too.</summary>
		internal ColourScreen(Vector2 middle, Clothes.Piece piece, Outfit outfit, Action changed, CharacterPanel view = null)
			: base(middle, MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.46f, Top + Height(piece) + 0.09f))
		{
			m_piece = piece;
			m_outfit = outfit;
			m_changed = changed;
			m_view = view;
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

		public override void HandleInput(bool receivedFocusInThisUpdate)
		{
			base.HandleInput(receivedFocusInThisUpdate);
			m_view?.Watch(!IsMouseOver() && m_lastHandlingControl == null);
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
				Select(row);
				row.List.ItemSelected += () => Pick(row);
				row.Box = new ColourBox(new Vector2(corner.X + ListAt + ListWidth + 0.012f, y), new Vector2(0.03f, 0.03f));
				Controls.Add(row.List);
				Controls.Add(row.Box);
				y += RowHeight;
				for (int i = 0; i < 3 && IsMixed(zone); i++)
				{
					float scale = i == 0 ? 1 : 100;
					Controls.Add(new MyGuiControlLabel(new Vector2(corner.X + Left + 0.015f, y), text: s_labels[i], textScale: 0.7f));
					row.Sliders[i] = new NumberSlider(new Vector2(corner.X + ListAt, y), 0, i == 0 ? 360 : 1, ListWidth, 0, whole: false, label: zone.Label + ": " + s_labels[i], shown: v => v * scale, value: n => n / scale)
					{
						ValueChanged = s => Mix(row),
					};
					row.Numbers[i] = new MyGuiControlLabel(new Vector2(corner.X + ListAt + ListWidth + 0.055f, y), text: string.Empty, textScale: 0.7f, originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
					Controls.Add(row.Sliders[i]);
					Controls.Add(row.Numbers[i]);
					y += SliderHeight;
				}
				y += Between;
				m_rows.Add(row);
				Show(row);
			}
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

		/// <summary>Whether a zone can have any colour, so gets sliders. Leather and bare metal come in their tones only.</summary>
		static bool IsMixed(Clothes.Zone zone) => zone.Kind == Clothes.KindCloth || zone.Kind == Clothes.KindPlate;

		static float Height(Clothes.Piece piece)
		{
			float height = 0;
			foreach (Clothes.Zone zone in piece.Zones)
				height += RowHeight + Between + (IsMixed(zone) ? 3 * SliderHeight : 0);
			return height;
		}

		/// <summary>What the list of a zone offers: what is saved for it (see Dye), and its name.</summary>
		static List<KeyValuePair<string, string>> ChoicesFor(Clothes.Zone zone)
		{
			var all = new List<KeyValuePair<string, string>> { Choice(Made, "As made") };
			if (IsMixed(zone))
			{
				all.Add(Choice(Own, "Mixed below"));
				all.Add(Choice(Dye.Suit, "My suit's colour"));
				all.Add(Choice(Dye.Faction, "My faction's colour"));
			}
			if (zone.Kind != Clothes.KindCloth)
			{
				foreach (Dye.Tone t in zone.Kind == Clothes.KindLeather ? Dye.Leathers : Dye.Metals)
					all.Add(Choice(t.Name, t.Label));
			}
			return all;

			KeyValuePair<string, string> Choice(string saved, string label) => new KeyValuePair<string, string>(saved, label);
		}

		/// <summary>The colour a zone has now: the one chosen, or its own.</summary>
		int Now(Row row) => Dye.Resolve(row.Zone, m_outfit.Colour(m_piece.Id, row.Zone.Id), m_colours, out Dye.Paint p) ? p.Rgb : row.Zone.Colour;

		/// <summary>Shows a zone's colour, on its sliders too unless it comes from them: black has no hue to show.</summary>
		void Show(Row row, bool mixing = false)
		{
			int rgb = Now(row);
			row.Box.Colour = new[] { (rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f };
			if (row.Sliders[0] == null)
				return;
			if (!mixing)
			{
				m_filling = true;
				Paint.Hsb(rgb, out float hue, out float saturation, out float brightness);
				row.Sliders[0].Value = hue;
				row.Sliders[1].Value = saturation;
				row.Sliders[2].Value = brightness;
				m_filling = false;
			}
			row.Numbers[0].Text = (int)Math.Round(row.Sliders[0].Value) + "\u00B0";
			row.Numbers[1].Text = (int)Math.Round(100 * row.Sliders[1].Value) + "%";
			row.Numbers[2].Text = (int)Math.Round(100 * row.Sliders[2].Value) + "%";
		}

		/// <summary>Selects what is chosen for a zone in its list.</summary>
		void Select(Row row)
		{
			row.Chosen = m_outfit.Colour(m_piece.Id, row.Zone.Id);
			string now = row.Chosen ?? Made;
			row.List.SelectItemByKey(Math.Max(0, row.Choices.FindIndex(c => c.Key == (Dye.Parse(now).HasValue ? Own : now))), sendEvent: false);
		}

		void Pick(Row row)
		{
			string choice = row.Choices[(int)row.List.GetSelectedKey()].Key;
			if (choice == Own)
				choice = Dye.Write(Now(row));       // starts from what it is
			m_outfit.SetColour(m_piece.Id, row.Zone.Id, choice == Made ? null : choice);
			Show(row);
			m_changedAt = Environment.TickCount;
		}

		void Mix(Row row)
		{
			if (m_filling)
				return;
			Paint.Rgb(row.Sliders[0].Value, row.Sliders[1].Value, row.Sliders[2].Value, out float r, out float g, out float b);
			m_outfit.SetColour(m_piece.Id, row.Zone.Id, Dye.Write(((int)Math.Round(255 * r) << 16) | ((int)Math.Round(255 * g) << 8) | (int)Math.Round(255 * b)));
			row.List.SelectItemByKey(row.Choices.FindIndex(c => c.Key == Own), sendEvent: false);
			Show(row, mixing: true);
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
			m_changedAt = Environment.TickCount;
		}

		void Settle()
		{
			if (!m_changedAt.HasValue)
				return;
			m_changedAt = null;
			foreach (Row row in m_rows)
				row.Chosen = m_outfit.Colour(m_piece.Id, row.Zone.Id);
			m_changed();
			foreach (Row row in m_rows)
			{
				if (m_outfit.Colour(m_piece.Id, row.Zone.Id) == row.Chosen)
					continue;
				Select(row);        // it couldn't be saved, and was taken back
				Show(row);
			}
		}

		sealed class Row
		{
			public readonly NumberSlider[] Sliders = new NumberSlider[3];       // null: this zone has none
			public readonly MyGuiControlLabel[] Numbers = new MyGuiControlLabel[3];
			public Clothes.Zone Zone;
			public List<KeyValuePair<string, string>> Choices;
			public StepList List;
			public ColourBox Box;
			public string Chosen;       // in the outfit, when last looked at
		}
	}
}

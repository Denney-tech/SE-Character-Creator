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
	/// Where the faction's emblem is on the clothes, over the screen they are chosen on: a list of styles for each place. The outfit
	/// changes at once, and whoever opened this is told.
	/// </summary>
	public sealed class EmblemScreen : MyGuiScreenBase
	{
		const float Left = 0.035f;
		const float Top = 0.13f;
		const float RowHeight = 0.05f;
		const float ListAt = 0.15f;
		const float ListWidth = 0.2f;

		readonly Outfit m_outfit;
		readonly Action m_changed;
		readonly CharacterPanel m_view;
		readonly List<StepList> m_lists = new List<StepList>();

		/// <summary>view: the screen below, when it shows the character, which can then be turned and zoomed from here too.</summary>
		internal EmblemScreen(Vector2 middle, Outfit outfit, Action changed, CharacterPanel view = null)
			: base(middle, MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.42f, Top + (RowHeight * Emblem.Places.Length) + 0.07f))
		{
			m_outfit = outfit;
			m_changed = changed;
			m_view = view;
			CanHideOthers = false;
			EnabledBackgroundFade = true;                       // see ColourScreen: else the character isn't drawn
			m_backgroundFadeColor = Color.Transparent;
			CloseButtonEnabled = true;
			RecreateControls(constructor: true);
		}

		public override string GetFriendlyName() => "CharacterCreatorEmblemScreen";

		public override void HandleInput(bool receivedFocusInThisUpdate)
		{
			base.HandleInput(receivedFocusInThisUpdate);
			m_view?.Watch(!IsMouseOver() && m_lastHandlingControl == null);
		}

		public override void RecreateControls(bool constructor)
		{
			base.RecreateControls(constructor);
			m_lists.Clear();
			Vector2 corner = -Size.Value / 2;
			Controls.Add(new MyGuiControlLabel(new Vector2(0, corner.Y + 0.035f), text: "Faction emblem", font: "ScreenCaption", originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER));
			Dye.Colours own = OwnBody.ColoursOf(MySession.Static?.LocalCharacter);
			string note = string.IsNullOrEmpty(own.Icon) ? "You have no faction with an icon now. It shows once you do." : "Your faction's icon, in its colours, where there is cloth.";
			Controls.Add(new MyGuiControlLabel(new Vector2(0, corner.Y + 0.08f), text: note, textScale: 0.65f, originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER));
			for (int i = 0; i < Emblem.Places.Length; i++)
			{
				string place = Emblem.Places[i].Name;
				float y = corner.Y + Top + (i * RowHeight);
				Controls.Add(new MyGuiControlLabel(new Vector2(corner.X + Left, y), text: Emblem.Places[i].Label));
				var list = new StepList(new Vector2(corner.X + ListAt, y), new Vector2(ListWidth, 0.04f)) { Pause = OutfitRows.Pause };
				list.AddItem(0, "None", sort: false);
				for (int s = 0; s < Emblem.Styles.Length; s++)
					list.AddItem(s + 1, Emblem.Styles[s].Value, sort: false);
				list.ItemSelected += () => Pick(place, (int)list.GetSelectedKey());
				Controls.Add(list);
				m_lists.Add(list);
			}
			Show();
			Controls.Add(CharacterPanel.Button(new Vector2(0, -corner.Y - 0.05f), "Done", null, b => CloseScreen()));
			FocusedControl = m_lists[0];
		}

		void Pick(string place, int picked)
		{
			m_outfit.Emblems.TryGetValue(place, out string before);
			string style = picked > 0 ? Emblem.Styles[picked - 1].Key : null;
			if (style == before)
				return;
			if (style == null)
				m_outfit.Emblems.Remove(place);
			else
				m_outfit.Emblems[place] = style;
			m_changed();
			Show();         // after it: what couldn't be saved is taken back
		}

		void Show()
		{
			for (int i = 0; i < m_lists.Count; i++)
			{
				m_outfit.Emblems.TryGetValue(Emblem.Places[i].Name, out string now);
				m_lists[i].SelectItemByKey(1 + Array.FindIndex(Emblem.Styles, s => s.Key == now), sendEvent: false);
			}
		}
	}
}

using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// What the player's character wears, over the game's Character screen: a list per slot, the space suit, and outfits of the
	/// player's own. The character puts each change on at once, and goes back to the saved outfit when the screen closes without OK.
	/// </summary>
	public sealed class OutfitScreen : CharacterPanel
	{
		const float Left = 0.05f;
		const string Title = "Clothes";

		readonly Kit m_kit;
		readonly Appearance m_appearance;
		readonly Outfit m_outfit;
		OutfitRows m_rows;
		MyGuiControlCombobox m_picker;
		MyGuiControlButton m_deleteButton;
		string m_selected;          // the named outfit it is; null: none

		internal OutfitScreen(MyGuiScreenLoadInventory below, Kit kit, Appearance appearance)
			: base(below)
		{
			m_kit = kit;
			m_appearance = appearance;
			m_outfit = appearance.Outfit(kit.Name)?.Copy() ?? new Outfit();
			RecreateControls(constructor: true);
		}

		public override string GetFriendlyName() => "CharacterCreatorOutfitScreen";

		public override void RecreateControls(bool constructor)
		{
			base.RecreateControls(constructor);
			Vector2 size = Size.Value;
			Controls.Add(new MyGuiControlLabel(new Vector2(size.X / 2, 0.035f), text: Title, font: "ScreenCaption", originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER));

			const float presetRow = 0.1f;
			Controls.Add(new MyGuiControlLabel(new Vector2(Left, presetRow), text: "Outfit"));
			m_picker = new StepList(new Vector2(Left + 0.09f, presetRow), new Vector2(0.2f, 0.04f)) { Pause = OutfitRows.Pause };
			m_picker.ItemSelected += OnPicked;
			Controls.Add(m_picker);
			Controls.Add(Button(new Vector2(0.415f, presetRow), "Save as...", "Keep what is on now as an outfit of your own", OnSaveAs, MyGuiControlButtonStyleEnum.Small));
			m_deleteButton = Button(new Vector2(0.54f, presetRow), "Delete", "Delete this outfit", OnDelete, MyGuiControlButtonStyleEnum.Small);
			Controls.Add(m_deleteButton);

			m_rows = new OutfitRows(m_kit, m_outfit, suitAllowed: true, changed: OnChanged, middle: m_position + (size / 2), view: this);
			m_rows.AddTo(Controls, new Vector2(Left, 0.15f), size.X - (2 * Left));
			FillPicker();

			Controls.Add(new MyGuiControlLabel(new Vector2(Left, size.Y - 0.1f), text: "Up and down keys step through a list. Beside this window, drag to turn and use the wheel to zoom. Other players see this character as it came.", textScale: 0.6f));
			float y = size.Y - 0.055f;
			Controls.Add(Button(new Vector2(0.13f, y), "OK", "Keep this outfit", OnOk));
			Controls.Add(Button(new Vector2(size.X / 2, y), "Take all off", null, b => Wear(new Outfit())));
			Controls.Add(Button(new Vector2(size.X - 0.13f, y), "Cancel", "Leave without saving", b => CloseScreen()));
		}

		void OnChanged()
		{
			OwnBody.Preview(m_kit.Name, m_outfit);
			Mark();
		}

		void Wear(Outfit outfit)
		{
			m_outfit.Take(outfit);
			m_rows.Show();
			OnChanged();
		}

		void FillPicker()
		{
			m_picker.ClearItems();
			m_picker.AddItem(0, "(custom)", sort: false);
			int row = 1;
			foreach (string name in m_appearance.OutfitsOf(m_kit.Name).Keys)
				m_picker.AddItem(row++, name, sort: false);
			Mark();
		}

		/// <summary>Selects the player's outfit that is on, if any: of several alike, the one selected before. The list itself stays: this also runs while it is being picked from.</summary>
		void Mark()
		{
			Clothes clothes = Bodies.ClothesFor(m_kit);
			SortedDictionary<string, Outfit> outfits = m_appearance.OutfitsOf(m_kit.Name);
			List<string> alike = outfits.Keys.Where(name => outfits[name].Same(clothes, m_outfit)).ToList();
			if (m_selected == null || !alike.Contains(m_selected))
				m_selected = alike.FirstOrDefault();
			m_picker.SelectItemByKey(m_selected == null ? 0 : 1 + outfits.Keys.ToList().IndexOf(m_selected), sendEvent: false);
			m_deleteButton.Enabled = m_selected != null;
		}

		void OnPicked()
		{
			var names = new List<string>(m_appearance.OutfitsOf(m_kit.Name).Keys);
			int i = (int)m_picker.GetSelectedKey() - 1;
			if (i < 0)
			{
				m_selected = null;          // "(custom)": nothing to delete
				m_deleteButton.Enabled = false;
				return;
			}
			if (i >= names.Count || names[i] == m_selected)
				return;
			m_selected = names[i];
			Wear(m_appearance.OutfitsOf(m_kit.Name)[m_selected]);
		}

		void OnSaveAs(MyGuiControlButton button)
		{
			var dialog = new MyGuiScreenDialogText(m_selected ?? string.Empty, MyStringId.GetOrCompute("Name this outfit"), isTopMostScreen: true, inputCharLimit: 40);
			dialog.OnConfirmed += name =>
			{
				name = name?.Trim();
				if (string.IsNullOrEmpty(name))
					return;
				Change(name, m_outfit.Copy());
			};
			MyGuiSandbox.AddScreen(dialog);
		}

		void OnDelete(MyGuiControlButton button)
		{
			if (m_selected != null)
				Change(m_selected, null);
		}

		/// <summary>Keeps an outfit under a name, or none, and takes that back when it can't be saved.</summary>
		void Change(string name, Outfit outfit)
		{
			SortedDictionary<string, Outfit> outfits = m_appearance.OutfitsOf(m_kit.Name);
			outfits.TryGetValue(name, out Outfit before);
			outfits.Remove(name);
			if (outfit != null)
				outfits.Add(name, outfit);
			if (!Store(m_appearance, Title))
			{
				outfits.Remove(name);
				if (before != null)
					outfits.Add(name, before);
			}
			else if (outfit != null)
			{
				m_selected = name;
			}
			FillPicker();
		}

		void OnOk(MyGuiControlButton button)
		{
			Outfit before = m_appearance.Outfit(m_kit.Name);
			m_appearance.SetOutfit(m_kit.Name, m_outfit);
			if (Store(m_appearance, Title))
				CloseScreen();
			else
				m_appearance.SetOutfit(m_kit.Name, before ?? new Outfit());
		}
	}
}

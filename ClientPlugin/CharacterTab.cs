using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// A Character tab after the game's own in the player's menu, to change clothes anywhere. Opened at a locker it also changes the
	/// space suit. Each change is saved and worn at once. Other plugins may add tabs too: this one goes last, and is called
	/// Clothes where another is called Character.
	/// </summary>
	static class CharacterTab
	{
		const string PageName = "PageCharacterCreator";
		const string Title = "Character";
		static readonly Vector2 s_corner = new Vector2(-0.44f, -0.31f);        // from the page's middle

		static AccessTools.FieldRef<MyGuiScreenTerminal, MyGuiControlTabControl> s_tabs;

		public static void Apply(Harmony h)
		{
			s_tabs = AccessTools.FieldRefAccess<MyGuiScreenTerminal, MyGuiControlTabControl>("m_terminalTabs");
			h.Patch(
				AccessTools.Method(typeof(MyGuiScreenTerminal), "CreateTabs"),
				postfix: new HarmonyMethod(typeof(CharacterTab), nameof(CreateTabsPostfix)) { priority = Priority.Low });
		}

		static void CreateTabsPostfix(MyGuiScreenTerminal __instance)
		{
			try
			{
				MyGuiControlTabControl tabs = s_tabs(__instance);
				if (tabs == null || !Bodies.Describe(MySession.Static?.LocalCharacter?.Definition, out Kit kit, out _, out _) || !OutfitRows.Any(kit))
					return;

				// The game steps through the tabs by number, so this one's has to follow on.
				int key = -1;
				float textScale = 0.7f;
				string title = Title;
				foreach (MyGuiControlTabPage other in new List<MyGuiControlTabPage>(tabs.Pages))
				{
					key = Math.Max(key, other.PageKey);
					textScale = other.TextScale;
					if (string.Equals(other.Text?.ToString(), Title, StringComparison.OrdinalIgnoreCase))
						title = "Clothes";
				}
				MyGuiControlTabPage page = tabs.GetTabSubControl(key + 1);
				page.Name = PageName;
				page.Text = new StringBuilder(title);
				page.TextScale = textScale;
				Fill(page, kit);
				tabs.TabButtonScale = tabs.TabButtonScale;      // lays the tabs' buttons out anew
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: no Character tab in the menu: " + e);
			}
		}

		static void Fill(MyGuiControlTabPage page, Kit kit)
		{
			Outfit outfit = Appearance.Load().Outfit(kit.Name)?.Copy() ?? new Outfit();
			bool locker = AtLocker();
			page.Controls.Add(new MyGuiControlLabel(s_corner, text: "What you wear", font: "White"));
			Outfit kept = outfit.Copy();
			OutfitRows rows = null;
			rows = new OutfitRows(kit, outfit, locker, () =>
			{
				if (Keep(kit, outfit))
				{
					kept.Take(outfit);
					return;
				}
				outfit.Take(kept);
				rows.Show();
			});
			rows.AddTo(page.Controls, s_corner + new Vector2(0, 0.025f), 0.42f);
			page.Controls.Add(new MyGuiControlLabel(
				s_corner + new Vector2(0, 0.035f + rows.Height),
				text: (locker ? string.Empty : "Change the space suit at a medical room's wardrobe or at a locker. ") + "Other players see this character as it came.",
				textScale: 0.65f));
		}

		/// <summary>Whether the menu was opened at one of the game's lockers, or a mod's called so.</summary>
		static bool AtLocker() =>
			MyGuiScreenTerminal.InteractedEntity is MyCubeBlock block && (block.BlockDefinition?.Id.SubtypeName.IndexOf("Locker", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

		/// <summary>Saves the outfit; false when that failed. Read again first, as another screen may have saved since.</summary>
		static bool Keep(Kit kit, Outfit outfit)
		{
			try
			{
				Appearance appearance = Appearance.Load();
				appearance.SetOutfit(kit.Name, outfit);
				return CharacterPanel.Store(appearance, Title);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not change the clothes: " + e);
				CharacterPanel.Tell(Title, "Your clothes could not be changed:\n" + e.Message);
				return false;
			}
		}
	}
}

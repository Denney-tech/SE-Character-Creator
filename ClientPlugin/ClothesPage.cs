using System;
using Sandbox.Game.Entities;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// The Clothes page of the terminal's Character tab, to change clothes anywhere. Opened at a locker it also changes the space
	/// suit. Each change is saved and worn at once. The tab itself is another plugin's, "Character Tab", which others share too;
	/// without it there is no page.
	/// </summary>
	static class ClothesPage
	{
		const string Title = "Clothes";
		static readonly Vector2 s_corner = new Vector2(-0.44f, -0.31f);        // from the page's middle

		public static void Add() => CharacterTabPages.Add("CharacterCreator.Clothes", Title, 20, Build, shown: () => Kit(out Kit kit) && OutfitRows.Any(kit));

		static bool Kit(out Kit kit) => Bodies.Describe(MySession.Static?.LocalCharacter?.Definition, out kit, out _, out _);

		static void Build(MyGuiControlParent page)
		{
			if (Kit(out Kit kit))
				Fill(page, kit);
		}

		static void Fill(MyGuiControlParent page, Kit kit)
		{
			Outfit outfit = Appearance.Load().Outfit(kit.Name)?.Copy() ?? new Outfit();
			bool locker = AtLocker();
			page.Controls.Add(new MyGuiControlLabel(s_corner, text: "What you wear", font: "White"));
			var rows = new OutfitRows(kit, outfit, locker, () => Keep(kit, outfit), new Vector2(0.5f, 0.5f));
			rows.AddTo(page.Controls, s_corner + new Vector2(0, 0.025f), 0.42f);
			page.Controls.Add(new MyGuiControlLabel(
				s_corner + new Vector2(0, 0.035f + rows.Height),
				text: (locker ? string.Empty : "Change the space suit at a medical room's wardrobe or at a locker. ") + "Other players see this character as it came.",
				textScale: 0.65f));
		}

		/// <summary>Whether the menu was opened at one of the game's lockers, or a mod's called so.</summary>
		static bool AtLocker() =>
			MyGuiScreenTerminal.InteractedEntity is MyCubeBlock block && (block.BlockDefinition?.Id.SubtypeName.IndexOf("Locker", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

		/// <summary>Read again first, as another screen may have saved since.</summary>
		static void Keep(Kit kit, Outfit outfit)
		{
			try
			{
				Appearance appearance = Appearance.Load();
				appearance.SetOutfit(kit.Name, outfit);
				CharacterPanel.Store(appearance, Title);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not change the clothes: " + e);
				CharacterPanel.Tell(Title, "Your clothes could not be changed:\n" + e.Message);
			}
		}
	}
}

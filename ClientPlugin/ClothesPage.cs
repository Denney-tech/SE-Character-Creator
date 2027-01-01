using System;
using System.Collections.Generic;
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
			Outfit kept = outfit.Copy();
			OutfitRows rows = null;
			StepList saved = null;
			rows = new OutfitRows(kit, outfit, locker, () => Change(0), new Vector2(0.5f, 0.5f));
			rows.AddTo(page.Controls, s_corner + new Vector2(0, 0.025f), 0.42f);
			page.Controls.Add(new MyGuiControlLabel(
				s_corner + new Vector2(0, 0.035f + rows.Height),
				text: (locker ? string.Empty : "Change the space suit at a medical room's wardrobe or at a locker. ") + "Other players see this character as it came.",
				textScale: 0.65f));

			SortedDictionary<string, Outfit> outfits = Appearance.Load().OutfitsOf(kit.Name);
			if (outfits.Count == 0)
				return;
			var names = new List<string>(outfits.Keys);
			saved = new StepList(s_corner + new Vector2(0.13f, 0), new Vector2(0.29f, 0.04f), openItems: 12) { Pause = OutfitRows.Pause };
			saved.SetToolTip("Put on one of your saved outfits. Save them on the Character screen.");
			saved.AddItem(0, "(saved outfits)", sort: false);
			for (int i = 0; i < names.Count; i++)
				saved.AddItem(i + 1, names[i], sort: false);
			saved.SelectItemByKey(1 + names.FindIndex(n => outfits[n].Same(Bodies.ClothesFor(kit), kit, outfit)), sendEvent: false);
			saved.ItemSelected += () =>
			{
				int picked = (int)saved.GetSelectedKey();
				if (picked == 0)
					return;
				bool suit = outfit.Suit;
				outfit.Take(outfits[names[picked - 1]]);
				if (!locker)
					outfit.Suit = suit;
				Change(picked);
			};
			page.Controls.Add(saved);

			void Change(int picked)
			{
				if (Keep(kit, outfit))
				{
					kept.Take(outfit);
				}
				else
				{
					outfit.Take(kept);
					picked = 0;
				}
				rows.Show();
				saved?.SelectItemByKey(picked, sendEvent: false);
			}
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

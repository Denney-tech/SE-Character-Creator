using System;
using System.IO;
using System.Text;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace CharacterCreator
{
	/// <summary>
	/// A screen over the game's Character screen with the character beside it, and the buttons there that open one: Body and
	/// Clothes, for characters built by the character creator only.
	/// </summary>
	public abstract class CharacterPanel : MyGuiScreenBase
	{
		const float Edge = 0.053f;              // where the lines on that screen end, from its side
		const float Gap = 0.005f;

		static readonly Action<MyGuiScreenLoadInventory> s_drawWorld =
			AccessTools.MethodDelegate<Action<MyGuiScreenLoadInventory>>(AccessTools.Method(typeof(MyGuiScreenLoadInventory), "DrawScene"));
		static readonly AccessTools.FieldRef<MyGuiScreenLoadInventory, MyEntityRemoteController> s_turner =
			AccessTools.FieldRefAccess<MyGuiScreenLoadInventory, MyEntityRemoteController>("m_entityController");

		/// <summary>How far the game draws a button's picture up and to the left of its middle: its textures leave room for a shadow.</summary>
		static readonly Vector2 s_shadow = new Vector2(0.002f, 0.003f);

		readonly MyGuiScreenLoadInventory m_below;

		protected CharacterPanel(MyGuiScreenLoadInventory below)
			: base(new Vector2(0.32f, 0.05f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.65f, 0.9f))
		{
			Align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
			EnabledBackgroundFade = false;
			CloseButtonEnabled = true;
			m_below = below;
		}

		internal Closeup Camera { get; } = new Closeup();

		public static void Apply(Harmony h)
		{
			h.Patch(
				AccessTools.Method(typeof(MyGuiScreenLoadInventory), nameof(MyGuiScreenLoadInventory.RecreateControls)),
				postfix: new HarmonyMethod(typeof(CharacterPanel), nameof(CharacterScreenPostfix)));
		}

		public override bool Update(bool hasFocus)
		{
			if (m_below.State == MyGuiScreenState.CLOSED && State == MyGuiScreenState.OPENED)
				CloseScreen();
			return base.Update(hasFocus);
		}

		/// <summary>
		/// The Character screen draws the world with the character in it, and the game stops drawing that screen while
		/// this one is on top (CanHideOthers = false doesn't change that): without this the background is black.
		/// </summary>
		public override bool Draw()
		{
			if (!MyRenderProxy.DrawSceneMessageSent)
			{
				Camera.Place(MySession.Static?.LocalCharacter);
				s_drawWorld(m_below);
			}
			return base.Draw();
		}

		/// <summary>Dragging beside the screen turns the character, as on the Character screen; the wheel there zooms.</summary>
		public override void HandleInput(bool receivedFocusInThisUpdate)
		{
			base.HandleInput(receivedFocusInThisUpdate);
			Watch(!IsMouseOver() && m_lastHandlingControl == null);
		}

		/// <summary>A button whose picture is centred on that place.</summary>
		internal static MyGuiControlButton Button(Vector2 at, string text, string tip, Action<MyGuiControlButton> click, MyGuiControlButtonStyleEnum style = MyGuiControlButtonStyleEnum.Default) =>
			new MyGuiControlButton(at + s_shadow, style, toolTip: tip, text: new StringBuilder(text), onButtonClick: click);

		/// <summary>A button beside the list of presets or outfits.</summary>
		internal static MyGuiControlButton ListButton(Vector2 at, string text, string tip, Action<MyGuiControlButton> click)
		{
			MyGuiControlButton button = Button(at, text, tip, click);
			button.CustomStyle = TabStyle(new Vector2(0.125f, 0.038f));
			return button;
		}

		/// <summary>The look of the game's own tabs, as wide as there is room for (its button styles have fixed sizes).</summary>
		internal static MyGuiControlButton.StyleDefinition TabStyle(Vector2 size)
		{
			MyGuiControlButton.StyleDefinition tab = MyGuiControlButton.GetVisualStyle(MyGuiControlButtonStyleEnum.ToolbarButton);
			return new MyGuiControlButton.StyleDefinition
			{
				NormalFont = tab.NormalFont,
				HighlightFont = tab.HighlightFont,
				NormalTexture = tab.NormalTexture,
				HighlightTexture = tab.HighlightTexture,
				FocusTexture = tab.FocusTexture,
				ActiveTexture = tab.ActiveTexture,
				Padding = tab.Padding,
				TextColorFocus = tab.TextColorFocus,
				SizeOverride = size,
			};
		}

		internal static void Tell(string title, string text) =>
			MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(MyMessageBoxStyleEnum.Error, MyMessageBoxButtonsType.OK, new StringBuilder(text), new StringBuilder(title)));

		/// <summary>Writes the player's file, and has the character follow it; false when that failed, and the caller takes its change back.</summary>
		internal static bool Store(Appearance appearance, string title)
		{
			try
			{
				appearance.Save();
				OwnBody.Reload();
				return true;
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not save " + Appearance.FilePath + ": " + e);
				Tell(title, "Your choice could not be saved:\n" + e.Message);
				return false;
			}
		}

		/// <summary>Turns and zooms the character by the mouse, if that is beside whatever window is on top. That window calls it, once a frame.</summary>
		internal void Watch(bool beside)
		{
			s_turner(m_below)?.Update(!beside);
			int wheel = MyInput.Static.DeltaMouseScrollWheelValue();
			if (beside && wheel != 0)
				Camera.Wanted = MathHelper.Clamp(Camera.Wanted + (Math.Sign(wheel) * Closeup.WheelStep), 0, 1);
		}

		protected override void OnClosed()
		{
			Camera.End();
			OwnBody.EndPreview();
			base.OnClosed();
		}

		/// <summary>The Character screen (re)built its controls: one of our characters gets its buttons beside the game's tabs.</summary>
		static void CharacterScreenPostfix(MyGuiScreenLoadInventory __instance, MyGuiControlButton ___m_toolsButton)
		{
			try
			{
				MyCharacterDefinition definition = MySession.Static?.LocalCharacter?.Definition;
				if (___m_toolsButton == null || !Bodies.Describe(definition, out Kit kit, out Presets presets, out _))
					return;
				Vector2 at = ___m_toolsButton.Position + new Vector2(___m_toolsButton.Size.X + Gap, 0);
				var size = new Vector2(Math.Min(___m_toolsButton.Size.X, (__instance.Size.Value.X - Edge - at.X - Gap) / 2), ___m_toolsButton.Size.Y);
				Add("Body", "Shape this character's body with sliders and presets", () => new BodyScreen(__instance, kit, presets, presets.Values(presets.Find(definition.Id.SubtypeName)), Appearance.Load()));
				at.X += size.X + Gap;
				if (OutfitRows.Any(kit))
					Add("Clothes", "Choose this character's clothes, or the space suit", () => new OutfitScreen(__instance, kit, Appearance.Load()));

				void Add(string name, string tip, Func<CharacterPanel> screen)
				{
					__instance.Controls.Add(new MyGuiControlButton(
						at,
						MyGuiControlButtonStyleEnum.ToolbarButton,
						originAlign: ___m_toolsButton.OriginAlign,
						toolTip: tip,
						text: new StringBuilder(name),
						onButtonClick: b => Open(name, screen))
					{
						Name = "CharacterCreator" + name,
						CanHaveFocus = false,
						CustomStyle = TabStyle(size),
					});
				}
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: no buttons on the Character screen: " + e);
			}
		}

		static void Open(string name, Func<CharacterPanel> screen)
		{
			try
			{
				MyGuiSandbox.AddScreen(screen());
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not open the screen " + name + ": " + e);
				Tell(name, "This screen could not be opened:\n" + e.Message);
			}
		}
	}
}

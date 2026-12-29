using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
	/// The sliders for body, face, skin and hair, a page each, and the finer ones on a page of their own: a screen over the
	/// game's Character screen, with the character beside it, seen from close by while its face is worked on. The chosen
	/// ethnicity sets where the face, skin and hair start and how far their sliders go (see Heritage).
	/// A "Body" button on the Character screen opens it, for characters built by the character creator only. The
	/// values are the player's own (see Appearance). The character takes them on whenever a slider comes to rest, and goes
	/// back to the saved body when the screen closes without OK (see OwnBody).
	/// </summary>
	public sealed class BodyScreen : MyGuiScreenBase
	{
		const float RowHeight = 0.036f;
		const float GroupHeight = 0.045f;
		const float Left = 0.05f;
		const float RowOfLists = 0.048f;
		const float TabGap = 0.005f;
		const float TabHeight = 0.036f;
		const string ButtonName = "CharacterCreatorBody";
		const int RestMilliseconds = 200;

		static readonly Action<MyGuiScreenLoadInventory> s_drawWorld =
			AccessTools.MethodDelegate<Action<MyGuiScreenLoadInventory>>(AccessTools.Method(typeof(MyGuiScreenLoadInventory), "DrawScene"));
		static readonly AccessTools.FieldRef<MyGuiScreenLoadInventory, MyEntityRemoteController> s_turner =
			AccessTools.FieldRefAccess<MyGuiScreenLoadInventory, MyEntityRemoteController>("m_entityController");

		/// <summary>Hair colours to start from: hue, saturation, brightness.</summary>
		static readonly Quick[] s_hairColours =
		{
			HairColour("Black", 24, 0.25f, 0.09f), HairColour("Dark brown", 22, 0.5f, 0.2f), HairColour("Brown", 24, 0.5f, 0.35f),
			HairColour("Light brown", 28, 0.45f, 0.5f), HairColour("Auburn", 14, 0.65f, 0.38f), HairColour("Ginger", 20, 0.7f, 0.62f),
			HairColour("Dark blonde", 34, 0.42f, 0.6f), HairColour("Blonde", 38, 0.42f, 0.78f), HairColour("Platinum", 42, 0.16f, 0.9f),
			HairColour("Grey", 30, 0.04f, 0.55f), HairColour("White", 40, 0.04f, 0.92f),
		};

		static readonly Quick[] s_makeup =
		{
			Makeup("None", 0, 0, 0, 0, 0),
			Makeup("Natural", 0.4f, 0.25f, 0.35f, 0.3f, 0, 352, 0.45f, 0.72f),
			Makeup("Evening", 0.85f, 0.6f, 0.8f, 0.4f, 1, 350, 0.75f, 0.6f),
			Makeup("Bold", 1, 0.85f, 1, 0.5f, 1, 355, 0.9f, 0.75f),
		};

		readonly MyGuiScreenLoadInventory m_below;
		readonly Kit m_kit;
		readonly Presets m_kitPresets;
		readonly IDictionary<string, float> m_own;      // what the character starts with
		readonly Appearance m_appearance;
		readonly List<SliderNames.Entry> m_entries;
		readonly Dictionary<string, float> m_values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, MyGuiControlSlider> m_sliders = new Dictionary<string, MyGuiControlSlider>(StringComparer.OrdinalIgnoreCase);
		readonly List<Choice> m_choices = new List<Choice>();

		readonly Closeup m_camera = new Closeup();

		string m_page = SliderNames.Body;
		string m_area = SliderNames.Face;       // what the Advanced page shows
		Heritage m_heritage;                    // null: the kit has none, no limits
		MyGuiControlCombobox m_presetPicker;
		MyGuiControlButton m_deleteButton;
		Choice m_selected;
		bool m_filling;
		int? m_changedAt;       // when a value last changed and the character hasn't been told

		BodyScreen(MyGuiScreenLoadInventory below, Kit kit, Presets presets, IDictionary<string, float> own, Appearance appearance)
			: base(new Vector2(0.32f, 0.05f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.65f, 0.9f))
		{
			Align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
			EnabledBackgroundFade = false;
			CloseButtonEnabled = true;
			m_below = below;
			m_kit = kit;
			m_kitPresets = presets;
			m_own = own;
			m_appearance = appearance;
			m_entries = SliderNames.Arrange(kit);
			IDictionary<string, float> now = Appearance.Over(own, appearance.Body(kit.Name));
			TakeHeritage(now);
			TakeOn(now, all: true);
			RecreateControls(constructor: true);
		}

		public static void Apply(Harmony h)
		{
			h.Patch(
				AccessTools.Method(typeof(MyGuiScreenLoadInventory), nameof(MyGuiScreenLoadInventory.RecreateControls)),
				postfix: new HarmonyMethod(typeof(BodyScreen), nameof(CharacterScreenPostfix)));
		}

		public override bool Update(bool hasFocus)
		{
			if (m_below.State == MyGuiScreenState.CLOSED && State == MyGuiScreenState.OPENED)
				CloseScreen();

			// Each shape is a new model, so one per pause, not one per step of a drag.
			if (m_changedAt.HasValue && Environment.TickCount - m_changedAt.Value > RestMilliseconds && !MyInput.Static.IsLeftMousePressed())
			{
				m_changedAt = null;
				OwnBody.Preview(m_kit.Name, m_values);
			}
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
				m_camera.Place(MySession.Static?.LocalCharacter);
				s_drawWorld(m_below);
			}
			return base.Draw();
		}

		/// <summary>Dragging beside the screen turns the character, as on the Character screen; the wheel there zooms.</summary>
		public override void HandleInput(bool receivedFocusInThisUpdate)
		{
			base.HandleInput(receivedFocusInThisUpdate);
			bool beside = !IsMouseOver() && m_lastHandlingControl == null;
			s_turner(m_below)?.Update(!beside);
			int wheel = MyInput.Static.DeltaMouseScrollWheelValue();
			if (beside && wheel != 0)
				m_camera.Wanted = MathHelper.Clamp(m_camera.Wanted + (Math.Sign(wheel) * Closeup.WheelStep), 0, 1);
		}

		public override string GetFriendlyName() => "CharacterCreatorBodyScreen";

		public override void RecreateControls(bool constructor)
		{
			base.RecreateControls(constructor);
			m_sliders.Clear();
			Vector2 size = Size.Value;
			Controls.Add(new MyGuiControlLabel(new Vector2(size.X / 2, 0.035f), text: "Body", font: "ScreenCaption", originAlign: MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER));

			var pages = new List<string>(SliderNames.Areas) { SliderNames.Advanced };
			float width = (size.X - (2 * Left) + TabGap) / pages.Count;
			MyGuiControlButton open = null;
			for (int i = 0; i < pages.Count; i++)
			{
				string page = pages[i];
				MyGuiControlButton button = Button(new Vector2(Left + (i * width) + ((width - TabGap) / 2), 0.082f), page, page == SliderNames.Advanced ? "The finer sliders, for every area" : null, b => Turn(page));
				button.CustomStyle = TabStyle(width - TabGap);
				button.Enabled = m_entries.Exists(e => On(e, page));
				button.Checked = page == m_page;
				if (button.Checked)
					open = button;
				Controls.Add(button);
			}

			const float presetRow = 0.132f;
			Controls.Add(new MyGuiControlLabel(new Vector2(Left, presetRow), text: "Preset"));
			m_presetPicker = new MyGuiControlCombobox(new Vector2(Left + 0.09f, presetRow), new Vector2(0.2f, 0.04f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
			m_presetPicker.ItemSelected += OnPresetPicked;
			Controls.Add(m_presetPicker);
			Controls.Add(Button(new Vector2(0.415f, presetRow), "Save as...", "Keep everything as it is now as a preset of your own", OnSaveAs, MyGuiControlButtonStyleEnum.Small));
			m_deleteButton = Button(new Vector2(0.54f, presetRow), "Delete", "Delete this preset of yours", OnDelete, MyGuiControlButtonStyleEnum.Small);
			Controls.Add(m_deleteButton);
			FillPresets(m_selected);

			int row = 0;
			List<Heritage> groups = m_kitPresets.Heritages(m_kit.Name);
			if (groups.Count > 0)
			{
				const string tip = "Sets a face, skin, hair and eyes to start from, and keeps the shapes of face and body and the hairstyles within what is typical. Colours are free. Any keeps everything as it is and lifts the limits.";
				AddList(row++, "Ethnicity", tip, groups.ConvertAll(g => g.Name), Math.Max(0, groups.IndexOf(m_heritage)), i => PickHeritage(groups[i]));
			}
			if (m_page == SliderNames.Skin)
				AddQuick(row++, "Makeup", "Sets all the makeup below; change it afterwards", s_makeup);
			else if (m_page == SliderNames.Hair)
				AddQuick(row++, "Hair colour", "Sets the colour of the hair and brows. For dyed hair, use the sliders on the Advanced page.", s_hairColours);
			else if (m_page == SliderNames.Advanced)
				AddList(row++, "Show", null, SliderNames.Areas, Array.IndexOf(SliderNames.Areas, m_area), i => ShowArea(SliderNames.Areas[i]));
			float top = 0.172f + (row * RowOfLists);
			AddSliders(new Vector2(Left, top), new Vector2(size.X - (2 * Left), size.Y - top - 0.125f));

			Controls.Add(new MyGuiControlLabel(new Vector2(Left, size.Y - 0.1f), text: "Right-click a slider to reset it. Beside this window, drag to turn and use the wheel to zoom. Other players see this character as it came.", textScale: 0.6f));
			float y = size.Y - 0.055f;
			Controls.Add(Button(new Vector2(0.13f, y), "OK", "Keep this body", OnOk));
			Controls.Add(Button(new Vector2(size.X / 2, y), "Reset all", "Back to how this character came, on every page", b => ResetAll()));
			Controls.Add(Button(new Vector2(size.X - 0.13f, y), "Cancel", "Leave without saving", b => CloseScreen()));

			// Without a focus the game gives it to the first button, which then looks like the open page.
			FocusedControl = open;
		}

		protected override void OnClosed()
		{
			m_camera.End();
			OwnBody.EndPreview();
			base.OnClosed();
		}

		static MyGuiControlButton Button(Vector2 at, string text, string tip, Action<MyGuiControlButton> click, MyGuiControlButtonStyleEnum style = MyGuiControlButtonStyleEnum.Default) =>
			new MyGuiControlButton(at, style, toolTip: tip, text: new StringBuilder(text), onButtonClick: click);

		/// <summary>The look of the game's own tabs, as wide as there is room for (its button styles have fixed sizes).</summary>
		static MyGuiControlButton.StyleDefinition TabStyle(float width)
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
				SizeOverride = new Vector2(width, TabHeight),
			};
		}

		static Quick HairColour(string name, float hue, float saturation, float brightness) =>
			new Quick(name, "hair-hue", hue, "hair-saturation", saturation, "hair-brightness", brightness);

		static Quick Makeup(string name, float lips, float shadow, float liner, float blush, float nails, float hue = 350, float saturation = 0.7f, float brightness = 0.65f) =>
			new Quick(name, "lips", lips, "shadow", shadow, "liner", liner, "blush", blush, "nails", nails, "lips-hue", hue, "lips-saturation", saturation, "lips-brightness", brightness, "nails-hue", hue, "nails-saturation", saturation, "nails-brightness", brightness);

		/// <summary>Where a choice's slider stands for a value: 0 for none, then the choices in their order.</summary>
		static int Place(List<Look.Choice> choices, float value)
		{
			for (int i = 0; i < choices.Count; i++)
			{
				if (choices[i].Id == (int)Math.Round(value))
					return i + 1;
			}
			return 0;
		}

		/// <summary>Whether a slider is on a page; on the Advanced page, in any area.</summary>
		static bool On(SliderNames.Entry e, string page) => page == SliderNames.Advanced ? e.Fine : e.Page == page && !e.Fine;

		static void Tell(string text) =>
			MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(MyMessageBoxStyleEnum.Error, MyMessageBoxButtonsType.OK, new StringBuilder(text), new StringBuilder("Body")));

		/// <summary>The Character screen (re)built its controls: one of our characters gets the Body button.</summary>
		static void CharacterScreenPostfix(MyGuiScreenLoadInventory __instance, MyGuiControlButton ___m_toolsButton)
		{
			try
			{
				MyCharacterDefinition definition = MySession.Static?.LocalCharacter?.Definition;
				if (___m_toolsButton == null || !Bodies.Describe(definition, out _, out _, out _))
					return;
				var button = new MyGuiControlButton(
					___m_toolsButton.Position + new Vector2(___m_toolsButton.Size.X + 0.005f, 0),
					MyGuiControlButtonStyleEnum.ToolbarButton,
					originAlign: ___m_toolsButton.OriginAlign,
					toolTip: "Shape this character's body with sliders and presets",
					text: new StringBuilder("Body"),
					onButtonClick: b => Open(__instance))
				{
					Name = ButtonName,
					CanHaveFocus = false,
				};
				__instance.Controls.Add(button);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: no Body button on the Character screen: " + e);
			}
		}

		static void Open(MyGuiScreenLoadInventory below)
		{
			try
			{
				if (Bodies.Describe(MySession.Static?.LocalCharacter?.Definition, out Kit kit, out Presets presets, out _))
					MyGuiSandbox.AddScreen(new BodyScreen(below, kit, presets, presets.Values(presets.Find(MySession.Static.LocalCharacter.Definition.Id.SubtypeName)), Appearance.Load()));
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not open the body sliders: " + e);
				Tell("The body sliders could not be opened:\n" + e.Message);
			}
		}

		void Turn(string page)
		{
			m_page = page;
			LookCloser();
			RecreateControls(constructor: false);
		}

		void ShowArea(string area)
		{
			m_area = area;
			LookCloser();
			RecreateControls(constructor: false);
		}

		/// <summary>The face from close by while it is worked on, the whole body for the body's sliders.</summary>
		void LookCloser() => m_camera.Wanted = (m_page == SliderNames.Advanced ? m_area : m_page) == SliderNames.Body ? 0 : 1;

		void TakeHeritage(IDictionary<string, float> values)
		{
			List<Heritage> groups = m_kitPresets.Heritages(m_kit.Name);
			int id = values.TryGetValue(Heritage.Control, out float v) ? (int)Math.Round(v) : 0;
			m_heritage = groups.Find(g => g.Id == id) ?? groups.Find(g => g.Id == 0);
		}

		/// <summary>
		/// Moves to another ethnicity: whatever any of them sets starts where this one has it, and the rest comes within its
		/// limits. Colours of hair and eyes stay when they are common there too. Any changes nothing and only lifts the limits.
		/// </summary>
		void PickHeritage(Heritage heritage)
		{
			m_heritage = heritage;
			if (heritage.Id != 0)
			{
				foreach (Heritage g in m_kitPresets.Heritages(m_kit.Name))
				{
					foreach (KeyValuePair<string, Heritage.Range> set in g.Ranges)
					{
						Shapes.Control c = m_kit.Find(set.Key);
						if (c != null && set.Value.Start.HasValue)
							m_values[set.Key] = heritage.Ranges.TryGetValue(set.Key, out Heritage.Range r) && r.Start.HasValue ? MathHelper.Clamp(r.Start.Value, c.Low, c.High) : c.Base;
					}
				}
				if (!Array.Exists(s_hairColours, c => c.Matches(m_values) && (c.Name == "Grey" || c.Name == "White" || heritage.HairColours.Contains(c.Name))))
				{
					Quick typical = Array.Find(s_hairColours, c => c.Name == heritage.HairColours[0]) ?? s_hairColours[0];
					foreach (KeyValuePair<string, float> v in typical.Values)
						m_values[v.Key] = v.Value;
				}
				if (m_values.TryGetValue(Look.Eyes, out float eyes) && !heritage.EyeColours.Contains((int)Math.Round(eyes)))
					m_values[Look.Eyes] = heritage.EyeColours[0];
			}
			Pick(new Dictionary<string, float>(m_values, StringComparer.OrdinalIgnoreCase), all: false);
		}

		void ResetAll()
		{
			TakeHeritage(m_own);
			Pick(m_own, all: true);
		}

		/// <summary>The row of starting points for some of the page's sliders.</summary>
		void AddQuick(int row, string label, string tip, Quick[] starts)
		{
			var names = new List<string> { "(custom)" };
			names.AddRange(Array.ConvertAll(starts, q => q.Name));
			AddList(row, label, tip, names, Array.FindIndex(starts, q => q.Matches(m_values)) + 1, i =>
			{
				if (i > 0)
					Pick(starts[i - 1].Values, all: false);
			});
		}

		/// <summary>A drop-down list under the preset's.</summary>
		void AddList(int row, string label, string tip, IReadOnlyList<string> names, int selected, Action<int> picked)
		{
			float y = 0.18f + (row * RowOfLists);
			Controls.Add(new MyGuiControlLabel(new Vector2(Left, y), text: label));
			var picker = new MyGuiControlCombobox(new Vector2(Left + 0.09f, y), new Vector2(0.27f, 0.04f), openAreaItemsCount: 12, originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
			if (tip != null)
				picker.SetToolTip(tip);
			for (int i = 0; i < names.Count; i++)
				picker.AddItem(i, names[i], sort: false);
			picker.SelectItemByKey(selected, sendEvent: false);
			picker.ItemSelected += () => picked((int)picker.GetSelectedKey());
			Controls.Add(picker);
		}

		/// <summary>The styles the slider steps through: all, or those of the ethnicity.</summary>
		List<Look.Choice> Offered(SliderNames.Entry e)
		{
			var offered = new List<Look.Choice>(e.Choices);
			offered.RemoveAll(c => c.Retired);
			if (m_heritage != null)
				offered.RemoveAll(c => !m_heritage.Allows(e.Control.Name, c.Id));
			return offered;
		}

		/// <summary>A value the control and the ethnicity allow: the nearest, or the first style of those offered.</summary>
		float Allowed(SliderNames.Entry e, float value)
		{
			value = MathHelper.Clamp(value, e.Control.Low, e.Control.High);
			if (e.Choices.Count == 0)
				return m_heritage?.Within(e.Control.Name, value) ?? value;
			List<Look.Choice> offered = Offered(e);
			int id = (int)Math.Round(value);
			if (id == 0 ? !Look.HasAlways(e.Control.Name) : offered.Exists(c => c.Id == id) || !e.Choices.Any(c => c.Id == id))
				return value;       // a style whose mod isn't loaded is kept: it comes back with it
			int typical = m_heritage?.Typical(e.Control.Name) ?? 0;
			return offered.Exists(c => c.Id == typical) ? typical : offered.Count > 0 ? offered[0].Id : 0;
		}

		void AddSliders(Vector2 at, Vector2 size)
		{
			List<SliderNames.Entry> entries = m_entries.FindAll(e => On(e, m_page) && (m_page != SliderNames.Advanced || e.Page == m_area));
			float height = 0.01f;
			string group = null;
			foreach (SliderNames.Entry e in entries)
			{
				height += e.Group == group ? RowHeight : RowHeight + GroupHeight;
				group = e.Group;
			}

			// the scrolled parent's children count from its centre
			var parent = new MyGuiControlParent(size: new Vector2(size.X - 0.025f, height)) { OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP };
			Vector2 corner = -parent.Size / 2;
			float y = 0.005f;
			group = null;
			foreach (SliderNames.Entry e in entries)
			{
				if (e.Group != group)
				{
					group = e.Group;
					parent.Controls.Add(new MyGuiControlLabel(corner + new Vector2(0.015f, y + (GroupHeight / 2)), text: group, font: "White", textScale: 0.9f));
					y += GroupHeight;
				}
				string name = e.Control.Name;
				float middle = y + (RowHeight / 2);
				parent.Controls.Add(new MyGuiControlLabel(corner + new Vector2(0.03f, middle), text: e.Label));
				var number = new MyGuiControlLabel(corner + new Vector2(parent.Size.X - 0.015f, middle), text: string.Empty, originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER);
				List<Look.Choice> offered = Offered(e);
				bool choice = e.Choices.Count > 0;
				int least = Look.HasAlways(name) ? 1 : 0;
				float start = m_own.TryGetValue(name, out float own) ? own : e.Control.Base;
				float low = e.Control.Low;
				float high = e.Control.High;
				if (m_heritage != null && m_heritage.Ranges.TryGetValue(name, out Heritage.Range range))
				{
					start = range.Start ?? start;
					low = Math.Max(low, range.Low);
					high = Math.Min(high, range.High);
				}
				start = Allowed(e, start);
				var slider = new MyGuiControlSlider(
					corner + new Vector2(0.18f, middle),
					choice ? least : low,
					choice ? offered.Count : high,
					width: 0.24f,
					defaultValue: choice ? Math.Max(least, Place(offered, start)) : start,
					originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
					intValue: choice)
				{
					Value = choice ? Math.Max(least, Place(offered, m_values[name])) : m_values[name],
				};
				number.Text = e.Show(m_values[name]);
				slider.ValueChanged = s =>
				{
					float value = !choice ? s.Value : s.Value < 0.5f ? 0 : offered[(int)Math.Round(s.Value) - 1].Id;
					if (value == m_values[name])
						return;
					m_values[name] = value;
					m_changedAt = Environment.TickCount;
					number.Text = e.Show(value);
					if (!m_filling && m_selected != null)
						FillPresets(null);
				};
				m_sliders[name] = slider;
				parent.Controls.Add(slider);
				parent.Controls.Add(number);
				y += RowHeight;
			}
			Controls.Add(new MyGuiControlScrollablePanel(parent)
			{
				OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
				Position = at,
				ScrollbarVEnabled = true, // before Size: the panel only works its scroll bar out when the size changes
				Size = size,
				CompleteScissor = true,
				BackgroundTexture = MyGuiConstants.TEXTURE_SCROLLABLE_LIST,
			});
		}

		/// <summary>
		/// Takes values over. What they leave out stays as it is, but for the body's when body is set (a preset of the mod's is
		/// a body type: it says nothing about the face), and goes to its base when all is set.
		/// </summary>
		void TakeOn(IDictionary<string, float> values, bool all, bool body = false)
		{
			foreach (SliderNames.Entry e in m_entries)
			{
				string name = e.Control.Name;
				if (values.TryGetValue(name, out float v))
					m_values[name] = Allowed(e, v);
				else if (all || (body && e.Page == SliderNames.Body))
					m_values[name] = Allowed(e, e.Control.Base);
			}

			// what no slider shows: the face's and the skin's shares, and the ethnicity they come from
			foreach (string ancestry in Look.Ancestries)
			{
				foreach (string name in new[] { ancestry, "skin-" + ancestry })
				{
					Shapes.Control c = m_kit.Find(name);
					if (c != null && (values.TryGetValue(name, out float v) || all))
						m_values[name] = MathHelper.Clamp(values.ContainsKey(name) ? v : c.Base, c.Low, c.High);
				}
			}
			m_values[Heritage.Control] = m_heritage?.Id ?? 0;
		}

		/// <summary>Moves the sliders to these values (see TakeOn).</summary>
		void Pick(IDictionary<string, float> values, bool all, bool body = false)
		{
			TakeOn(values, all, body);
			m_changedAt = Environment.TickCount;
			if (!body)
				m_selected = null;
			RecreateControls(constructor: false);
		}

		/// <summary>Lists the mod's presets, then the player's; selected is one of them, or null for none.</summary>
		void FillPresets(Choice selected)
		{
			m_filling = true;
			m_choices.Clear();
			m_presetPicker.ClearItems();
			m_choices.Add(null);
			m_presetPicker.AddItem(0, "(custom)", sort: false);
			foreach (string name in m_kitPresets.PresetNames(m_kit.Name))
				Offer(name, name, own: false);
			foreach (string name in m_appearance.PresetsOf(m_kit.Name).Keys)
				Offer(name, name + " (yours)", own: true);
			int index = selected == null ? 0 : m_choices.FindIndex(c => c != null && c.Own == selected.Own && string.Equals(c.Name, selected.Name, StringComparison.OrdinalIgnoreCase));
			m_presetPicker.SelectItemByKey(Math.Max(0, index), sendEvent: false);
			m_selected = index > 0 ? selected : null;
			m_deleteButton.Enabled = index > 0 && selected.Own;
			m_filling = false;

			void Offer(string name, string label, bool own)
			{
				m_presetPicker.AddItem(m_choices.Count, label, sort: false);
				m_choices.Add(new Choice { Name = name, Own = own });
			}
		}

		void OnPresetPicked()
		{
			if (m_filling)
				return;
			Choice c = m_choices[(int)m_presetPicker.GetSelectedKey()];
			m_selected = c;
			m_deleteButton.Enabled = c != null && c.Own;
			if (c != null && c.Own && m_appearance.PresetsOf(m_kit.Name)[c.Name].ContainsKey(Heritage.Control))
				TakeHeritage(m_appearance.PresetsOf(m_kit.Name)[c.Name]);
			if (c != null)
				Pick(c.Own ? m_appearance.PresetsOf(m_kit.Name)[c.Name] : m_kitPresets.Values(m_kit.Name, c.Name), all: false, body: true);
		}

		void OnSaveAs(MyGuiControlButton button)
		{
			var dialog = new MyGuiScreenDialogText(m_deleteButton.Enabled ? m_selected.Name : string.Empty, MyStringId.GetOrCompute("Name this preset"), isTopMostScreen: true, inputCharLimit: 40);
			dialog.OnConfirmed += name =>
			{
				name = name?.Trim();
				if (string.IsNullOrEmpty(name))
					return;
				SortedDictionary<string, Dictionary<string, float>> presets = m_appearance.PresetsOf(m_kit.Name);
				presets.TryGetValue(name, out Dictionary<string, float> before);
				presets[name] = new Dictionary<string, float>(m_values, StringComparer.OrdinalIgnoreCase);
				if (Store())
					FillPresets(new Choice { Name = name, Own = true });
				else if (before != null)
					presets[name] = before;
				else
					presets.Remove(name);
			};
			MyGuiSandbox.AddScreen(dialog);
		}

		void OnDelete(MyGuiControlButton button)
		{
			SortedDictionary<string, Dictionary<string, float>> presets = m_appearance.PresetsOf(m_kit.Name);
			if (m_selected == null || !m_selected.Own || !presets.TryGetValue(m_selected.Name, out Dictionary<string, float> before))
				return;
			presets.Remove(m_selected.Name);
			if (Store())
				FillPresets(null);
			else
				presets[m_selected.Name] = before;
		}

		void OnOk(MyGuiControlButton button)
		{
			IDictionary<string, float> before = m_appearance.Body(m_kit.Name);
			m_appearance.SetBody(m_kit.Name, m_values);
			if (Store())
				CloseScreen();
			else if (before != null)
				m_appearance.SetBody(m_kit.Name, before);
			else
				m_appearance.ForgetBody(m_kit.Name);
		}

		/// <summary>Writes the player's file; false when that failed, and the caller takes its change back.</summary>
		bool Store()
		{
			try
			{
				m_appearance.Save();
				OwnBody.Reload();
				return true;
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not save " + Appearance.FilePath + ": " + e);
				Tell("Could not save your body:\n" + e.Message);
				return false;
			}
		}

		/// <summary>A named starting point for some sliders.</summary>
		sealed class Quick
		{
			public readonly string Name;
			public readonly Dictionary<string, float> Values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

			public Quick(string name, params object[] values)
			{
				Name = name;
				for (int i = 0; i < values.Length; i += 2)
					Values[(string)values[i]] = Convert.ToSingle(values[i + 1], CultureInfo.InvariantCulture);
			}

			public bool Matches(Dictionary<string, float> values)
			{
				foreach (KeyValuePair<string, float> v in Values)
				{
					if (values.TryGetValue(v.Key, out float now) && Math.Abs(now - v.Value) > 0.0005f)
						return false;
				}
				return true;
			}
		}

		/// <summary>An entry of the preset list: one of the mod's, or the player's own.</summary>
		sealed class Choice
		{
			public string Name;
			public bool Own;
		}
	}
}

using System;
using Sandbox;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// A slider that moves by whole steps of the number beside it: the left and right keys once it is clicked, faster while they
	/// are held, and the middle button (or Ctrl and a click, as elsewhere in the game) to type the number in.
	/// </summary>
	public sealed class NumberSlider : MyGuiControlSlider
	{
		const int SlowSteps = 12;
		const int FastStep = 3;

		readonly MyKeyThrottler m_keys = new MyKeyThrottler();
		readonly string m_label;
		readonly Func<float, float> m_shown;
		readonly Func<float, float> m_value;
		int m_held;             // steps since the key went down
		bool m_asking;

		/// <summary>shown gives the number for a value, and value the other way round; label is the dialog's title.</summary>
		public NumberSlider(Vector2 position, float low, float high, float width, float start, bool whole, string label, Func<float, float> shown, Func<float, float> value)
			: base(position, low, high, width, defaultValue: start, originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER, intValue: whole)
		{
			m_label = label;
			m_shown = shown;
			m_value = value;
			SliderSetValueManual = s => Ask();
		}

		public override MyGuiControlBase HandleInput()
		{
			if (Enabled && HasFocus)
			{
				bool right = MyInput.Static.IsKeyPress(MyKeys.Right);
				if (right || MyInput.Static.IsKeyPress(MyKeys.Left))
				{
					if (m_keys.GetKeyStatus(right ? MyKeys.Right : MyKeys.Left) == ThrottledKeyStatus.PRESSED_AND_READY)
						Set((float)Math.Round(m_shown(Value)) + ((right ? 1 : -1) * (IntValue || m_held++ < SlowSteps ? 1 : FastStep)));
					return this;
				}
				m_held = 0;
			}
			MyGuiControlBase handled = base.HandleInput();
			if (handled == null && Enabled && IsMouseOver && MyInput.Static.IsNewMiddleMousePressed())
			{
				Ask();
				return this;
			}
			return handled;
		}

		void Set(float number) => Value = MathHelper.Clamp(m_value(number), MinValue, MaxValue);

		bool Ask()
		{
			if (m_asking)
				return true;
			m_asking = true;
			var dialog = new MyGuiScreenDialogAmount(
				(float)Math.Round(m_shown(MinValue)),
				(float)Math.Round(m_shown(MaxValue)),
				MyStringId.GetOrCompute(m_label),
				parseAsInteger: true,
				defaultAmount: (float)Math.Round(m_shown(Value)),
				backgroundTransition: MySandboxGame.Config.UIBkOpacity,
				guiTransition: MySandboxGame.Config.UIOpacity);
			dialog.OnConfirmed += Set;
			dialog.Closed += (screen, unloading) =>
			{
				m_asking = false;
				SetControllCaptured(false);     // the button was let go over the dialog
			};
			MyGuiSandbox.AddScreen(dialog);
			return true;
		}
	}
}

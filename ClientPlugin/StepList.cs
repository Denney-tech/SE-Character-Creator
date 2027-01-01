using System;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// A drop-down list that the up and down keys step through while it is closed, once it was used. Tab moves on to the next control.
	/// </summary>
	public sealed class StepList : MyGuiControlCombobox
	{
		readonly MyKeyThrottler m_keys = new MyKeyThrottler();
		int? m_steppedAt;       // when it last moved and nobody has been told

		public StepList(Vector2 position, Vector2 size, int openItems = 10)
			: base(position, size, openAreaItemsCount: openItems, originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER)
		{
		}

		/// <summary>How long the keys must rest before the choice counts (ms), where each one costs something.</summary>
		public int Pause { get; set; }

		public override MyGuiControlBase HandleInput()
		{
			if (Enabled && HasFocus && !IsOpen)
			{
				bool down = MyInput.Static.IsKeyPress(MyKeys.Down);
				if (down || MyInput.Static.IsKeyPress(MyKeys.Up))
				{
					if (m_keys.GetKeyStatus(down ? MyKeys.Down : MyKeys.Up) == ThrottledKeyStatus.PRESSED_AND_READY)
						Step(down ? 1 : -1);
					return this;
				}
				if (MyInput.Static.IsAnyKeyPress())
					Settle();       // perhaps the key that closes the screen
			}
			return base.HandleInput();
		}

		public override void Update()
		{
			base.Update();
			if (!m_steppedAt.HasValue)
				return;
			if (HasFocus && (MyInput.Static.IsKeyPress(MyKeys.Down) || MyInput.Static.IsKeyPress(MyKeys.Up)))
				m_steppedAt = Environment.TickCount;        // held: at the list's end, or before the key repeats
			else if (Environment.TickCount - m_steppedAt.Value > Pause)
				Settle();
		}

		public override void OnFocusChanged(bool focus)
		{
			base.OnFocusChanged(focus);
			if (!focus)
				Settle();
		}

		void Step(int by)
		{
			int to = GetSelectedIndex() + by;
			if (to < 0 || to >= GetItemsCount())
				return;
			SelectItemByKey(GetItemByIndex(to).Key, sendEvent: false);
			m_steppedAt = Environment.TickCount;
			if (Pause == 0)
				Settle();
		}

		void Settle()
		{
			if (!m_steppedAt.HasValue)
				return;
			m_steppedAt = null;
			TriggerItemSelected();
		}
	}
}

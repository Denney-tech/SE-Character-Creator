using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>A small box in one colour.</summary>
	public sealed class ColourBox : MyGuiControlBase
	{
		public ColourBox(Vector2 position, Vector2 size)
			: base(position, size, isActiveControl: false, canHaveFocus: false, originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER)
		{
		}

		/// <summary>Red, green and blue (0..1).</summary>
		public float[] Colour { get; set; } = { 0, 0, 0 };

		public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
		{
			base.Draw(transitionAlpha, backgroundTransitionAlpha);
			Vector2 corner = GetPositionAbsoluteTopLeft();
			Color fill = ApplyColorMaskModifiers(new Vector4(Colour[0], Colour[1], Colour[2], 1), enabled: true, transitionAlpha);
			MyGuiManager.DrawSpriteBatch(MyGuiConstants.BLANK_TEXTURE, corner, Size, fill, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP);
			MyGuiManager.DrawBorders(corner, Size, ApplyColorMaskModifiers(new Vector4(1, 1, 1, 0.5f), enabled: true, transitionAlpha), 1);
		}
	}
}

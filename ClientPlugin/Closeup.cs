using System;
using Sandbox.Game.Entities.Character;
using VRage;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Moves the Character screen's camera close to the character's head and back. The camera keeps its direction; it only
	/// comes nearer, so that the head ends up where on the screen the character stands, at eye height.
	/// </summary>
	public sealed class Closeup
	{
		/// <summary>The wheel's steps: how close 0 is (the game's own view) and 1 (the face fills the view).</summary>
		public const float WheelStep = 0.2f;

		const double Distance = 0.62;     // m from the camera to the head, at 1
		const double HeadHeight = 0.09;   // m from the head bone's pivot to the middle of the face
		const double Rate = 7;            // 1/s

		readonly Vector3D m_start;
		double m_now;
		int m_last = Environment.TickCount;

		public Closeup()
		{
			m_start = MySpectator.Static?.Position ?? Vector3D.Zero;
		}

		/// <summary>How close to be, 0 to 1. The camera eases there.</summary>
		public float Wanted { get; set; }

		/// <summary>Places the camera; each time before the world is drawn.</summary>
		public void Place(MyCharacter character)
		{
			MySpectator camera = MySpectator.Static;
			if (camera == null || character == null)
				return;
			int now = Environment.TickCount;
			double dt = Math.Min(0.1, Math.Max(0, unchecked(now - m_last)) / 1000.0);
			m_last = now;
			m_now += (Wanted - m_now) * (1 - Math.Exp(-Rate * dt));
			if (m_now < 0.001 && Wanted <= 0)
			{
				camera.Position = m_start;
				return;
			}
			character.AnimationController.FindBone("SE_RigHead", out int bone);
			if (bone < 0)
				return;
			MatrixD body = character.PositionComp.WorldMatrixRef;
			Vector3D head = Vector3D.Transform((Vector3D)character.BoneAbsoluteTransforms[bone].Translation, body) + (body.Up * HeadHeight);
			camera.Position = m_start + ((Near(camera.Orientation, head) - m_start) * m_now);
		}

		/// <summary>The game's own view again.</summary>
		public void End()
		{
			if (MySpectator.Static != null)
				MySpectator.Static.Position = m_start;
		}

		Vector3D Near(MatrixD view, Vector3D head)
		{
			Vector3D d = head - m_start;
			double depth = Vector3D.Dot(d, view.Forward);
			double side = Vector3D.Dot(d, view.Right);
			if (depth <= Distance)
				return m_start;
			return head - (view.Forward * Distance) - (view.Right * (side * Distance / depth));
		}
	}
}

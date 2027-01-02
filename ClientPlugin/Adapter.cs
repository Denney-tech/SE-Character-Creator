using System;
using VRageMath;
using VRageRender.Animations;

namespace CharacterCreator
{
	/// <summary>
	/// Adapts the game's animations to a character built on its own skeleton, in two places of the game's own
	/// animation code:
	///   1. per clip (MyAnimationTreeNodeTrack.Update): each key's offset from its parent moves from the base
	///      skeleton's to this skeleton's. It is linear, so blends and additive layers stay right.
	///   2. per frame, on the blended pose (MyAnimationController.Update): the neck's bend shared over the extra neck
	///      joints with the head kept looking where the clip had it; the chest's forward bend eased; the hands (and,
	///      seated or on a ladder, the feet) put back by two-bone IK; arms lifted out of the thighs and calves; long
	///      hair moved (see HairMotion).
	/// The pose without the offsets of step 1 is the base skeleton's pose: exactly what the game would show for its
	/// own character, and what seats, ladders and tools line up with.
	/// </summary>
	public sealed class Adapter
	{
		public readonly Rig Rig;

		const double MaxHand = 0.10;     // m: the most the contact step moves a palm
		const double MaxElbow = 0.15;    // m: ... or an elbow
		const double ContactRate = 10;   // 1/s: how fast the shown offsets follow the contact step's
		const double MaxContactSpeed = 0.6;    // m/s: ... at most, when a passing thigh moves them far at once
		const double ContactSlack = 3;   // 1/s: how fast an offset shrinks until the leg holds it
		const double StanceRate = 5;        // 1/s: how fast a body straightens up once it stands still
		const double LightPosture = 0.85;   // Settings.Posture without the suit's weight, on foot with nothing in the hands
		const double Bent = 0.68;           // hips over feet, for the legs' length: a pose this low is meant to be ...
		const double Upright = 0.82;        // ... and one this high is standing
		const double StandReach = 0.992;    // of the legs' length: how straight they get
		const double MostRise = 0.10;       // m
		const double NeckBack = 0.6;        // how much of the neck's forward bend goes
		const double ArmBack = 0.8;         // how much of the way an arm is held in front goes
		const double HandBefore = 0.04;     // m: a hand that hangs is a little in front of its shoulder
		const double AnchorRate = 8;     // 1/s: how fast seated and ladder poses take over
		const double KneeFront = 0.05;   // m: how far a straight leg's knee is taken to lie in front
		const double SoftReach = 0.015;  // of a leg's length, the last bit it stretches ever more slowly
		const double MaxHipShift = 0.20; // m: the most the hips move towards a ladder's rungs
		const double MaxLean = 12 * Math.PI / 180;     // the most the chest leans towards a hand's target
		const double MaxShoulder = 25 * Math.PI / 180; // ... and a shoulder blade comes forward
		const double SuitBack = 0.166;   // m: how far the game's suit reaches behind the pelvis' pivot; its seats and beds are made for it
		const double SuitRibBack = 0.11; // m: ... behind the ribcage's
		const double SuitDown = 0.178;   // m: ... and below the pelvis' when it sits, under the thighs
		const double SuitBottom = 0.183; // m: ... and under the bottom
		const double ReachShare = 0.98;  // of an arm's straight length, the most IK asks of it

		const double SuitElbow = 0.186;  // m: from the middle of the game's suit to its side where an elbow hangs
		const double Beside = 0.12;      // m: an arm this near the body's side, or nearer, hangs there ...
		const double Away = 0.35;        // ... and one this far off doesn't
		const double Before = 0.04;      // m: one that reaches in over the side by this still hangs there ...
		const double Across = 0.14;      // ... and by this it is in front of the body or behind it
		const double MinRoom = 0.01;     // m: the least between a hanging arm and the body
		const double MaxHang = 0.14;     // m: the most an arm is moved to hang right

		static readonly double[] NeckShare = { 0.3, 0.6, 0.9, 1.0 };   // cumulative share of the gaze turn: Neck, Neck2, Neck3, Head

		readonly M3[] m_local;
		readonly M3[] m_trial;
		readonly M3[] m_world;
		readonly M3[] m_world0;
		readonly M3[] m_worldRef;
		readonly V3[] m_t;
		readonly V3[] m_tRef;
		readonly V3[] m_at;
		readonly V3[] m_at0;
		readonly V3[] m_atRef;
		readonly V3[] m_handClear = new V3[2];      // the offsets that clear the legs, found frame by frame
		readonly V3[] m_elbowClear = new V3[2];
		readonly V3[] m_handOffset = new V3[2];     // ... and as shown, following them smoothly
		readonly V3[] m_elbowOffset = new V3[2];
		readonly double[] m_lowRef = new double[2]; // the height under each foot of the game's own pose
		readonly double[] m_lift = new double[2];   // how much higher each foot goes than the clip has it on this skeleton
		readonly HairMotion m_hair;     // null: no long hair
		double m_anchor;
		double m_light;          // how far it moves as one without the suit's weight
		double m_stance;         // how far the pose is the upright one of a body without its suit
		double m_hang = double.NaN; // how much hanging arms are moved: none with a tool, in a seat or on a ladder; not known before the first pose
		bool m_onLadder;         // the anchored pose is the ladder's, until it has let go

		public Adapter(Rig rig)
		{
			Rig = rig;
			int n = rig.Count;
			m_local = new M3[n];
			m_trial = new M3[n];
			m_world = new M3[n];
			m_world0 = new M3[n];
			m_worldRef = new M3[n];
			m_t = new V3[n];
			m_tRef = new V3[n];
			m_at = new V3[n];
			m_at0 = new V3[n];
			m_atRef = new V3[n];
			m_hair = rig.Hair == null ? null : new HairMotion(rig, rig.Hair);
		}

		/// <summary>Step 1: the keys this track wrote get this skeleton's offsets.</summary>
		public void AdaptTrack(ref MyAnimationUpdateData data, MyAnimationClip clip, int[] mapping)
		{
			MyAnimationClip.BoneState[] result = data.BonesResult;
			bool[] mask = data.LayerBoneMask;
			if (result == null || mask == null || mapping == null || clip?.Bones == null || result.Length != Rig.Count)
				return;
			for (int i = 0; i < clip.Bones.Count && i < mapping.Length; i++)
			{
				int j = mapping[i];
				if (j < 0 || j >= result.Length || !mask[j] || clip.Bones[i].Keyframes == null || clip.Bones[i].Keyframes.Length == 0)
					continue;
				result[j].Translation += Rig.Delta[j];
			}
		}

		/// <summary>Step 2, on the frame's blended pose. flying: on its jetpack; still: it stands and does nothing. place is where the character stands (null: unknown), gravity in the world.</summary>
		public void AdaptPose(MyAnimationClip.BoneState[] result, float dt, bool sitting, bool ladder, bool holdingTool, bool flying, bool still, MatrixD? place, Vector3 gravity, Settings s)
		{
			if (result == null || result.Length != Rig.Count)
				return;
			Rig r = Rig;
			int n = r.Count;
			for (int i = 0; i < n; i++)
			{
				m_local[i] = M3.FromQuat(result[i].Rotation);
				m_t[i] = V3.From(result[i].Translation);
				m_tRef[i] = V3.From(result[i].Translation - r.Delta[i]);
			}
			r.Fk(m_local, m_tRef, m_worldRef, m_atRef);   // the game's own pose on its own skeleton
			r.Fk(m_local, m_t, m_world0, m_at0);          // the same keys on this skeleton

			double target = sitting || ladder ? 1 : 0;
			m_anchor = dt > 0 ? m_anchor + ((target - m_anchor) * (1 - Math.Exp(-AnchorRate * dt))) : target;

			m_onLadder = ladder || (m_onLadder && !sitting && m_anchor > 1e-3);
			if (m_onLadder)
			{
				// a short body holds the next rung down with both hands
				var drop = new V3(0, -r.LadderDrop, 0);
				foreach (Rig.Arm arm in r.Arms)
				{
					m_atRef[arm.Palm] += drop;
					m_atRef[arm.Forearm1] += drop;
				}
			}

			double stands = s.Stance && still && r.IsBare ? Straight() : 0;
			m_stance = dt > 0 ? m_stance + ((stands - m_stance) * (1 - Math.Exp(-StanceRate * dt))) : stands;

			double light = s.Stance && r.IsBare && !sitting && !ladder && !holdingTool && !flying ? 1 : 0;
			m_light = dt > 0 ? m_light + ((light - m_light) * (1 - Math.Exp(-StanceRate * dt))) : light;

			if (s.LegIk && m_anchor < 1)
				Plant();
			if (s.LegIk && m_stance > 1e-3)
				Rise();
			M3 headLocal = m_local[r.Head];
			if (s.Neck)
				SplitNeck();
			if (s.Posture > 0)
				EasePosture(Math.Max(s.Posture + ((LightPosture - s.Posture) * m_light), m_stance));
			if (s.Neck && m_stance > 1e-3)
				EaseNeck(NeckBack * m_stance);
			if (!m_onLadder && m_anchor > 1e-3 && !double.IsNaN(r.SeatBack))
				Settle();
			if (s.ArmIk && m_anchor > 1e-3)
				Reach(ladder);
			if (s.Neck)
				KeepGaze(headLocal);
			if (s.LegIk)
				SolveLegs();        // before the arms, which keep clear of the legs
			if (s.ArmIk)
				SolveArms(dt, holdingTool || m_anchor > 0.5, s);
			if (s.Hair && m_hair != null)
			{
				r.Fk(m_local, m_t, m_world, m_at);
				m_hair.Update(m_world, m_at, dt, place, gravity, m_local, m_t);
			}

			for (int i = 0; i < n; i++)
			{
				Quaternion q = m_local[i].ToQuat();
				Quaternion old = result[i].Rotation;
				if ((q.X * old.X) + (q.Y * old.Y) + (q.Z * old.Z) + (q.W * old.W) < 0)
					q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
				result[i].Rotation = q;
				result[i].Translation = m_t[i].ToVector3();
			}
		}

		static double Smooth(double f)
		{
			f = Math.Min(1, Math.Max(0, f));
			return f * f * (3 - (2 * f));
		}

		static V3 Lerp(V3 a, V3 b, double f) => a + ((b - a) * f);

		/// <summary>Share f of the way from a to b, but no further than most.</summary>
		static V3 Towards(V3 a, V3 b, double f, double most)
		{
			V3 step = (b - a) * f;
			return a + (step * Math.Min(1, most / Math.Max(step.Length, 1e-9)));
		}

		/// <summary>
		/// On foot the clips' hip height only suits these legs while they are straight: with bent knees long ones would float and
		/// short ones sink. So the hips' and each foot's height above the lower foot go as this body's standing hip height, its soles
		/// included, is to the game's: standing, a sole lifts the hips by all of its height, in a crouch by less, and the knees take
		/// up the rest. SolveLegs then bends the legs to that. Not in a body that lies or tumbles.
		/// </summary>
		void Plant()
		{
			Rig r = Rig;
			double lowest = double.MaxValue;
			for (int side = 0; side < 2; side++)
			{
				Rig.Leg leg = r.Legs[side];
				m_lowRef[side] = Low(leg, leg.BaseSole, m_atRef);
				lowest = Math.Min(lowest, m_lowRef[side]);
			}
			double hips = 0, hipsRef = 0;
			foreach (Rig.Leg leg in r.Legs)
			{
				hips += m_at0[leg.Thigh].Y / r.Legs.Length;
				hipsRef += m_atRef[leg.Thigh].Y / r.Legs.Length;
			}
			double upright = (m_worldRef[r.Pelvis] * (r.BindRw[r.Pelvis].T * new V3(0, 1, 0))).Y;
			double share = Math.Min(1, Math.Max(0, (upright - 0.3) / 0.4)) * (1 - m_anchor);
			double rise = lowest + ((hipsRef - lowest) * r.HipScale) - hips;
			for (int side = 0; side < 2; side++)
			{
				Rig.Leg leg = r.Legs[side];
				m_lift[side] = lowest + ((m_lowRef[side] - lowest) * r.HipScale) - Low(leg, leg.Sole, m_at0);
			}
			var shift = new V3(0, rise * share, 0);
			int parent = r.Parent[r.Pelvis];
			M3 parentW = parent < 0 ? M3.Identity : m_worldRef[parent];
			m_t[r.Pelvis] += parentW.T * shift;
			for (int i = 0; i < r.Count; i++)
				m_at0[i] += shift;
			for (int side = 0; side < 2; side++)
			{
				// the knee keeps its place beside the line from hip to ankle, a little to the thigh's front: an almost straight leg
				// has no clear side of its own, and would snap back and forth
				Rig.Leg leg = r.Legs[side];
				var lift = new V3(0, (m_lift[side] - rise) * share, 0);
				double part = (m_at0[leg.Calf] - m_at0[leg.Thigh]).Length;
				part /= Math.Max(part + (m_at0[leg.Foot] - m_at0[leg.Calf]).Length, 1e-6);
				V3 front = m_world0[leg.Thigh] * (r.BindRw[leg.Thigh].T * new V3(0, 0, -1));
				m_at0[leg.Calf] += (lift * part) + (front * (KneeFront * share));
				m_at0[leg.Foot] += lift;

				// a leg reaches its full length softly, or the knee would snap straight; the foot stays a few mm short then
				V3 line = m_at0[leg.Foot] - m_at0[leg.Thigh];
				double full = (r.BindPw[leg.Calf] - r.BindPw[leg.Thigh]).Length + (r.BindPw[leg.Foot] - r.BindPw[leg.Calf]).Length;
				double soft = full * SoftReach, start = full - soft, length = line.Length;
				if (length > start)
					m_at0[leg.Foot] = m_at0[leg.Thigh] + (line * ((full - (soft * Math.Exp((start - length) / soft))) / length));
			}
		}

		/// <summary>The height of the lowest place under a foot.</summary>
		double Low(Rig.Leg leg, V3[] sole, V3[] at)
		{
			double low = double.MaxValue;
			foreach (V3 place in sole)
				low = Math.Min(low, (at[leg.Foot] + (m_worldRef[leg.Foot] * place)).Y);
			return low;
		}

		/// <summary>
		/// Seated or lying, the body rests where the game's suit does: its back (hips or upper back, whichever touches first)
		/// on the seat's back or the mattress, the undersides of its thighs on the seat. With straight legs (lying, or in a
		/// cockpit one stands in) it keeps its own hip height along the body.
		/// </summary>
		void Settle()
		{
			Rig r = Rig;
			M3 turn = m_worldRef[r.Pelvis] * r.BindRw[r.Pelvis].T;
			V3 up = turn * new V3(0, 1, 0);
			V3 back = turn * new V3(0, 0, 1);
			double raised = 0;
			foreach (Rig.Leg leg in r.Legs)
				raised += 1 + V3.Dot((m_atRef[leg.Calf] - m_atRef[leg.Thigh]).Normalized, up);
			double sits = Math.Min(1, Math.Max(0, ((raised / r.Legs.Length) - 0.2) / 0.5));
			sits *= sits * (3 - (2 * sits));
			double under = r.SeatDown - SuitDown;       // thighs or bottom, whichever touches first
			if (r.SeatBottom - SuitBottom > under)
				under = r.SeatBottom - SuitBottom;
			double high = (r.Delta[r.Pelvis].Y * (1 - sits)) + (under * sits);
			r.Fk(m_local, m_t, m_world, m_at);
			V3 spineRef = m_atRef[r.Ribcage] - m_atRef[r.Pelvis];
			V3 spine = m_at[r.Ribcage] - m_at[r.Pelvis];
			double behind = Math.Min(SuitBack - r.SeatBack, V3.Dot(spineRef - spine, back) + SuitRibBack - r.RibBack);
			V3 rest = m_atRef[r.Pelvis] + (up * high) + (back * behind);
			int parent = r.Parent[r.Pelvis];
			M3 parentW = parent < 0 ? M3.Identity : m_world[parent];
			m_t[r.Pelvis] += parentW.T * ((rest - m_at[r.Pelvis]) * m_anchor);
		}

		/// <summary>The neck's one bend over three joints: the same end direction.</summary>
		void SplitNeck()
		{
			Rig r = Rig;
			M3 d = (r.BindR[r.Neck].T * m_local[r.Neck]).Frac(1.0 / 3);
			m_local[r.Neck] = r.BindR[r.Neck] * d;
			m_local[r.Neck2] = r.BindR[r.Neck2] * d;
			m_local[r.Neck3] = r.BindR[r.Neck3] * d;
		}

		/// <summary>The forward bend of each spine bone about the body's side axis, less the posture share.</summary>
		void EasePosture(double share)
		{
			Rig r = Rig;
			for (int k = 0; k < r.SpineBones.Length; k++)
				Ease(r.SpineBones[k], r.ForwardSign[k], share);
		}

		/// <summary>The same for the neck. The head's own turn is put back by KeepGaze.</summary>
		void EaseNeck(double share)
		{
			foreach (int b in new[] { Rig.Neck, Rig.Neck2, Rig.Neck3 })
				Ease(b, Rig.ForwardSign[0], share);
		}

		void Ease(int b, double forward, double share)
		{
			Rig r = Rig;
			M3 d = r.BindR[b].T * m_local[b];
			V3 a = r.BindRw[b].T * new V3(1, 0, 0);
			Quaternion q = d.ToQuat();
			double th = 2 * Math.Atan2((q.X * a.X) + (q.Y * a.Y) + (q.Z * a.Z), q.W);
			if (th * forward <= 0)
				return;
			M3 swing = d * M3.FromRotVec(a * th).T;
			m_local[b] = r.BindR[b] * swing * M3.FromRotVec(a * (th * (1 - share)));
		}

		/// <summary>Whether the game's pose stands on both legs, which are no more than a little bent: 0 to 1.</summary>
		double Straight()
		{
			double least = 1;
			foreach (Rig.Leg leg in Rig.Legs)
			{
				double full = (m_atRef[leg.Calf] - m_atRef[leg.Thigh]).Length + (m_atRef[leg.Foot] - m_atRef[leg.Calf]).Length;
				least = Math.Min(least, (m_atRef[leg.Thigh].Y - m_atRef[leg.Foot].Y) / Math.Max(full, 1e-6));
			}
			return Smooth((least - Bent) / (Upright - Bent));
		}

		/// <summary>Lifts the hips until the longer reaching leg is all but straight. The feet stay.</summary>
		void Rise()
		{
			Rig r = Rig;
			double rise = MostRise;
			foreach (Rig.Leg leg in r.Legs)
			{
				double full = (r.BindPw[leg.Calf] - r.BindPw[leg.Thigh]).Length + (r.BindPw[leg.Foot] - r.BindPw[leg.Calf]).Length;
				V3 line = m_at0[leg.Thigh] - m_at0[leg.Foot];
				double beside = (line.X * line.X) + (line.Z * line.Z), reach = full * StandReach;
				rise = Math.Min(rise, Math.Sqrt(Math.Max(0, (reach * reach) - beside)) - line.Y);
			}
			if (rise <= 0)
				return;
			var shift = new V3(0, rise * m_stance, 0);
			int parent = r.Parent[r.Pelvis];
			M3 parentW = parent < 0 ? M3.Identity : m_worldRef[parent];
			m_t[r.Pelvis] += parentW.T * shift;
			var feet = new[] { m_at0[r.Legs[0].Foot], m_at0[r.Legs[1].Foot] };
			for (int i = 0; i < r.Count; i++)
				m_at0[i] += shift;
			for (int side = 0; side < 2; side++)
			{
				m_at0[r.Legs[side].Calf] -= shift * 0.5;
				m_at0[r.Legs[side].Foot] = feet[side];
			}
		}

		/// <summary>
		/// Seated or on a ladder the hands go where the game's own character has them, and this body's arms may be
		/// too short for that: on a ladder the hips move towards the rungs, then the chest leans and the shoulder
		/// blades come forward until each hand is within reach. The legs and arms are solved after this.
		/// </summary>
		void Reach(bool ladder)
		{
			Rig r = Rig;
			if (ladder)
			{
				r.Fk(m_local, m_t, m_world, m_at);
				V3 shift = (Shortfall(0) + Shortfall(1)) * 0.5;
				shift.Y = 0;
				if (shift.Length > MaxHipShift)
					shift *= MaxHipShift / shift.Length;
				int parent = r.Parent[r.Pelvis];
				M3 parentW = parent < 0 ? M3.Identity : m_world[parent];
				m_t[r.Pelvis] += parentW.T * (shift * m_anchor);
			}

			// the chest: Spine3, Spine4 and the ribcage each take a third of the lean towards the hands' targets
			r.Fk(m_local, m_t, m_world, m_at);
			V3 move = (Shortfall(0) + Shortfall(1)) * 0.5;
			if (move.Length > 1e-3)
			{
				int pivot = r.SpineBones[2];
				V3 mid = (m_at[r.Arms[0].Upperarm] + m_at[r.Arms[1].Upperarm]) * 0.5;
				V3 lever = mid - m_at[pivot];
				V3 axis = V3.Cross(lever, move).Normalized;
				double angle = Math.Min(move.Length / Math.Max(lever.Length, 1e-3), MaxLean) * m_anchor;
				M3 part = M3.FromRotVec(axis * (angle / 3));
				for (int k = 2; k < r.SpineBones.Length; k++)
					TurnInWorld(r.SpineBones[k], part);
			}

			// each shoulder blade, for what is still out of reach
			for (int side = 0; side < 2; side++)
			{
				r.Fk(m_local, m_t, m_world, m_at);
				V3 need = Shortfall(side);
				Rig.Arm arm = r.Arms[side];
				V3 lever = m_at[arm.Upperarm] - m_at[arm.Collarbone];
				V3 across = need - (lever.Normalized * V3.Dot(need, lever.Normalized));
				if (across.Length < 1e-3 || lever.Length < 1e-3)
					continue;
				double angle = Math.Min(across.Length / lever.Length, MaxShoulder) * m_anchor;
				TurnInWorld(arm.Collarbone, M3.FromRotVec(V3.Cross(lever, across).Normalized * angle));
			}
		}

		/// <summary>How far (and which way) arm side's hand target lies beyond its reach, in m_at's pose; 0 within it.</summary>
		V3 Shortfall(int side)
		{
			Rig.Arm arm = Rig.Arms[side];
			V3 d = Lerp(m_at0[arm.Palm], m_atRef[arm.Palm], m_anchor) - m_at[arm.Upperarm];
			double beyond = d.Length - (ReachShare * arm.Reach);
			return beyond > 0 ? d.Normalized * beyond : V3.Zero;
		}

		/// <summary>Turns bone b by rotation turn about its own pivot, in world (model) space; m_world must be current.</summary>
		void TurnInWorld(int b, M3 turn)
		{
			int p = Rig.Parent[b];
			M3 parentW = p < 0 ? M3.Identity : m_world[p];
			m_local[b] = parentW.T * (turn * m_world[b]);
			Rig.Fk(m_local, m_t, m_world, m_at);
		}

		/// <summary>The head turned back to the direction the clip gives it, the turn shared down the neck.</summary>
		void KeepGaze(M3 headLocal)
		{
			Rig r = Rig;
			r.Fk(m_local, m_t, m_world, m_at);
			M3 rib = m_world[r.Ribcage];
			M3 headNow = m_world[r.Neck3] * headLocal;              // the head rides on the third neck joint
			M3 c = rib.T * (m_worldRef[r.Head] * headNow.T) * rib;  // the gaze correction, in the ribcage's frame
			M3 neck = c.Frac(NeckShare[0]) * (rib.T * m_world[r.Neck]);
			M3 neck2 = c.Frac(NeckShare[1]) * (rib.T * m_world[r.Neck2]);
			M3 neck3 = c.Frac(NeckShare[2]) * (rib.T * m_world[r.Neck3]);
			M3 head = c.Frac(NeckShare[3]) * (rib.T * headNow);
			m_local[r.Neck] = neck;                                 // SE_RigNeck's parent is the ribcage
			m_local[r.Neck2] = neck.T * neck2;
			m_local[r.Neck3] = neck2.T * neck3;
			r.Fk(m_local, m_t, m_world, m_at);
			M3 headWorld = m_world[r.Neck3] * (neck3.T * head);
			V3 headAt = m_at[r.Neck3] + (m_world[r.Neck3] * r.HeadFromNeck3);
			m_local[r.Head] = m_world[r.Neck].T * headWorld;        // the head's real parent is SE_RigNeck
			m_t[r.Head] = m_world[r.Neck].T * (headAt - m_at[r.Neck]);
		}

		void SolveArms(float dt, bool handsStay, Settings s)
		{
			Rig r = Rig;
			double hang = handsStay ? 0 : 1;
			m_hang = dt > 0 && !double.IsNaN(m_hang) ? m_hang + ((hang - m_hang) * (1 - Math.Exp(-AnchorRate * dt))) : hang;
			for (int side = 0; side < 2; side++)
			{
				Rig.Arm arm = r.Arms[side];

				// the hand where this skeleton's own pose has it, or (seated, on a ladder) where the game's has it
				V3 hand = Lerp(m_at0[arm.Palm], m_atRef[arm.Palm], m_anchor);
				V3 pole = Lerp(m_at0[arm.Forearm1], m_atRef[arm.Forearm1], m_anchor);
				M3 handR = m_worldRef[arm.Palm];
				if (s.Contact && m_hang > 1e-3)
					Hang(arm, ref hand, ref pole);
				if (m_stance > 1e-3 && !handsStay)
					Drop(arm, ref hand, ref pole);
				V3 dp = V3.Zero, de = V3.Zero;
				if (s.Contact && r.LegProfiles != null)
				{
					// From where the last frame left them, so the same leg keeps pushing the same way; a pose on its own starts at none.
					if (dt > 0)
					{
						double keep = Math.Exp(-ContactSlack * dt);
						dp = m_handClear[side] * keep;
						de = m_elbowClear[side] * keep;
						Contact(arm, hand, handR, pole, handsStay, s.Gap, 6, ref dp, ref de);
					}
					else
					{
						Contact(arm, hand, handR, pole, handsStay, s.Gap, 30, ref dp, ref de);
					}
				}
				m_handClear[side] = dp;
				m_elbowClear[side] = de;
				double follow = dt > 0 ? 1 - Math.Exp(-ContactRate * dt) : 1;
				double most = dt > 0 ? MaxContactSpeed * dt : double.MaxValue;
				dp = m_handOffset[side] = Towards(m_handOffset[side], dp, follow, most);
				de = m_elbowOffset[side] = Towards(m_elbowOffset[side], de, follow, most);
				SolveTwoBone(m_local, arm.Upperarm, arm.Forearm1, arm.Palm, arm.Forearm3, hand + dp, handR, pole + de);
			}
		}

		/// <summary>
		/// The clips are made for the game's suit: on this body an arm that hangs at the side would sink into a broader one and stand
		/// off a slimmer one. It hangs as far from this body's side as the suit's arm does from the suit's.
		/// </summary>
		void Hang(Rig.Arm arm, ref V3 hand, ref V3 elbow)
		{
			Rig r = Rig;
			if (double.IsNaN(arm.WideElbow) || double.IsNaN(arm.WideHand))
				return;
			double fore = r.IsMale ? 0.059 : 0.047, palm = r.IsMale ? 0.027 : 0.023, hip = r.IsMale ? 0.226 : 0.243;     // of the game's suit
			elbow += Shift(r.Ribcage, m_at0[arm.Forearm1], m_atRef[arm.Forearm1], SuitElbow + fore, arm.WideElbow + arm.RadiusFore);
			hand += Shift(r.Pelvis, m_at0[arm.Palm], m_atRef[arm.Palm], hip + palm, arm.WideHand + arm.RadiusHand);

			V3 Shift(int trunk, V3 at, V3 atRef, double wideRef, double wide)
			{
				V3 outward = m_worldRef[trunk] * (r.BindRw[trunk].T * new V3(Math.Sign(r.BindPw[arm.Upperarm].X), 0, 0));
				double gap = V3.Dot(atRef - m_atRef[trunk], outward) - wideRef;
				double share = Smooth((Away - gap) / (Away - Beside)) * Smooth((gap + Across) / (Across - Before)) * (1 - m_anchor) * m_hang;
				double move = wide + Math.Max(gap, MinRoom) - V3.Dot(at - m_at0[trunk], outward);
				return outward * (share * Math.Min(MaxHang, Math.Max(-MaxHang, move)));
			}
		}

		/// <summary>Without the suit's bulk an arm hangs from its shoulder, not in front of it.</summary>
		void Drop(Rig.Arm arm, ref V3 hand, ref V3 elbow)
		{
			Rig r = Rig;
			V3 front = m_worldRef[r.Pelvis] * (r.BindRw[r.Pelvis].T * new V3(0, 0, -1));
			r.Fk(m_local, m_t, m_world, m_at);
			V3 shoulder = m_at[arm.Upperarm];
			double before = V3.Dot(hand - shoulder, front), share = m_stance * Smooth((shoulder.Y - hand.Y - 0.25) / 0.15);    // only one that hangs
			hand -= front * (share * ArmBack * Math.Max(0, before - HandBefore));
			elbow -= front * (share * ArmBack * Math.Max(0, V3.Dot(elbow - shoulder, front)));
		}

		void SolveLegs()
		{
			Rig r = Rig;
			foreach (Rig.Leg leg in r.Legs)
			{
				M3 footR = m_worldRef[leg.Foot];
				V3 up = footR * (r.BindRw[leg.Foot].T * new V3(0, 1, 0));
				V3 foot = Lerp(m_at0[leg.Foot], m_atRef[leg.Foot] + (up * leg.FootLift), m_anchor);
				V3 knee = Lerp(m_at0[leg.Calf], m_atRef[leg.Calf], m_anchor);
				SolveTwoBone(m_local, leg.Thigh, leg.Calf, leg.Foot, leg.Calf, foot, footR, knee);
			}
		}

		/// <summary>
		/// Moves the palm's and elbow's offsets until the arm clears this body's legs. Every point inside a leg pushes by its
		/// depth, so the offsets change as little as the pose does: with the deepest point alone deciding, a pose that hardly
		/// moved threw the arm from one side of the thigh to the other.
		/// </summary>
		void Contact(Rig.Arm arm, V3 hand, M3 handR, V3 pole, bool handsStay, double gap, int steps, ref V3 dp, ref V3 de)
		{
			for (int step = 0; step < steps; step++)
			{
				Array.Copy(m_local, m_trial, m_local.Length);
				SolveTwoBone(m_trial, arm.Upperarm, arm.Forearm1, arm.Palm, arm.Forearm3, hand + dp, handR, pole + de);
				Rig.Fk(m_trial, m_t, m_world, m_at);
				V3 handPush = V3.Zero, elbowPush = V3.Zero;
				double handSum = 0, elbowSum = 0, handDepth = 0, elbowDepth = 0;
				for (int k = 0; k < 14; k++)
				{
					ArmPoint(arm, k, out V3 p, out double radius, out double handShare);
					V3 push = LegPush(p, radius, gap, out double depth);
					if (depth <= 0)
						continue;
					double toHand = handsStay ? 0 : handShare;
					double toElbow = 1 - toHand;
					handPush += push * (toHand * depth);
					elbowPush += push * (toElbow * depth);
					handSum += toHand * depth;
					elbowSum += toElbow * depth;
					handDepth = Math.Max(handDepth, toHand * depth);
					elbowDepth = Math.Max(elbowDepth, toElbow * depth);
				}
				if (handDepth <= 1e-4 && elbowDepth <= 1e-4)
					break;

				// the pushes' mean, scaled to go no further than the deepest point needs
				if (handSum > 0)
					dp += handPush * (0.7 / handSum);
				if (elbowSum > 0)
					de += elbowPush * (0.7 / elbowSum);
				dp *= Math.Min(1.0, MaxHand / Math.Max(dp.Length, 1e-9));
				de *= Math.Min(1.0, MaxElbow / Math.Max(de.Length, 1e-9));
			}
		}

		/// <summary>Point k along the arm (in m_at): six on the upper arm, six on the forearm, two on the hand.</summary>
		void ArmPoint(Rig.Arm arm, int k, out V3 p, out double radius, out double handShare)
		{
			if (k < 6)
			{
				double f = (k + 1) / 6.0;
				p = m_at[arm.Upperarm] + ((m_at[arm.Forearm1] - m_at[arm.Upperarm]) * f);
				radius = arm.RadiusUpper;
				handShare = 0;
			}
			else if (k < 12)
			{
				double f = (k - 5) / 6.0;
				p = m_at[arm.Forearm1] + ((m_at[arm.Palm] - m_at[arm.Forearm1]) * f);
				radius = arm.RadiusFore;
				handShare = f;
			}
			else
			{
				double f = k == 12 ? 0.5 : 1.0;
				p = m_at[arm.Palm] + ((m_at[arm.Middle1] - m_at[arm.Palm]) * f);
				radius = arm.RadiusHand;
				handShare = 1;
			}
		}

		/// <summary>The way a sphere at p (in m_at's pose) has to go to leave the legs, and how deep it is in them; 0 when clear.</summary>
		V3 LegPush(V3 p, double radius, double gap, out double depth)
		{
			Rig r = Rig;
			depth = 0;
			V3 push = V3.Zero;
			double sum = 0;
			foreach (LimbProfile leg in r.LegProfiles)
			{
				int b = leg.Bone;
				V3 q = r.BindRw[b] * (m_world[b].T * (p - m_at[b]));   // into the leg's bind frame, from its pivot
				double along = V3.Dot(q, leg.Axis);
				V3 rad = q - (leg.Axis * along);
				double rho = rad.Length;
				double skin = leg.RadiusAt(along / leg.Length, Math.Atan2(V3.Dot(rad, leg.Side), V3.Dot(rad, leg.Front)), out double sure);
				double d = (skin + radius + gap - rho) * sure;
				if (d <= 0)
					continue;
				push += m_world[b] * (r.BindRw[b].T * (rad * (d * d / Math.Max(rho, 1e-6))));
				sum += d;
				depth = Math.Max(depth, d);
			}
			return sum > 0 ? push * (1 / sum) : V3.Zero;
		}

		/// <summary>
		/// Two-bone IK in place on locals R: upper and mid turned so that end reaches target, the middle joint on
		/// pole's side; then end turned to targetR. Bones between mid and end (forearm twist) keep their locals.
		/// </summary>
		void SolveTwoBone(M3[] local, int upper, int mid, int end, int endParent, V3 target, M3 targetR, V3 pole)
		{
			Rig r = Rig;
			r.Fk(local, m_t, m_world, m_at);
			V3 sh = m_at[upper];
			double a = (m_at[mid] - sh).Length;
			double b = (m_at[end] - m_at[mid]).Length;
			V3 dv = target - sh;
			double dl = dv.Length;
			if (a < 1e-6 || b < 1e-6 || dl < 1e-6)
				return;
			double d = Math.Min(Math.Max(dl, Math.Abs(a - b) + 1e-4), a + b - 1e-4);
			V3 u = dv * (1.0 / dl);
			V3 side = pole - sh;
			side -= u * V3.Dot(side, u);
			if (side.Length < 1e-6)
			{
				side = m_at[mid] - sh;
				side -= u * V3.Dot(side, u);
			}
			if (side.Length < 1e-6)
				side = V3.Across(u);        // a straight limb with the pole on its line: any side bends it
			side = side.Normalized;
			double cosA = ((a * a) + (d * d) - (b * b)) / (2 * a * d);
			V3 joint = sh + (((u * cosA) + (side * Math.Sqrt(Math.Max(0.0, 1 - (cosA * cosA))))) * a);
			int par = r.Parent[upper];
			M3 upperW = M3.Between(m_at[mid] - sh, joint - sh) * m_world[upper];
			local[upper] = (par < 0 ? M3.Identity : m_world[par]).T * upperW;
			r.Fk(local, m_t, m_world, m_at);
			M3 midW = M3.Between(m_at[end] - m_at[mid], sh + (u * d) - m_at[mid]) * m_world[mid];
			local[mid] = m_world[upper].T * midW;
			r.Fk(local, m_t, m_world, m_at);
			local[end] = m_world[endParent].T * targetR;
		}
	}
}

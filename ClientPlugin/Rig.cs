using System;
using System.Collections.Generic;
using VRage.Game.Models;
using VRageMath;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// One character skeleton as the adaptation needs it: the bones of a model built on its own joints, their bind
	/// pose, the offsets from the game's base skeleton, and its limbs' shapes for the contact step. Built once per
	/// model and shared by every character using it; read-only once built.
	/// </summary>
	public sealed class Rig
	{
		public const string Female = "Female";
		public const string Male = "Male";

		/// <summary>The bones a model must have to be adapted: the extra neck joints of the character creator's skeleton.</summary>
		public static readonly string[] MarkerBones = { "SF_Neck2", "SF_Neck3" };

		public static readonly string[] Spine = { "SE_RigSpine1", "SE_RigSpine2", "SE_RigSpine3", "SE_RigSpine4", "SE_RigRibcage" };

		public readonly int Count;
		public readonly string[] Names;
		public readonly int[] Parent;
		public readonly int[] Order;          // parents before children
		public readonly M3[] BindR;           // local bind rotation (column convention)
		public readonly V3[] BindT;           // local bind translation
		public readonly M3[] BindRw;          // world bind rotation
		public readonly V3[] BindPw;          // world bind position
		public readonly Vector3[] Delta;      // this skeleton's local offset minus the base skeleton's, per bone
		public readonly Dictionary<string, int> Index = new Dictionary<string, int>();

		public readonly int Pelvis;
		public readonly int Ribcage;
		public readonly int Neck;
		public readonly int Neck2;
		public readonly int Neck3;
		public readonly int Head;
		public readonly int[] SpineBones;
		public readonly double[] ForwardSign;     // per spine bone: +1 when a turn about its side axis tips the head forward
		public readonly V3 HeadFromNeck3;         // the head's pivot in SF_Neck3's bind frame
		public readonly Arm[] Arms = new Arm[2];
		public readonly Leg[] Legs = new Leg[2];

		/// <summary>How far on a ladder the hands go below where the game's character has them: one rung for a body too short, else 0.</summary>
		public readonly double LadderDrop;

		/// <summary>How high this body's hips stand, soles included, for each metre of the base skeleton's.</summary>
		public readonly double HipScale;

		/// <summary>One of our bodies without the space suit, whose weight the game's poses show.</summary>
		public bool IsBare;

		/// <summary>The thighs' and calves' shapes, for the contact step; null when the model's mesh wasn't found.</summary>
		public LimbProfile[] LegProfiles;

		/// <summary>
		/// What the model rests on when it sits or lies, clothes included: how far it reaches behind the pelvis' pivot, and below
		/// it with the thighs raised; and how far its upper back reaches behind the ribcage's pivot. NaN when the mesh wasn't found.
		/// </summary>
		public double SeatBack = double.NaN;
		public double SeatDown = double.NaN;
		public double RibBack = double.NaN;

		/// <summary>How far its bottom, what follows the pelvis itself, reaches below the pelvis' pivot.</summary>
		public double SeatBottom = double.NaN;

		/// <summary>Whether its clips are the game's man's.</summary>
		public bool IsMale;

		/// <summary>The model's long hair; null when it has none.</summary>
		public HairShape Hair;

		const double RungSpacing = 0.4166;    // m, on every ladder of the game (dummies pole_1 and pole_2)
		const double HeelBehind = 0.04;       // m the heel stands behind the ankle
		const double MaxShortReach = 0.08;    // m less overhead reach than the base skeleton's that leaning can make up

		/// <summary>The model's dummy that says whose clips it uses; without one, the female's.</summary>
		const string BaseDummy = "CC_Base";
		const string SuitMark = "Suit";

		static readonly object s_lock = new object();
		/// <summary>
		/// The game's own skeletons: a body's clips were made on the one of its sex, and that one's pose is what blocks line up with.
		/// </summary>
		static readonly Dictionary<string, string> s_baseModels = new Dictionary<string, string>
		{
			{ Female, @"Models\Characters\Astronaut\Female\SE_astronaut.mwm" },
			{ Male, @"Models\Characters\Astronaut\SE_astronaut.mwm" },
		};

		static readonly Dictionary<string, MyModelBone[]> s_baseBones = new Dictionary<string, MyModelBone[]>();

		Rig(MyCharacterBone[] bones, MyModelBone[] baseBones)
		{
			Count = bones.Length;
			Names = new string[Count];
			Parent = new int[Count];
			BindR = new M3[Count];
			BindT = new V3[Count];
			BindRw = new M3[Count];
			BindPw = new V3[Count];
			Delta = new Vector3[Count];
			for (int i = 0; i < Count; i++)
			{
				Names[i] = bones[i].Name;
				Index[Names[i]] = i;
				Parent[i] = bones[i].Parent == null ? -1 : bones[i].Parent.Index;
				Matrix b = bones[i].BindTransform;
				BindR[i] = FromRow(b);
				BindT[i] = V3.From(b.Translation);
			}
			Order = new int[Count];
			var depth = new int[Count];
			for (int i = 0; i < Count; i++)
			{
				for (int p = Parent[i]; p >= 0; p = Parent[p])
					depth[i]++;
				Order[i] = i;
			}
			Array.Sort((int[])depth.Clone(), Order);
			foreach (int i in Order)
			{
				int p = Parent[i];
				BindRw[i] = p < 0 ? BindR[i] : BindRw[p] * BindR[i];
				BindPw[i] = p < 0 ? BindT[i] : BindPw[p] + (BindRw[p] * BindT[i]);
			}

			var baseIndex = new Dictionary<string, MyModelBone>();
			foreach (MyModelBone b in baseBones)
				baseIndex[b.Name] = b;
			for (int i = 0; i < Count; i++)
			{
				if (baseIndex.TryGetValue(Names[i], out MyModelBone b))
					Delta[i] = bones[i].BindTransform.Translation - b.Transform.Translation;
			}

			Pelvis = Need("SE_RigPelvis");
			Ribcage = Need("SE_RigRibcage");
			Neck = Need("SE_RigNeck");
			Neck2 = Need("SF_Neck2");
			Neck3 = Need("SF_Neck3");
			Head = Need("SE_RigHead");
			SpineBones = new int[Spine.Length];
			for (int k = 0; k < Spine.Length; k++)
				SpineBones[k] = Need(Spine[k]);
			HeadFromNeck3 = BindRw[Neck3].T * (BindPw[Head] - BindPw[Neck3]);

			// which way each spine bone's bend about the body's side axis (game X) tips the head forward (game -Z)
			ForwardSign = new double[SpineBones.Length];
			var local = (M3[])BindR.Clone();
			var world = new M3[Count];
			var at = new V3[Count];
			for (int k = 0; k < SpineBones.Length; k++)
			{
				int n = SpineBones[k];
				V3 a = BindRw[n].T * new V3(1, 0, 0);
				local[n] = BindR[n] * M3.FromRotVec(a * 0.05);
				Fk(local, BindT, world, at);
				ForwardSign[k] = at[Head].Z < BindPw[Head].Z ? 1.0 : -1.0;
				local[n] = BindR[n];
			}

			for (int s = 0; s < 2; s++)
			{
				string side = s == 0 ? "L" : "R";
				Arms[s] = new Arm
				{
					Collarbone = Need("SE_Rig" + side + "Collarbone"),
					Upperarm = Need("SE_Rig" + side + "Upperarm"),
					Forearm1 = Need("SE_Rig" + side + "Forearm1"),
					Forearm3 = Need("SE_Rig" + side + "Forearm3"),
					Palm = Need("SE_Rig" + side + "Palm"),
					Middle1 = Need("SE_Rig" + side + "_Middle_1"),
				};
				Legs[s] = new Leg
				{
					Thigh = Need("SE_Rig" + side + "Thigh"),
					Calf = Need("SE_Rig" + side + "Calf"),
					Foot = Need("SE_Rig" + side + "Foot"),
				};
				V3 baseFoot = BaseWorld(baseBones, baseIndex, "SE_Rig" + side + "Foot");
				string toe = "SE_Rig" + side + "R_Foot_tip1";
				Legs[s].FootLift = BindPw[Legs[s].Foot].Y - baseFoot.Y;
				Legs[s].Sole = SoleOf(BindRw[Legs[s].Foot], BindPw[Legs[s].Foot], BindPw[Need(toe)]);
				Legs[s].BaseSole = SoleOf(BindRw[Legs[s].Foot], baseFoot, BaseWorld(baseBones, baseIndex, toe));
				Arms[s].Reach = (BindPw[Arms[s].Forearm1] - BindPw[Arms[s].Upperarm]).Length + (BindPw[Arms[s].Palm] - BindPw[Arms[s].Forearm1]).Length;
			}

			HipScale = (BindPw[Legs[0].Thigh].Y + BindPw[Legs[1].Thigh].Y)
				/ (BaseWorld(baseBones, baseIndex, "SE_RigLThigh").Y + BaseWorld(baseBones, baseIndex, "SE_RigRThigh").Y);

			// how high the left hand reaches, standing, here and on the base skeleton
			double baseReach = BaseWorld(baseBones, baseIndex, "SE_RigLUpperarm").Y
				+ (BaseWorld(baseBones, baseIndex, "SE_RigLForearm1") - BaseWorld(baseBones, baseIndex, "SE_RigLUpperarm")).Length
				+ (BaseWorld(baseBones, baseIndex, "SE_RigLPalm") - BaseWorld(baseBones, baseIndex, "SE_RigLForearm1")).Length;
			double reach = BindPw[Arms[0].Upperarm].Y + Arms[0].Reach;
			LadderDrop = baseReach - reach > MaxShortReach ? RungSpacing : 0;
		}

		/// <summary>The rotation part of a row-vector (XNA) matrix, as a column-convention rotation.</summary>
		public static M3 FromRow(Matrix m) => new M3
		{
			A = m.M11,
			B = m.M21,
			C = m.M31,
			D = m.M12,
			E = m.M22,
			F = m.M32,
			G = m.M13,
			H = m.M23,
			I = m.M33,
		};

		/// <summary>Is this a skeleton of the character creator's (it has the marker bones)?</summary>
		public static bool IsOurs(MyCharacterBone[] bones)
		{
			int found = 0;
			foreach (MyCharacterBone b in bones)
			{
				if (Array.IndexOf(MarkerBones, b.Name) >= 0)
					found++;
			}
			return found == MarkerBones.Length;
		}

		/// <summary>A rig for these bones against the base skeleton, or null when the bones aren't ours.</summary>
		public static Rig Build(MyCharacterBone[] bones, MyModel model)
		{
			if (bones == null || !IsOurs(bones))
				return null;
			string whose = Female;
			bool bare = false;
			if (model?.Dummies != null && model.Dummies.TryGetValue(BaseDummy, out MyModelDummy mark) && mark.CustomData != null
				&& mark.CustomData.TryGetValue("Name", out object n) && n is string named && s_baseModels.ContainsKey(named))
			{
				whose = named;
				bare = mark.CustomData.TryGetValue(SuitMark, out object suit) && suit as string == "0";
			}
			MyModelBone[] baseBones = BaseBones(whose);
			if (baseBones == null)
				throw new InvalidOperationException("the game's base skeleton " + s_baseModels[whose] + " has no bones");
			var rig = new Rig(bones, baseBones) { IsBare = bare };
			if (model != null)
			{
				rig.LegProfiles = LimbProfile.Build(rig, model);
				rig.IsMale = whose == Male;
				rig.Hair = HairShape.Build(rig, model);
			}
			return rig;
		}

		/// <summary>Writes whose clips a model uses into it, and whether it wears the space suit those were made for.</summary>
		public static void Mark(Dictionary<string, MyModelDummy> dummies, string whose, bool suited)
		{
			if (!s_baseModels.ContainsKey(whose))
				throw new ArgumentException("no base skeleton " + whose);
			dummies[BaseDummy] = new MyModelDummy { Name = BaseDummy, Matrix = Matrix.Identity, CustomData = new Dictionary<string, object> { { "Name", whose }, { SuitMark, suited ? "1" : "0" } } };
		}

		/// <summary>Local (R, t) to world (Rw, Pw), parents first.</summary>
		public void Fk(M3[] local, V3[] t, M3[] world, V3[] at)
		{
			foreach (int i in Order)
			{
				int p = Parent[i];
				if (p < 0)
				{
					world[i] = local[i];
					at[i] = t[i];
				}
				else
				{
					world[i] = world[p] * local[i];
					at[i] = at[p] + (world[p] * t[i]);
				}
			}
		}

		/// <summary>The bones of the game's own body of a sex, on which its clips were made.</summary>
		internal static MyModelBone[] BaseBones(string whose)
		{
			lock (s_lock)
			{
				if (!s_baseBones.TryGetValue(whose, out MyModelBone[] bones))
				{
					MyModel m = MyModels.GetModelOnlyAnimationData(s_baseModels[whose]);
					if (m != null && m.Bones == null)
						m.LoadAnimationData(true);
					bones = m?.Bones;
					if (bones != null)
						s_baseBones.Add(whose, bones);
				}
				return bones;
			}
		}

		/// <summary>The floor under the heel and the ball of a standing foot, seen from its ankle, in its bone's frame.</summary>
		static V3[] SoleOf(M3 foot, V3 ankle, V3 ball) => new[]
		{
			foot.T * new V3(0, -ankle.Y, HeelBehind),
			foot.T * new V3(ball.X - ankle.X, -ankle.Y, ball.Z - ankle.Z),
		};

		static V3 BaseWorld(MyModelBone[] baseBones, Dictionary<string, MyModelBone> index, string name)
		{
			if (!index.TryGetValue(name, out MyModelBone b))
				return V3.Zero;
			Matrix m = b.Transform;
			for (int p = b.Parent; p >= 0; p = baseBones[p].Parent)
				m *= baseBones[p].Transform;
			return V3.From(m.Translation);
		}

		int Need(string name)
		{
			if (!Index.TryGetValue(name, out int i))
				throw new InvalidOperationException("the skeleton has no bone " + name);
			return i;
		}

		public sealed class Arm
		{
			public int Collarbone;
			public int Upperarm;
			public int Forearm1;
			public int Forearm3;
			public int Palm;
			public int Middle1;
			public double RadiusUpper;
			public double RadiusFore;
			public double RadiusHand;
			public double Reach;   // m: shoulder to palm, straight
			public double WideElbow = double.NaN;  // m: from the body's middle to its side where the elbow hangs ...
			public double WideHand = double.NaN;   // ... and where the hand does
		}

		public sealed class Leg
		{
			public int Thigh;
			public int Calf;
			public int Foot;
			public double FootLift;   // m: this body's ankle above the floor in the bind pose, minus the base body's
			public V3[] Sole;         // from the ankle to the floor under the heel and the ball, in the foot's frame
			public V3[] BaseSole;     // the same on the base skeleton
		}
	}
}

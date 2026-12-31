using System;
using System.Collections.Generic;
using System.IO;
using VRage.Import;
using VRageMath;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// What a shoe's sole does to the body in it: its height in metres under the heel and under the ball of the foot. The
	/// body stands on the sole, so all of it rises; a heel higher than the ball tips the foot down at the ankle, and the toes
	/// bend back at the ball to lie level.
	/// Only places change, in the mesh and in the rest pose, never a bone's direction. A clip turns the foot's bone as it
	/// does the game's own, so the tipped foot keeps its shoe's angle to the ground in every pose.
	/// </summary>
	public struct Footing
	{
		public const string Hips = "SE_RigPelvis";
		public const string RootDummy = "SE_main_root.001";
		public const string CameraDummy = "ThirdCameraDummy";   // no slider moves it either
		public const float MostTip = 1.2f;         // radians the foot can tip
		public const float SoleDepth = 0.005f;     // m: skin this close to the heel's lowest point is what it stands on

		public static readonly Footing Barefoot;

		public static readonly string[] Feet = { "SE_RigLFoot", "SE_RigRFoot" };
		public static readonly string[] Toes = { "SE_RigLR_Foot_tip1", "SE_RigRR_Foot_tip1" };

		public float Heel;
		public float Ball;

		public Footing(float heel, float ball)
		{
			Heel = heel;
			Ball = ball;
		}

		public bool IsBarefoot => Heel == 0 && Ball == 0;

		/// <summary>
		/// Stands the body on the sole: moves the source vertices (at), the bones and the dummies. The first body of the source
		/// vertices are the body's own; the others (clothes) go along.
		/// </summary>
		public void Apply(Dictionary<string, object> tags, int[] source, Vector3[] at, int body)
		{
			if (IsBarefoot)
				return;
			var bones = (MyModelBone[])tags["Bones"];
			var world = new Matrix[bones.Length];
			var known = new bool[bones.Length];
			for (int i = 0; i < bones.Length; i++)
				World(i);

			var feet = new Foot[Feet.Length];
			float lift = 0;
			for (int s = 0; s < feet.Length; s++)
			{
				feet[s] = new Foot(Find(Feet[s]), Find(Toes[s]), world);
				feet[s].Weigh(tags, source, at.Length);
				feet[s].Tip(at, body, Heel - Ball);
				lift += (Ball + feet[s].Drop) / feet.Length;
			}

			var up = new Vector3(0, lift, 0);
			for (int s = 0; s < at.Length; s++)
			{
				foreach (Foot f in feet)
					at[s] = f.Move(s, at[s]);
				at[s] += up;
			}

			int root = bones[Find(Hips)].Parent;
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i].Parent == root && i != root)
					Shift(i, root < 0 ? up : Vector3.TransformNormal(up, Matrix.Invert(world[root])));
			}
			foreach (Foot f in feet)
				Shift(f.Toe, Vector3.TransformNormal(f.ToeAt - world[f.Toe].Translation, Matrix.Invert(world[bones[f.Toe].Parent])));

			foreach (KeyValuePair<string, MyModelDummy> d in (Dictionary<string, MyModelDummy>)tags["Dummies"])
			{
				if (d.Key == RootDummy || d.Key == CameraDummy)
					continue;
				Matrix m = d.Value.Matrix;
				m.Translation += up;
				int foot = Array.IndexOf(Toes, d.Key);
				if (foot >= 0)
				{
					Vector3 move = feet[foot].ToeAt - world[feet[foot].Toe].Translation;
					m.Translation += new Vector3(-move.X, move.Y, -move.Z);      // dummies face the other way
				}
				d.Value.Matrix = m;
			}

			int Find(string name)
			{
				int i = Array.FindIndex(bones, b => b.Name == name);
				return i >= 0 ? i : throw new InvalidDataException("the model has no bone " + name);
			}

			Matrix World(int i)
			{
				if (!known[i])
				{
					world[i] = bones[i].Parent < 0 ? bones[i].Transform : bones[i].Transform * World(bones[i].Parent);
					known[i] = true;
				}
				return world[i];
			}

			void Shift(int i, Vector3 by)
			{
				Matrix m = bones[i].Transform;
				m.Translation += by;
				bones[i].Transform = m;
			}
		}

		/// <summary>One foot: which skin follows it, and how far it tips.</summary>
		sealed class Foot
		{
			public readonly int Toe;
			public Vector3 ToeAt;       // the toes' joint once tipped
			public float Drop;          // m the front of the foot sinks by the tipping

			readonly int m_foot;
			readonly Vector3 m_ankle;
			readonly Vector3 m_ball;
			readonly Vector3 m_ahead;   // level, from the ankle to the ball
			readonly Vector3 m_axis;
			float[] m_follows;          // by source vertex: its weight on the foot and toes
			float[] m_onToes;
			float m_tip;

			public Foot(int foot, int toe, Matrix[] world)
			{
				m_foot = foot;
				Toe = toe;
				m_ankle = world[foot].Translation;
				m_ball = ToeAt = world[toe].Translation;
				m_ahead = m_ball - m_ankle;
				m_ahead.Y = 0;
				m_ahead.Normalize();
				m_axis = Vector3.Cross(m_ahead, Vector3.Down);
			}

			public void Weigh(Dictionary<string, object> tags, int[] source, int points)
			{
				m_follows = new float[points];
				m_onToes = new float[points];
				List<int> skeleton = tags.TryGetValue("Animations", out object a) && a is ModelAnimations animations && animations.Skeleton.Count > 0 ? animations.Skeleton : null;
				var indices = (Vector4I[])tags["BlendIndices"];
				var weights = (Vector4[])tags["BlendWeights"];
				for (int v = 0; v < source.Length; v++)
				{
					float foot = 0, toes = 0, all = 0;
					for (int k = 0; k < 4; k++)
					{
						float w = weights[v][k];
						if (w <= 0)
							continue;
						all += w;
						int bone = skeleton == null ? indices[v][k] : skeleton[indices[v][k]];
						if (bone == m_foot)
							foot += w;
						else if (bone == Toe)
							toes += w;
					}
					if (all <= 0)
						continue;
					m_follows[source[v]] = (foot + toes) / all;
					m_onToes[source[v]] = toes / all;
				}
			}

			/// <summary>
			/// Finds the tip that puts the heel this much (m) higher above the ball than it is barefoot. Both are measured on the
			/// skin as it ends up, since some of it follows the shin too: the heel's by its contact patch, the front's by its lowest point.
			/// </summary>
			public void Tip(Vector3[] at, int body, float higher)
			{
				var heel = new List<int>();
				var front = new List<int>();
				float lowest = float.MaxValue;
				for (int s = 0; s < body; s++)
				{
					if (m_follows[s] < 0.5f)
						continue;
					if (Vector3.Dot(at[s] - m_ankle, m_ahead) > 0)
					{
						front.Add(s);
						continue;
					}
					heel.Add(s);
					lowest = Math.Min(lowest, at[s].Y);
				}
				heel.RemoveAll(s => at[s].Y > lowest + SoleDepth);
				if (heel.Count == 0 || front.Count == 0)
					throw new InvalidDataException("the model has no skin on a foot");
				float heelBare = HeelAt(), frontBare = FrontAt();
				if (higher != 0)
				{
					float lo = -MostTip, hi = MostTip;
					for (int i = 0; i < 24; i++)
					{
						Set((lo + hi) / 2);
						if (HeelAt() - heelBare - (FrontAt() - frontBare) < higher)
							lo = m_tip;
						else
							hi = m_tip;
					}
				}
				Drop = frontBare - FrontAt();

				void Set(float tip)
				{
					m_tip = tip;
					ToeAt = Turn(m_ball, m_ankle, tip);
				}

				float HeelAt()
				{
					float sum = 0;
					foreach (int s in heel)
						sum += Move(s, at[s]).Y;
					return sum / heel.Count;
				}

				float FrontAt()
				{
					float low = float.MaxValue;
					foreach (int s in front)
						low = Math.Min(low, Move(s, at[s]).Y);
					return low;
				}
			}

			/// <summary>Turned by its share of the tip, not blended between turned places: the ankle doesn't thin out.</summary>
			public Vector3 Move(int s, Vector3 p)
			{
				if (m_follows[s] <= 0 || m_tip == 0)
					return p;
				p = Turn(p, m_ankle, m_tip * m_follows[s]);
				return m_onToes[s] > 0 ? Turn(p, ToeAt, -m_tip * m_onToes[s]) : p;
			}

			Vector3 Turn(Vector3 p, Vector3 about, float angle) => about + Vector3.Transform(p - about, Quaternion.CreateFromAxisAngle(m_axis, angle));
		}
	}
}

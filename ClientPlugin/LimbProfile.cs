using System;
using System.Collections.Generic;
using VRage;
using VRage.Game.Models;
using VRageMath;
using VRageRender.Models;

namespace CharacterCreator
{
	/// <summary>
	/// The shape of one thigh or calf in its bone's bind frame: the farthest skin from the bone's axis, binned by
	/// distance along the bone and by angle around it. The contact step pushes an arm out of a leg with it.
	/// </summary>
	public sealed class LimbProfile
	{
		public const int AlongBins = 28;
		public const int AroundBins = 24;
		public const double AlongMin = -0.15;
		public const double AlongSpan = 1.3;   // bins cover -0.15 .. 1.15 of the bone's length

		public int Bone;
		public V3 Origin;
		public V3 Axis;
		public V3 Front;
		public V3 Side;
		public double Length;
		public double[,] Radius = new double[AlongBins, AroundBins];

		/// <summary>The bin of a share s of the bone's length.</summary>
		public static int AlongBin(double s) => Clamp((int)((s - AlongMin) / AlongSpan * AlongBins), 0, AlongBins - 1);

		/// <summary>The bin of an angle th around the bone (radians, from its front).</summary>
		public static int AroundBin(double th) => Mod((int)((th + Math.PI) / (2 * Math.PI) * AroundBins), AroundBins);

		/// <summary>The bone's bind frame: from its pivot towards its child's, the front of the body across it.</summary>
		public static void FrameOf(Rig rig, int bone, int tip, out V3 o, out V3 u, out V3 e1, out V3 e2, out double length)
		{
			o = rig.BindPw[bone];
			u = rig.BindPw[tip] - o;
			length = u.Length;
			u *= 1.0 / length;
			var front = new V3(0, 0, -1);
			e1 = (front - (u * V3.Dot(front, u))).Normalized;
			e2 = V3.Cross(u, e1);
		}

		/// <summary>The legs' profiles and the arms' radii from the model's own mesh; null when it has no weights.</summary>
		public static LimbProfile[] Build(Rig rig, MyModel model)
		{
			var sides = new List<KeyValuePair<bool, V3>>();
			List<V3>[] byBone = VerticesByBone(rig, model, sides);
			if (byBone == null)
				return null;
			Seat(rig, byBone);
			var legs = new List<LimbProfile>();
			foreach (Rig.Leg leg in rig.Legs)
			{
				legs.Add(Profile(rig, leg.Thigh, leg.Calf, byBone[leg.Thigh]));
				legs.Add(Profile(rig, leg.Calf, leg.Foot, byBone[leg.Calf]));
			}
			foreach (Rig.Arm arm in rig.Arms)
			{
				arm.RadiusUpper = MedianRadius(rig, arm.Upperarm, arm.Forearm1, byBone[arm.Upperarm], 1.0);
				var fore = new List<V3>(byBone[arm.Forearm1]);
				foreach (string twist in new[] { "Forearm2", "Forearm3" })
				{
					if (rig.Index.TryGetValue(rig.Names[arm.Forearm1].Replace("Forearm1", twist), out int t))
						fore.AddRange(byBone[t]);
				}
				arm.RadiusFore = MedianRadius(rig, arm.Forearm1, arm.Palm, fore, 1.0);

				// the hand is flat: a thinner sphere than its widest skin
				arm.RadiusHand = MedianRadius(rig, arm.Palm, arm.Middle1, byBone[arm.Palm], 0.6);

				double elbow = rig.BindPw[arm.Upperarm].Y - (rig.BindPw[arm.Forearm1] - rig.BindPw[arm.Upperarm]).Length;
				double hand = rig.BindPw[arm.Upperarm].Y - arm.Reach;
				arm.WideElbow = Wide(sides, elbow - 0.04, elbow + 0.04, loose: true);
				arm.WideHand = Wide(sides, hand - 0.08, hand + 0.03, loose: false);
			}
			return legs.ToArray();
		}

		/// <summary>
		/// The skin's distance from the bone's axis at a share of its length and an angle (radians, from its front), without
		/// steps from bin to bin. sure (0..1) fades out where the profile ends or has no skin.
		/// </summary>
		public double RadiusAt(double share, double angle, out double sure)
		{
			double a = ((share - AlongMin) / AlongSpan * AlongBins) - 0.5;
			double t = ((angle + Math.PI) / (2 * Math.PI) * AroundBins) - 0.5;
			int a0 = (int)Math.Floor(a);
			int t0 = (int)Math.Floor(t);
			double sum = 0;
			sure = 0;
			for (int i = 0; i < 4; i++)
			{
				int s = a0 + (i & 1);
				if (s < 0 || s >= AlongBins)
					continue;
				double r = Radius[s, Mod(t0 + (i >> 1), AroundBins)];
				if (r <= 0)
					continue;
				double w = ((i & 1) == 0 ? 1 - (a - a0) : a - a0) * (i >> 1 == 0 ? 1 - (t - t0) : t - t0);
				sum += w * r;
				sure += w;
			}
			return sure > 0 ? sum / sure : 0;
		}

		/// <summary>Measures what the body rests on: its back at the hips and the ribcage, and the thighs' undersides, which are their backs as it stands.</summary>
		static void Seat(Rig rig, List<V3>[] byBone)
		{
			V3 pelvis = rig.BindPw[rig.Pelvis];
			var back = new List<double>();
			var hips = new List<V3>(byBone[rig.Pelvis]);
			hips.AddRange(byBone[rig.SpineBones[0]]);
			foreach (V3 v in hips)
				back.Add(v.Z - pelvis.Z);
			double down = 0;
			foreach (Rig.Leg leg in rig.Legs)
			{
				V3 hip = rig.BindPw[leg.Thigh];
				List<double> under = byBone[leg.Thigh].ConvertAll(v => pelvis.Y - hip.Y + v.Z - hip.Z);
				if (under.Count == 0)
					return;
				down += Percentile(under, 0.95) / rig.Legs.Length;
			}
			var ribs = new List<V3>(byBone[rig.Ribcage]);
			ribs.AddRange(byBone[rig.SpineBones[3]]);
			List<double> upper = ribs.ConvertAll(v => v.Z - rig.BindPw[rig.Ribcage].Z);
			if (back.Count == 0 || upper.Count == 0)
				return;
			rig.RibBack = Percentile(upper, 0.98);
			rig.SeatBack = Percentile(back, 0.98);
			rig.SeatDown = down;
			rig.SeatBottom = byBone[rig.Pelvis].Count == 0 ? double.NaN : Percentile(byBone[rig.Pelvis].ConvertAll(v => pelvis.Y - v.Y), 0.95);
		}

		/// <summary>How far the body reaches to its sides between two heights, standing; loose: with loose cloth, which otherwise counts only where nothing else is.</summary>
		static double Wide(List<KeyValuePair<bool, V3>> sides, double low, double high, bool loose)
		{
			var x = new List<double>();
			foreach (KeyValuePair<bool, V3> s in sides)
			{
				if (s.Value.Y > low && s.Value.Y < high && (loose || !s.Key))
					x.Add(Math.Abs(s.Value.X));
			}
			return x.Count > 0 ? Percentile(x, 0.98) : loose ? double.NaN : Wide(sides, low, high, loose: true);
		}

		static double Percentile(List<double> values, double share)
		{
			values.Sort();
			return values[(int)(share * (values.Count - 1))];
		}

		static LimbProfile Profile(Rig rig, int bone, int tip, List<V3> points)
		{
			var p = new LimbProfile { Bone = bone };
			FrameOf(rig, bone, tip, out p.Origin, out p.Axis, out p.Front, out p.Side, out p.Length);
			foreach (V3 v in points)
			{
				V3 q = v - p.Origin;
				double along = V3.Dot(q, p.Axis);
				V3 rad = q - (p.Axis * along);
				double rho = rad.Length;
				double th = Math.Atan2(V3.Dot(rad, p.Side), V3.Dot(rad, p.Front));
				int si = AlongBin(along / p.Length);
				int ti = AroundBin(th);
				p.Radius[si, ti] = Math.Max(p.Radius[si, ti], rho);
			}

			// empty bins take their neighbours' radius, twice
			for (int pass = 0; pass < 2; pass++)
			{
				var filled = (double[,])p.Radius.Clone();
				for (int s = 0; s < AlongBins; s++)
				{
					for (int t = 0; t < AroundBins; t++)
					{
						if (p.Radius[s, t] <= 0)
							filled[s, t] = Math.Max(p.Radius[s, Mod(t - 1, AroundBins)], p.Radius[s, Mod(t + 1, AroundBins)]);
					}
				}
				p.Radius = filled;
			}
			return p;
		}

		/// <summary>The 60th percentile of the points' distance from the bone's axis, times scale.</summary>
		static double MedianRadius(Rig rig, int bone, int tip, List<V3> points, double scale)
		{
			if (points.Count == 0)
				return 0.03;
			FrameOf(rig, bone, tip, out V3 o, out V3 u, out _, out _, out _);
			var rho = new List<double>(points.Count);
			foreach (V3 v in points)
			{
				V3 q = v - o;
				rho.Add((q - (u * V3.Dot(q, u))).Length);
			}
			rho.Sort();
			return rho[(int)(0.6 * (rho.Count - 1))] * scale;
		}

		/// <summary>Each bone's vertices (bind pose), a vertex going to the bone with its largest weight. What hangs on a suit doesn't count,
		/// nor does a skirt round the legs: they rest and touch as they would without it. sides gets all but the arms, with whether it is loose cloth.</summary>
		static List<V3>[] VerticesByBone(Rig rig, MyModel model, List<KeyValuePair<bool, V3>> sides)
		{
			int triangles = model.GetTrianglesCount();
			if (triangles <= 0)
				return null;
			List<int> skeleton = model.Animations?.Skeleton;
			var byBone = new List<V3>[rig.Count];
			for (int i = 0; i < rig.Count; i++)
				byBone[i] = new List<V3>();
			var seen = new HashSet<int>();
			bool any = false;
			List<MyMesh> meshes = new List<MyMesh>(model.GetMeshList() ?? new List<MyMesh>()).FindAll(m => m.Material != null);
			List<MyMesh> apart = meshes.FindAll(m => Suit.IsGear(m.Material.Name));
			List<MyMesh> skirts = meshes.FindAll(m => m.Material.Name.EndsWith(Clothes.Loose, StringComparison.Ordinal));

			// Loose cloth doesn't carry a body that sits: it counts there only where nothing else is.
			var seat = new HashSet<int> { rig.Pelvis, rig.SpineBones[0] };
			var legs = new HashSet<int>();
			foreach (Rig.Leg leg in rig.Legs)
				legs.UnionWith(new[] { leg.Thigh, leg.Calf });
			var spare = new List<KeyValuePair<int, V3>>();
			for (int t = 0; t < triangles; t++)
			{
				bool gear = apart.Exists(m => t >= m.TriStart && t < m.TriStart + m.TriCount);
				MyTriangle_BoneIndicesWeigths? blend = model.GetBoneIndicesWeights(t);
				if (!blend.HasValue)
					return null;
				bool skirt = skirts.Exists(m => t >= m.TriStart && t < m.TriStart + m.TriCount);
				MyTriangleVertexIndices tri = model.GetTriangle(t);
				Add(tri.I0, blend.Value.Vertex0, skirt, gear);
				Add(tri.I1, blend.Value.Vertex1, skirt, gear);
				Add(tri.I2, blend.Value.Vertex2, skirt, gear);
			}
			foreach (int bone in seat)
			{
				if (byBone[bone].Count == 0)
					byBone[bone].AddRange(spare.FindAll(s => s.Key == bone).ConvertAll(s => s.Value));
			}
			return any ? byBone : null;

			void Add(int id, MyVertex_BoneIndicesWeights w, bool skirt, bool gear)
			{
				if (!seen.Add(id))
					return;
				Vector4 wt = w.Weights;
				int k = 0;
				for (int j = 1; j < 4; j++)
				{
					if (Weight(wt, j) > Weight(wt, k))
						k = j;
				}
				if (Weight(wt, k) <= 0)
					return;
				int raw = k == 0 ? w.Indices.X : k == 1 ? w.Indices.Y : k == 2 ? w.Indices.Z : w.Indices.W;
				int bone = skeleton != null && skeleton.Count > 0 ? (raw < skeleton.Count ? skeleton[raw] : -1) : raw;
				if (bone < 0 || bone >= rig.Count)
					return;
				if (!Cloth.IsArm(rig.Names[bone]))
					sides.Add(new KeyValuePair<bool, V3>(skirt, V3.From(model.GetVertex(id))));
				if (gear || (skirt && legs.Contains(bone)))
					return;
				if (skirt && seat.Contains(bone))
					spare.Add(new KeyValuePair<int, V3>(bone, V3.From(model.GetVertex(id))));
				else
					byBone[bone].Add(V3.From(model.GetVertex(id)));
				any = true;
			}
		}

		static float Weight(Vector4 w, int k) => k == 0 ? w.X : k == 1 ? w.Y : k == 2 ? w.Z : w.W;

		static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

		static int Mod(int v, int n) => ((v % n) + n) % n;
	}
}

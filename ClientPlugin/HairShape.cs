using System;
using System.Collections.Generic;
using VRage;
using VRage.Game.Models;
using VRageMath;
using VRageRender.Models;

namespace CharacterCreator
{
	/// <summary>
	/// What long hair needs to know of one model, once: where its strands rest and the body it lies on, as points on the
	/// surface (skin and clothes alike) that follow the bones. Read-only once built.
	/// </summary>
	public sealed class HairShape
	{
		public readonly int Count;
		public readonly int Links;
		public readonly V3[] Rest;       // the joints, in the head's bind frame
		public readonly double[] Radius;
		public readonly double[] Length; // from the joint above; 0 for a strand's first
		public readonly int[] Bones;     // the link below each joint; -1 for a tip
		public readonly Point[] Body;

		const float Grid = 0.02f;       // m between the body's points
		const string LowestBone = "SE_RigSpine2";

		static readonly string[] s_notBody = { HairRig.MaterialPrefix, "CC_Brows_", "CC_Lashes_", "CC_Head_Eyes" };

		HairShape(Rig rig, HairRig.Strands s, MyModel model)
		{
			Count = s.Count;
			Links = s.Links;
			int n = s.Joints.Length;
			Rest = new V3[n];
			Radius = new double[n];
			Length = new double[n];
			Bones = new int[n];
			for (int i = 0; i < n; i++)
			{
				int link = i % (Links + 1);
				Rest[i] = rig.BindRw[rig.Head].T * (V3.From(s.Joints[i]) - rig.BindPw[rig.Head]);
				Radius[i] = link == 1 ? s.Radii[i] / 2 : s.Radii[i]; // the first link leaves the hair on the head
				Length[i] = link > 0 ? (s.Joints[i] - s.Joints[i - 1]).Length() : 0;
				Bones[i] = link < Links ? rig.Index[HairRig.BoneName((i / (Links + 1) * Links) + link)] : -1;
			}
			Body = Surface(rig, model);
		}

		/// <summary>The model's long hair; null when it has none.</summary>
		public static HairShape Build(Rig rig, MyModel model)
		{
			HairRig.Strands s = HairRig.Strands.From(model?.Dummies);
			return s == null ? null : new HairShape(rig, s, model);
		}

		/// <summary>The upper body's surface, thinned to one point per grid cell.</summary>
		static Point[] Surface(Rig rig, MyModel model)
		{
			List<int> skeleton = model.Animations?.Skeleton;
			double lowest = rig.BindPw[rig.Index[LowestBone]].Y;
			var cells = new Dictionary<Vector3I, Cell>();
			var seen = new HashSet<int>();
			foreach (MyMesh mesh in model.GetMeshList())
			{
				string material = mesh.Material?.Name ?? string.Empty;
				if (Array.Exists(s_notBody, p => material.StartsWith(p, StringComparison.Ordinal)))
					continue;
				for (int t = mesh.TriStart; t < mesh.TriStart + mesh.TriCount; t++)
				{
					MyTriangle_BoneIndicesWeigths? blend = model.GetBoneIndicesWeights(t);
					if (!blend.HasValue)
						continue;
					MyTriangleVertexIndices tri = model.GetTriangle(t);
					Take(tri.I0, blend.Value.Vertex0);
					Take(tri.I1, blend.Value.Vertex1);
					Take(tri.I2, blend.Value.Vertex2);
				}
			}
			var points = new List<Point>();
			foreach (Cell c in cells.Values)
			{
				if (c.Normal.Length() < 0.3f * c.Vertices)
					continue; // two sides of something thin
				points.Add(new Point(rig, V3.From(c.Sum / c.Vertices), V3.From(c.Normal).Normalized, c.Weights));
			}
			return points.ToArray();

			void Take(int v, MyVertex_BoneIndicesWeights w)
			{
				if (!seen.Add(v))
					return;
				Vector3 p = model.GetVertex(v);
				if (p.Y < lowest)
					return;
				Vector3I key = Vector3I.Floor(p / Grid);
				if (!cells.TryGetValue(key, out Cell c))
					cells.Add(key, c = new Cell());
				c.Sum += p;
				c.Normal += Vector3.Normalize(model.GetVertexNormal(v));
				c.Vertices++;
				Vector4 weights = w.Weights;
				for (int k = 0; k < 4; k++)
				{
					int raw = k == 0 ? w.Indices.X : k == 1 ? w.Indices.Y : k == 2 ? w.Indices.Z : w.Indices.W;
					int bone = skeleton != null && skeleton.Count > 0 ? (raw < skeleton.Count ? skeleton[raw] : -1) : raw;
					if (weights[k] > 0 && bone >= 0 && bone < rig.Count)
						c.Weights[bone] = weights[k] + (c.Weights.TryGetValue(bone, out float had) ? had : 0);
				}
			}
		}

		/// <summary>A point of the body's surface, held by up to three bones.</summary>
		public sealed class Point
		{
			public readonly int[] Bones;
			public readonly double[] Weights;
			public readonly V3[] At;        // in each bone's bind frame
			public readonly V3[] Normal;

			public Point(Rig rig, V3 at, V3 normal, Dictionary<int, float> weights)
			{
				var list = new List<KeyValuePair<int, float>>(weights);
				list.Sort((a, b) => b.Value.CompareTo(a.Value));
				int n = Math.Min(3, list.Count);
				Bones = new int[n];
				Weights = new double[n];
				At = new V3[n];
				Normal = new V3[n];
				double sum = 0;
				for (int k = 0; k < n; k++)
					sum += list[k].Value;
				for (int k = 0; k < n; k++)
				{
					int b = list[k].Key;
					Bones[k] = b;
					Weights[k] = list[k].Value / sum;
					At[k] = rig.BindRw[b].T * (at - rig.BindPw[b]);
					Normal[k] = rig.BindRw[b].T * normal;
				}
			}
		}

		sealed class Cell
		{
			public readonly Dictionary<int, float> Weights = new Dictionary<int, float>();
			public Vector3 Sum;
			public Vector3 Normal;
			public int Vertices;
		}
	}
}

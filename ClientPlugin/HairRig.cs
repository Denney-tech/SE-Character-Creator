using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using VRageMath;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// Hangs long hair on bones of its own while a body is baked, so it can swing and lie on the body (see HairMotion)
	/// instead of being glued to the back and shoulders. A style that hangs (Look.Hang) becomes one or more strands of
	/// links: every vertex below the point where the hair leaves the head follows the links nearest to it, the rest follows
	/// the head. Every model gets the same bones, all children of the head, whatever its style: a living character can then
	/// change between them (see Refit). Where the strands lie at rest is kept in a dummy of the model.
	/// </summary>
	public static class HairRig
	{
		public const int BoneCount = 24;
		public const string DummyName = "CC_Hair";
		public const string MaterialPrefix = "CC_Hair_";
		const string HeadBone = "SE_RigHead";

		static readonly string[] s_headBones = { HeadBone, "SE_RigNeck", "SF_Neck2", "SF_Neck3" };

		public static string BoneName(int i) => "CC_Hair_" + (i + 1).ToString("00", CultureInfo.InvariantCulture);

		/// <summary>Adds the bones and hangs the chosen style on them. positions are the baked source vertices', source each vertex's.</summary>
		public static void Add(Dictionary<string, object> tags, List<MyMeshPartInfo> parts, int[] source, Vector3[] positions, Look.Choice hair, Look.Hang hang)
		{
			var bones = new List<MyModelBone>((MyModelBone[])tags["Bones"]);
			int head = bones.FindIndex(b => b.Name == HeadBone);
			if (head < 0)
				return;
			Matrix headWorld = bones[head].Transform;
			for (int p = bones[head].Parent; p >= 0; p = bones[p].Parent)
				headWorld *= bones[p].Transform;
			Matrix toHead = Matrix.Invert(headWorld);

			Strands strands = null;
			var indices = (Vector4I[])tags["BlendIndices"];
			var weights = (Vector4[])tags["BlendWeights"];
			int first = bones.Count;
			if (hair != null && hang != null)
			{
				var faces = new List<int>();
				foreach (MyMeshPartInfo part in parts)
				{
					if (part.GetMaterialName() == hair.Material)
						faces.AddRange(part.m_indices);
				}
				if (hang.Strands > 0)
					strands = Strands.Lay(faces, source, positions, headWorld.Translation, hang);
				var own = new HashSet<int>(s_headBones.Select(n => bones.FindIndex(b => b.Name == n)));
				foreach (int v in new HashSet<int>(faces))
				{
					if (strands == null || !strands.Weigh(source[v], positions[source[v]], head, first, ref indices[v], ref weights[v]))
						KeepToHead(own, head, ref indices[v], ref weights[v]);
				}
			}

			for (int i = 0; i < BoneCount; i++)
			{
				Matrix m = Matrix.Identity;
				if (strands != null && i < strands.Count * strands.Links)
					m.Translation = Vector3.Transform(strands.Joints[((i / strands.Links) * (strands.Links + 1)) + (i % strands.Links)], toHead);
				bones.Add(new MyModelBone { Name = BoneName(i), Index = first + i, Parent = head, Transform = m });
			}
			tags["Bones"] = bones.ToArray();
			if (tags.TryGetValue("Animations", out object a) && a is VRageRender.Animations.ModelAnimations animations && animations.Skeleton.Count > 0)
			{
				// a vertex names a bone by its place in this list
				if (animations.Skeleton.Count != first)
					throw new System.IO.InvalidDataException("the template's skeleton list doesn't name every bone");
				for (int i = 0; i < BoneCount; i++)
					animations.Skeleton.Add(first + i);
			}
			if (strands != null)
				((Dictionary<string, MyModelDummy>)tags["Dummies"])[DummyName] = strands.ToDummy();
		}

		/// <summary>Leaves a vertex only its weights on the head and neck; the head's alone when it has none.</summary>
		static void KeepToHead(HashSet<int> own, int head, ref Vector4I index, ref Vector4 weight)
		{
			float sum = 0;
			for (int k = 0; k < 4; k++)
			{
				float w = own.Contains(index[k]) ? weight[k] : 0;
				weight[k] = w;
				sum += w;
			}
			if (sum > 0.5f)
			{
				weight /= sum;
				return;
			}
			index = new Vector4I(head, 0, 0, 0);
			weight = new Vector4(1, 0, 0, 0);
		}

		/// <summary>Strands side by side (across the back), each a row of joints from the head down.</summary>
		public sealed class Strands
		{
			public int Count;
			public int Links;
			public Vector3[] Joints;    // Links + 1 per strand, the last its tip, in the model's space at rest
			public float[] Radii;       // half the hair's thickness at each

			float m_top;
			float m_step;
			float m_half;
			int m_back;             // how many of the strands lie across the back: the first ones
			Dictionary<int, int> m_front;   // the strand of each vertex of a lock in front of the shoulders
			HashSet<int> m_loose;

			/// <summary>Reads what ToDummy wrote; null when the model has none.</summary>
			public static Strands From(IDictionary<string, MyModelDummy> dummies)
			{
				if (dummies == null || !dummies.TryGetValue(DummyName, out MyModelDummy d) || d.CustomData == null)
					return null;
				int count = int.Parse((string)d.CustomData["Strands"], CultureInfo.InvariantCulture);
				int links = int.Parse((string)d.CustomData["Links"], CultureInfo.InvariantCulture);
				float[] n = Array.ConvertAll(((string)d.CustomData["Joints"]).Split(' '), x => float.Parse(x, CultureInfo.InvariantCulture));
				int joints = count * (links + 1);
				if (count < 1 || links < 1 || count * links > BoneCount || n.Length != 4 * joints)
					throw new System.IO.InvalidDataException("the model's hair strands are not as expected");
				var s = new Strands { Count = count, Links = links, Joints = new Vector3[joints], Radii = new float[joints] };
				for (int i = 0; i < joints; i++)
				{
					s.Joints[i] = new Vector3(n[4 * i], n[(4 * i) + 1], n[(4 * i) + 2]);
					s.Radii[i] = n[(4 * i) + 3];
				}
				return s;
			}

			/// <summary>Finds the strands in the hair's own mesh; null when none of it hangs.</summary>
			public static Strands Lay(List<int> faces, int[] source, Vector3[] at, Vector3 head, Look.Hang hang)
			{
				if (hang.Links < 1 || hang.Strands * hang.Links > BoneCount)
					throw new System.IO.InvalidDataException("a hairstyle hangs on more than " + BoneCount + " links");
				var s = new Strands { Count = hang.Strands, Links = hang.Links, m_top = head.Y + hang.Top, m_back = hang.Front ? hang.Strands - 2 : hang.Strands };
				s.m_loose = LooseVertices(faces, source, at, s.m_top - hang.Loose);
				if (s.m_loose.Count == 0)
					return null;
				List<float> heights = s.m_loose.Select(v => at[v].Y).ToList();
				heights.Sort();
				s.m_step = (s.m_top - heights[heights.Count / 100]) / s.Links;
				s.m_front = hang.Front ? s.FrontLocks(faces, source, at, head.Z) : new Dictionary<int, int>();
				s.m_half = Math.Max(1e-3f, s.m_loose.Where(v => !s.m_front.ContainsKey(v)).Select(v => Math.Abs(at[v].X)).DefaultIfEmpty(0).Max());
				int joints = s.Count * (s.Links + 1);
				s.Joints = new Vector3[joints];
				s.Radii = new float[joints];
				for (int i = 0; i < joints; i++)
				{
					int strand = i / (s.Links + 1);
					int link = i % (s.Links + 1);
					Vector3 sum = Vector3.Zero;
					float all = 0;
					var near = new List<KeyValuePair<float, float>>();
					foreach (int v in s.m_loose)
					{
						s.Place(v, at[v], out float across, out float along);
						float da = across - strand;
						float dl = along - link;
						float w = Math.Max(0, 1 - Math.Abs(da)) * (float)Math.Exp(-8 * dl * dl);
						if (w < 1e-3f)
							continue;
						sum += w * at[v];
						all += w;
						near.Add(new KeyValuePair<float, float>(at[v].Z, w));
					}
					Vector3 middle = all > 0 ? sum / all : (link > 0 ? s.Joints[i - 1] : head);
					middle.Y = s.m_top - (link * s.m_step);
					if (s.m_back > 1 && strand < s.m_back)
						middle.X = s.m_half * ((2f * strand / (s.m_back - 1)) - 1);
					s.Joints[i] = middle;

					// the depth that holds three quarters of the hair here
					float held = 0;
					foreach (KeyValuePair<float, float> v in near.OrderBy(v => Math.Abs(v.Key - middle.Z)))
					{
						held += v.Value;
						s.Radii[i] = Math.Abs(v.Key - middle.Z);
						if (held > 0.75f * all)
							break;
					}
					s.Radii[i] = MathHelper.Clamp(s.Radii[i], 0.004f, 0.035f);
				}
				return s;
			}

			/// <summary>Gives a hanging vertex its links; false when it stays with the head.</summary>
			public bool Weigh(int vertex, Vector3 at, int head, int first, ref Vector4I index, ref Vector4 weight)
			{
				if (!m_loose.Contains(vertex))
					return false;
				Place(vertex, at, out float across, out float along);
				float link = along - 0.5f;          // a link holds its middle fully, a joint is shared by the two that meet there
				if (link <= -1)
					return false;
				int l = (int)Math.Floor(Math.Min(link, Links - 1));
				float fl = Math.Min(link, Links - 1) - l;
				int c = Math.Min((int)across, Math.Max(0, Count - 2));
				float fc = Count > 1 ? across - c : 0;
				index = new Vector4I(Bone(c, l), Bone(c, l + 1), Bone(c + 1, l), Bone(c + 1, l + 1));
				weight = new Vector4((1 - fc) * (1 - fl), (1 - fc) * fl, fc * (1 - fl), fc * fl);
				for (int k = 0; k < 4; k++)
				{
					if (weight[k] <= 0)
						index[k] = 0;
				}
				return true;

				int Bone(int strand, int i) => i < 0 ? head : first + (Math.Min(strand, Count - 1) * Links) + Math.Min(i, Links - 1);
			}

			public MyModelDummy ToDummy()
			{
				var text = new StringBuilder();
				for (int i = 0; i < Joints.Length; i++)
				{
					foreach (float f in new[] { Joints[i].X, Joints[i].Y, Joints[i].Z, Radii[i] })
						text.Append(text.Length > 0 ? " " : string.Empty).Append(f.ToString("R", CultureInfo.InvariantCulture));
				}
				return new MyModelDummy
				{
					Name = DummyName,
					Matrix = Matrix.Identity,
					CustomData = new Dictionary<string, object>
					{
						{ "Strands", Count.ToString(CultureInfo.InvariantCulture) },
						{ "Links", Links.ToString(CultureInfo.InvariantCulture) },
						{ "Joints", text.ToString() },
					},
				};
			}

			/// <summary>The hair cards (joined faces) that reach below a height: a card moves as a whole or not at all.</summary>
			static HashSet<int> LooseVertices(List<int> faces, int[] source, Vector3[] at, float below)
			{
				Dictionary<int, int> card = Cards(faces, source);
				var lowest = new Dictionary<int, float>();
				foreach (KeyValuePair<int, int> v in card)
					lowest[v.Value] = Math.Min(at[v.Key].Y, lowest.TryGetValue(v.Value, out float y) ? y : float.MaxValue);
				return new HashSet<int>(card.Keys.Where(v => lowest[card[v]] < below));
			}

			/// <summary>Which card (joined faces) each vertex is part of, by one of its vertices.</summary>
			static Dictionary<int, int> Cards(List<int> faces, int[] source)
			{
				var parent = new Dictionary<int, int>();
				for (int i = 0; i + 2 < faces.Count; i += 3)
				{
					int a = Root(source[faces[i]]);
					parent[Root(source[faces[i + 1]])] = a;
					parent[Root(source[faces[i + 2]])] = a;
				}
				return parent.Keys.ToList().ToDictionary(v => v, Root);

				int Root(int v)
				{
					if (!parent.ContainsKey(v))
						parent[v] = v;
					while (parent[v] != v)
						v = parent[v] = parent[parent[v]];
					return v;
				}
			}

			/// <summary>
			/// The locks whose loose part lies before the neck's middle, with the left or right front strand each follows: a lock
			/// falls before or behind the shoulder as a whole, never half of each.
			/// </summary>
			Dictionary<int, int> FrontLocks(List<int> faces, int[] source, Vector3[] at, float middle)
			{
				Dictionary<int, int> card = Cards(faces, source);
				var sums = new Dictionary<int, Vector3>();
				foreach (int v in m_loose)
				{
					float below = Math.Max(0, m_top - at[v].Y);
					Vector3 sum = sums.TryGetValue(card[v], out Vector3 had) ? had : Vector3.Zero;
					sums[card[v]] = sum + (below * new Vector3(at[v].X, 0, at[v].Z - middle));
				}
				var front = new Dictionary<int, int>();
				foreach (int v in m_loose)
				{
					Vector3 sum = sums[card[v]];
					if (sum.Z < 0)
						front.Add(v, sum.X < 0 ? m_back : m_back + 1);
				}
				return front;
			}

			/// <summary>Where a point lies in the strands: across them (0 .. Count - 1), and down them in links.</summary>
			void Place(int vertex, Vector3 p, out float across, out float along)
			{
				if (m_front.TryGetValue(vertex, out int strand))
					across = strand;
				else
					across = m_back > 1 ? MathHelper.Clamp(((p.X / m_half) + 1) / 2 * (m_back - 1), 0, m_back - 1) : 0;
				along = (m_top - p.Y) / m_step;
			}
		}
	}
}

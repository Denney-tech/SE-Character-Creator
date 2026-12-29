using System;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Moves one character's long hair: each strand is a row of joints that hang from the head, pulled by gravity and by the
	/// character's own movement, held at their distances, eased towards how the hair was modelled and kept out of the body
	/// and its clothes. Everything is worked out in the character's own space, so a moving ship doesn't blow it about.
	/// </summary>
	public sealed class HairMotion
	{
		const double Step = 1.0 / 90;       // s, the longest step
		const int MaxSteps = 4;
		const int Settling = 90;            // steps that let the hair come to rest on a pose on its own
		const int Passes = 5;
		const double Drag = 4;              // 1/s
		const double MaxPull = 35;          // m/s²: the most the character's own movement throws the hair about with
		const double MaxSpeed = 5;          // m/s
		const double Near = 0.05;           // m: how far round a joint the body's surface counts
		const double Soft = 0.018;          // m: how fast that falls off
		const double Calm = 0.04;           // m/s: hair slower than this comes to rest
		const double Deep = 0.12;           // m: a joint further inside than this isn't pushed out
		const double Gap = 0.004;           // m between the hair and the skin or cloth

		readonly Rig m_rig;
		readonly HairShape m_shape;
		readonly V3[] m_at;
		readonly V3[] m_before;
		readonly V3[] m_speed;
		readonly V3[] m_goal;       // where the head alone would carry each joint
		readonly V3[] m_body;
		readonly V3[] m_normal;
		readonly V3[] m_pull;
		readonly bool[] m_touching;
		readonly int[][] m_close;   // the body's points near enough to each joint to matter this frame
		readonly int[] m_closeCount;
		bool m_started;
		MatrixD m_world0;           // the character's place at the last update, and at the one before
		MatrixD m_world1;
		double m_dt0;
		int m_known;

		public HairMotion(Rig rig, HairShape shape)
		{
			m_rig = rig;
			m_shape = shape;
			int n = shape.Rest.Length;
			m_at = new V3[n];
			m_before = new V3[n];
			m_speed = new V3[n];
			m_goal = new V3[n];
			m_pull = new V3[n];
			m_touching = new bool[n];
			m_closeCount = new int[n];
			m_close = new int[n][];
			for (int i = 0; i < n; i++)
				m_close[i] = new int[64];
			m_body = new V3[shape.Body.Length];
			m_normal = new V3[shape.Body.Length];
		}

		/// <summary>
		/// Moves the hair on by dt, or lets it settle when dt is 0 or it is new, and writes its bones' local pose. world and at
		/// are the finished pose; place is where the character stands (null: unknown), gravity in the world.
		/// </summary>
		public void Update(M3[] world, V3[] at, double dt, MatrixD? place, Vector3 gravity, M3[] local, V3[] t)
		{
			int head = m_rig.Head;
			for (int i = 0; i < m_goal.Length; i++)
				m_goal[i] = at[head] + (world[head] * m_shape.Rest[i]);
			Follow(world, at);
			V3 down = V3.From(gravity);
			if (place.HasValue)
			{
				MatrixD w = place.Value;
				down = Into(w, gravity);
				Pull(w, dt);
			}
			if (!m_started || dt <= 0)
			{
				Array.Copy(m_goal, m_at, m_at.Length);
				Array.Clear(m_speed, 0, m_speed.Length);
				Array.Clear(m_pull, 0, m_pull.Length);
				for (int i = 0; i < Settling; i++)
				{
					if (i % 10 == 0)
						Gather();
					Move(Step, down, 3 * Drag, world[head]);
				}
				Array.Clear(m_speed, 0, m_speed.Length);
				m_started = true;
			}
			else
			{
				double time = Math.Min(dt, MaxSteps * Step);
				Gather();
				int steps = (int)Math.Ceiling((time / Step) - 1e-6);
				for (int i = 0; i < steps; i++)
					Move(time / steps, down, Drag, world[head]);
			}
			Pose(world[head], at[head], local, t);
		}

		static double Square(V3 d) => (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z);

		static V3 Into(MatrixD world, Vector3D v) => new V3(Vector3D.Dot(v, world.Right), Vector3D.Dot(v, world.Up), Vector3D.Dot(v, world.Backward));

		/// <summary>The body's points in this pose.</summary>
		void Follow(M3[] world, V3[] at)
		{
			for (int i = 0; i < m_body.Length; i++)
			{
				HairShape.Point p = m_shape.Body[i];
				V3 where = V3.Zero;
				V3 normal = V3.Zero;
				for (int k = 0; k < p.Bones.Length; k++)
				{
					int b = p.Bones[k];
					where += (at[b] + (world[b] * p.At[k])) * p.Weights[k];
					normal += (world[b] * p.Normal[k]) * p.Weights[k];
				}
				m_body[i] = where;
				m_normal[i] = normal.Normalized;
			}
		}

		/// <summary>What each joint feels of the character speeding up, stopping and turning. A steady speed gives nothing.</summary>
		void Pull(MatrixD now, double dt)
		{
			if (dt <= 0)
				return;
			for (int i = 0; i < m_pull.Length; i++)
			{
				V3 pull = V3.Zero;
				if (m_known >= 2)
				{
					Vector3D p = m_at[i].ToVector3();
					Vector3D here = Vector3D.Transform(p, now);
					Vector3D speed = (here - Vector3D.Transform(p, m_world0)) / dt;
					Vector3D speed0 = (Vector3D.Transform(p, m_world0) - Vector3D.Transform(p, m_world1)) / m_dt0;
					pull = Into(now, (speed0 - speed) / dt);
					if (pull.Length > MaxPull)
						pull *= MaxPull / pull.Length;
				}
				m_pull[i] = (m_pull[i] * 0.6) + (pull * 0.4);
			}
			m_world1 = m_world0;
			m_world0 = now;
			m_dt0 = dt;
			m_known = Math.Min(2, m_known + 1);
		}

		/// <summary>Finds the points of the body each joint can meet before the next call.</summary>
		void Gather()
		{
			const double reach = Deep + 0.06;
			int joints = m_shape.Links + 1;
			for (int i = 0; i < m_at.Length; i++)
			{
				int n = 0;
				V3 p = m_at[i];
				V3 above = i % joints == 0 ? p : (p + m_at[i - 1]) * 0.5;
				for (int k = 0; k < m_body.Length; k++)
				{
					V3 b = m_body[k];
					if (Math.Abs(b.Y - p.Y) > 2 * reach || (Square(b - p) > reach * reach && Square(b - above) > reach * reach))
						continue;
					if (n == m_close[i].Length)
						Array.Resize(ref m_close[i], 2 * n);
					m_close[i][n++] = k;
				}
				m_closeCount[i] = n;
			}
		}

		void Move(double h, V3 gravity, double drag, M3 headNow)
		{
			int joints = m_shape.Links + 1;
			double keep = Math.Exp(-drag * h);
			for (int i = 0; i < m_at.Length; i++)
			{
				m_before[i] = m_at[i];
				m_touching[i] = false;
				if (i % joints == 0)
				{
					m_at[i] = m_goal[i];
					continue;
				}
				m_speed[i] = (m_speed[i] + ((gravity + m_pull[i]) * h)) * keep;
				if (m_speed[i].Length > MaxSpeed)
					m_speed[i] *= MaxSpeed / m_speed[i].Length;
				m_at[i] += m_speed[i] * h;

				// hair springs back to its shape, most at the head
				double share = (double)(i % joints) / m_shape.Links;
				V3 shaped = m_at[i - 1] + (headNow * (m_shape.Rest[i] - m_shape.Rest[i - 1]));
				m_at[i] += (shaped - m_at[i]) * (1 - Math.Exp(-(12 * (1 - share) * (1 - share) * h) - (0.6 * h)));
			}
			for (int pass = 0; pass < Passes; pass++)
			{
				for (int i = 0; i < m_at.Length; i++)
				{
					if (i % joints == 0)
						continue;
					Hold(i - 1, i, m_shape.Length[i], (i % joints) == 1 ? 0 : 0.5);
					if (i >= joints)
						Hold(i - joints, i, (m_shape.Rest[i] - m_shape.Rest[i - joints]).Length, 0.5, 0.5);
				}
				for (int i = 0; i < m_at.Length; i++)
				{
					if (i % joints == 0)
						continue;
					PushOut(i, i, 1);
					if (i % joints > 1)
						PushOut(i - 1, i, 0.5); // the first link starts in the hair on the head
				}
			}
			for (int i = 0; i < m_at.Length; i++)
			{
				if (i % joints == 0)
					continue;
				Hold(i - 1, i, m_shape.Length[i], 0);
				m_speed[i] = (m_at[i] - m_before[i]) * ((m_touching[i] ? 0.85 : 1) / h);
				if (m_speed[i].Length < Calm)
				{
					m_speed[i] = V3.Zero;
					if (Square(m_pull[i]) < 1)
						m_at[i] = m_before[i] + ((m_at[i] - m_before[i]) * 0.3);
				}
			}
		}

		/// <summary>Brings two joints to a distance, a moving by share of it and b by the rest.</summary>
		void Hold(int a, int b, double length, double share, double strength = 1)
		{
			V3 d = m_at[b] - m_at[a];
			double l = d.Length;
			if (l < 1e-9)
				return;
			V3 off = d * (strength * (l - length) / l);
			if (a % (m_shape.Links + 1) == 0)
				share = 0; // held by the head
			m_at[a] += off * share;
			m_at[b] -= off * (1 - share);
		}

		/// <summary>Moves the point at share t from joint a to joint b out of the body.</summary>
		void PushOut(int a, int b, double t)
		{
			V3 p = m_at[a] + ((m_at[b] - m_at[a]) * t);
			double radius = m_shape.Radius[a] + ((m_shape.Radius[b] - m_shape.Radius[a]) * t) + Gap;
			double sum = 0;
			double depth = 0;
			V3 normal = V3.Zero;
			double nearest = double.MaxValue;
			int closest = -1;
			int[] close = m_close[b];
			for (int c = 0; c < m_closeCount[b]; c++)
			{
				int i = close[c];
				V3 d = p - m_body[i];
				double q = Square(d);
				if (q < nearest)
				{
					nearest = q;
					closest = i;
				}
				if (q > Near * Near)
					continue;
				double w = Math.Exp(-q / (2 * Soft * Soft));
				sum += w;
				depth += w * V3.Dot(d, m_normal[i]);
				normal += m_normal[i] * w;
			}
			if (closest < 0 || nearest > Deep * Deep)
				return;
			if (sum > 1e-3)
			{
				depth /= sum;
				normal = normal.Normalized;
			}
			else
			{
				normal = m_normal[closest];
				depth = V3.Dot(p - m_body[closest], normal);
				if (depth >= 0)
					return;
			}
			double need = radius - depth;
			if (need <= 0)
				return;
			m_touching[b] = true;
			if (t >= 1 || a % (m_shape.Links + 1) == 0)
			{
				m_at[b] += normal * (need / t);
				return;
			}
			m_at[a] += normal * need;
			m_at[b] += normal * need;
		}

		void Pose(M3 headR, V3 headAt, M3[] local, V3[] t)
		{
			for (int i = 0; i < m_at.Length; i++)
			{
				int bone = m_shape.Bones[i];
				if (bone < 0)
					continue;

				// in the head's frame: turned from how the link rests to how it hangs now
				V3 now = headR.T * (m_at[i + 1] - m_at[i]);
				M3 rest = m_rig.BindR[bone];
				local[bone] = M3.Between(m_shape.Rest[i + 1] - m_shape.Rest[i], now) * rest;
				t[bone] = headR.T * (m_at[i] - headAt);
			}
		}
	}
}

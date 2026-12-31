using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using VRage.Game.Models;
using VRage.Utils;
using VRageMath;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// The clips a character without the space suit moves with (&lt;mod&gt;\CharacterCreator\Clips.bin, written by tools/clips.py).
	/// Each stands in for one of the game's, wherever the game's animation controller plays that one; the game's own plays on
	/// where there is none, and in a suit. Ours are the trunk's and legs'; the arms and hands go on as in the game's clip, hanging and swinging
	/// in the world as they do there, however upright the back is now.
	/// </summary>
	public sealed class Clips
	{
		public const string FileName = "Clips.bin";
		const int Magic = 0x504C4343;
		const string Folder = @"Models\Characters\Animations\";
		const string Women = @"Female\";
		const string Pelvis = "SE_RigPelvis";
		const string Chest = "SE_RigRibcage";

		const double Forward = 8;       // degrees the arms swing further ahead than in the game's, whose shoulders hang forward
		const double Closer = 7;        // degrees a man's arms hang closer to the body than in the game's, which are held off a suit
		const double Wrist = 0.45;      // how much of the wrists' bend stays: a glove hides how far it goes, a bare hand doesn't

		static readonly string[] UpperArms = { "SE_RigLUpperarm", "SE_RigRUpperarm" };
		static readonly string[] Palms = { "SE_RigLPalm", "SE_RigRPalm" };

		readonly Dictionary<MyAnimationClip, MyAnimationClip> m_bare = new Dictionary<MyAnimationClip, MyAnimationClip>(ByReference.Instance);
		readonly Dictionary<MyAnimationClip, MyAnimationClip> m_suited = new Dictionary<MyAnimationClip, MyAnimationClip>(ByReference.Instance);

		public int Count => m_bare.Count;

		/// <summary>The clips of a mod; none when it has no file. A clip the game no longer has is left out.</summary>
		public static Clips Load(string modRoot)
		{
			var clips = new Clips();
			string path = modRoot == null ? null : Path.Combine(modRoot, Presets.Folder, FileName);
			if (path == null || !File.Exists(path))
				return clips;
			using (var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8))
			{
				if (r.ReadInt32() != Magic)
					throw new InvalidDataException(path + " is not a clips file");
				for (int left = r.ReadInt32(); left > 0; left--)
				{
					string name = r.ReadString();
					var read = new MyAnimationClip { Name = "CharacterCreator " + name, Duration = r.ReadSingle() };
					int frames = r.ReadInt32(), bones = r.ReadInt32();
					if (frames < 2 || bones < 1 || !(read.Duration > 0))
						throw new InvalidDataException(path + ": the clip " + name + " is empty");
					var pelvis = new Vector3[frames];
					for (int i = 0; i < frames; i++)
						pelvis[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
					var turns = new Dictionary<string, Quaternion[]>();
					for (int b = 0; b < bones; b++)
					{
						string bone = r.ReadString();
						var turn = new Quaternion[frames];
						for (int i = 0; i < frames; i++)
							turn[i] = Quaternion.Normalize(new Quaternion(r.ReadInt16(), r.ReadInt16(), r.ReadInt16(), r.ReadInt16()));
						turns[bone] = turn;
					}
					List<MyAnimationClip> games = MyModels.GetModelOnlyAnimationData(Folder + name + ".mwm")?.Animations?.Clips;
					if (games == null || games.Count == 0)
					{
						MyLog.Default.WriteLine("CharacterCreator: the game has no clip " + name + "; it is left as it is");
						continue;
					}
					bool isWomens = name.StartsWith(Women, StringComparison.Ordinal);
					MyModelBone[] body = Rig.BaseBones(isWomens ? Rig.Female : Rig.Male) ?? throw new InvalidDataException("the game's body has no bones");
					Fill(read, games[0], pelvis, turns, body, isWomens ? 0 : Closer);
					clips.m_bare[games[0]] = read;
					clips.m_suited[read] = games[0];
				}
			}
			return clips;
		}

		/// <summary>The clip to play in place of this one, or null to leave it.</summary>
		public MyAnimationClip Instead(MyAnimationClip playing, bool bare)
		{
			if (playing == null)
				return null;
			return (bare ? m_bare : m_suited).TryGetValue(playing, out MyAnimationClip other) ? other : null;
		}

		/// <summary>Our turns with the game's joint places; bones ours doesn't name (hands, dummies, the helmet) move as in the game's.</summary>
		static void Fill(MyAnimationClip clip, MyAnimationClip game, Vector3[] pelvis, Dictionary<string, Quaternion[]> turns, MyModelBone[] body, double inward)
		{
			double step = clip.Duration / (pelvis.Length - 1);
			Arms(game, turns, body, pelvis.Length, step, inward);
			foreach (MyAnimationClip.Bone from in game.Bones)
			{
				if (from.Keyframes.Length == 0 || !turns.TryGetValue(from.Name, out Quaternion[] turn))
				{
					clip.Bones.Add(from);
					continue;
				}
				var bone = new MyAnimationClip.Bone(turn.Length) { Name = from.Name };
				for (int i = 0; i < turn.Length; i++)
				{
					bone.Keyframes[i] = new MyAnimationClip.Keyframe
					{
						Rotation = turn[i],
						Translation = from.Name == Pelvis ? pelvis[i] : from.Keyframes[0].Translation,
						Time = i * step,
						InvTimeDiff = i == 0 ? 0 : (float)(1 / step),
					};
				}
				clip.Bones.Add(bone);
			}
		}

		/// <summary>Turns the upper arms on our chest so that they point where the game's do, seen from the way the chest faces.</summary>
		static void Arms(MyAnimationClip game, Dictionary<string, Quaternion[]> turns, MyModelBone[] body, int frames, double step, double inward)
		{
			var index = new Dictionary<string, int>();
			for (int i = 0; i < body.Length; i++)
				index[body[i].Name] = i;
			var keys = new Dictionary<string, MyAnimationClip.Keyframe[]>();
			foreach (MyAnimationClip.Bone b in game.Bones)
				keys[b.Name] = b.Keyframes;
			int chest = index[Chest];
			M3 chestRest = World(chest, i => Rig.FromRow(body[i].Transform));
			var theirs = new M3[frames][];      // by frame: the chest, the upper arms
			var ours = new M3[frames][];        // ... the chest, the collarbones
			V3 front = V3.Zero, frontNow = V3.Zero;
			for (int f = 0; f < frames; f++)
			{
				double time = f * step;
				M3 Game(int i) => keys.TryGetValue(body[i].Name, out MyAnimationClip.Keyframe[] k) && k.Length > 0 ? M3.FromQuat(At(k, time)) : Rig.FromRow(body[i].Transform);
				M3 Now(int i) => turns.TryGetValue(body[i].Name, out Quaternion[] t) ? M3.FromQuat(t[f]) : Game(i);
				theirs[f] = new[] { World(chest, Game), World(index[UpperArms[0]], Game), World(index[UpperArms[1]], Game) };
				ours[f] = new[] { World(chest, Now), World(body[index[UpperArms[0]]].Parent, Now), World(body[index[UpperArms[1]]].Parent, Now) };
				front += theirs[f][0] * (chestRest.T * new V3(0, 0, -1));
				frontNow += ours[f][0] * (chestRest.T * new V3(0, 0, -1));
			}
			double way = Math.Atan2(-frontNow.X, -frontNow.Z);
			M3 face = M3.FromRotVec(new V3(Math.Cos(way), 0, -Math.Sin(way)) * (Forward * Math.PI / 180)) * M3.FromRotVec(new V3(0, way - Math.Atan2(-front.X, -front.Z), 0));
			for (int side = 0; side < 2; side++)
			{
				M3 closer = M3.FromRotVec(new V3(Math.Sin(way), 0, Math.Cos(way)) * ((side == 0 ? 1 : -1) * inward * Math.PI / 180));
				var turn = new Quaternion[frames];
				for (int f = 0; f < frames; f++)
					turn[f] = (ours[f][side + 1].T * closer * face * theirs[f][side + 1]).ToQuat();
				turns[UpperArms[side]] = turn;

				int palm = index[Palms[side]];
				M3 rest = Rig.FromRow(body[palm].Transform);
				turn = new Quaternion[frames];
				for (int f = 0; f < frames; f++)
					turn[f] = keys.TryGetValue(Palms[side], out MyAnimationClip.Keyframe[] k) && k.Length > 0 ? (rest * (rest.T * M3.FromQuat(At(k, f * step))).Frac(Wrist)).ToQuat() : rest.ToQuat();
				turns[Palms[side]] = turn;
			}

			M3 World(int i, Func<int, M3> local)
			{
				M3 w = local(i);
				for (int p = body[i].Parent; p >= 0; p = body[p].Parent)
					w = local(p) * w;
				return w;
			}
		}

		/// <summary>A bone's turn at a time, as the game's track reads it.</summary>
		static Quaternion At(MyAnimationClip.Keyframe[] keys, double time)
		{
			int next = 0;
			while (next < keys.Length - 1 && keys[next].Time < time)
				next++;
			if (next == 0)
				return keys[0].Rotation;
			MyAnimationClip.Keyframe a = keys[next - 1], b = keys[next];
			double share = b.Time > a.Time ? (time - a.Time) / (b.Time - a.Time) : 1;
			return Quaternion.Slerp(a.Rotation, b.Rotation, (float)Math.Min(1, share));
		}

		sealed class ByReference : IEqualityComparer<MyAnimationClip>
		{
			public static readonly ByReference Instance = new ByReference();

			public bool Equals(MyAnimationClip x, MyAnimationClip y) => ReferenceEquals(x, y);

			public int GetHashCode(MyAnimationClip obj) => RuntimeHelpers.GetHashCode(obj);
		}
	}
}

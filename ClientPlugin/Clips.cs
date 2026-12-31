using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using VRage.Game.Models;
using VRage.Utils;
using VRageMath;
using VRageRender.Animations;

namespace CharacterCreator
{
	/// <summary>
	/// The clips a character without the space suit moves with (&lt;mod&gt;\CharacterCreator\Clips.bin, written by tools/clips.py).
	/// Each stands in for one of the game's, wherever the game's animation controller plays that one; the game's own plays on
	/// where there is none, and in a suit.
	/// </summary>
	public sealed class Clips
	{
		public const string FileName = "Clips.bin";
		const int Magic = 0x504C4343;
		const string Folder = @"Models\Characters\Animations\";
		const string Pelvis = "SE_RigPelvis";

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
					Fill(read, games[0], pelvis, turns);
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

		/// <summary>Our turns with the game's joint places; bones ours doesn't name (dummies, the helmet) move as in the game's.</summary>
		static void Fill(MyAnimationClip clip, MyAnimationClip game, Vector3[] pelvis, Dictionary<string, Quaternion[]> turns)
		{
			foreach (MyAnimationClip.Bone from in game.Bones)
			{
				if (from.Keyframes.Length == 0 || !turns.TryGetValue(from.Name, out Quaternion[] turn))
				{
					clip.Bones.Add(from);
					continue;
				}
				var bone = new MyAnimationClip.Bone(turn.Length) { Name = from.Name };
				double step = clip.Duration / (turn.Length - 1);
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

		sealed class ByReference : IEqualityComparer<MyAnimationClip>
		{
			public static readonly ByReference Instance = new ByReference();

			public bool Equals(MyAnimationClip x, MyAnimationClip y) => ReferenceEquals(x, y);

			public int GetHashCode(MyAnimationClip obj) => RuntimeHelpers.GetHashCode(obj);
		}
	}
}

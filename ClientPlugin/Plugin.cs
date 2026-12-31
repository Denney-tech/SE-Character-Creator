using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Game.World;
using VRage.Plugins;
using VRage.Utils;

namespace CharacterCreator
{
	/// <summary>
	/// SE Character Creator. This version draws each character a mod builds with the character creator with a model
	/// baked from that character's preset (see Bodies), and adapts the game's own animations to characters built on
	/// their own skeleton (recognised by their extra neck joints): one animation set for every body, with a natural
	/// posture, hands and feet where the game's seats, ladders and tools expect them, and arms resting on the legs
	/// instead of passing through them. The player's own character wears the body and clothes chosen for it (see BodyScreen,
	/// OutfitScreen and OwnBody). Every other character looks and animates exactly as in the game.
	///
	/// It changes only what this machine draws and animates: no game rule, no saved data, no network traffic. Each
	/// part is patched on its own, so a game update that breaks one leaves the others working; only the pose step
	/// needs the clip step, and stays off without it.
	/// </summary>
	public class Plugin : IPlugin, IDisposable
	{
		public const string Name = "CharacterCreator";

		Harmony m_harmony;

		[MethodImpl(MethodImplOptions.NoInlining)]
		public void Init(object gameInstance)
		{
			Patches.Settings = Settings.Load();
			m_harmony = new Harmony(Name);
			Patch("character models", Patches.ApplyModels);
			Patch("clip offsets", Patches.ApplyTracks);
			Patch("poses", Patches.ApplyPose);
			Patch("model swap", Bodies.Apply);
			Patch("Character screen", CharacterPanel.Apply);
			Patch("Character tab", CharacterTab.Apply);
			Patch("world unloading", h => MySession.OnUnloaded += Forget);
			MyLog.Default.WriteLine("CharacterCreator: loaded, " + Patches.Settings);
		}

		public void Update() => OwnBody.Update();

		public void Dispose()
		{
			// Deliberately not UnpatchAll: that would remove every other plugin's patches too.
			MySession.OnUnloaded -= Forget;
			m_harmony = null;
			GC.SuppressFinalize(this);
		}

		/// <summary>A world was left: mods may be updated before the next one, so nothing read from them is kept.</summary>
		static void Forget()
		{
			OwnBody.Reset();
			Bodies.Reset();
			Patches.Reset();
		}

		void Patch(string what, Action<Harmony> apply)
		{
			try
			{
				apply(m_harmony);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: patching the " + what + " failed, it stays the game's: " + e);
			}
		}
	}
}

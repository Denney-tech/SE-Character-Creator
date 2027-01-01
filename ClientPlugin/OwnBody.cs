using System;
using System.Collections.Generic;
using ParallelTasks;
using Sandbox.Definitions;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using VRage.Game;
using VRage.Game.Models;
using VRage.Utils;
using VRageMath;

namespace CharacterCreator
{
	/// <summary>
	/// Keeps the player's own character in the body the player set with the sliders. Each frame it compares the model
	/// the character draws with the one it should: the sliders' while their screen is open, else the saved body in
	/// the saved outfit, else the character's own preset. When they differ, the right model is baked and loaded in the background and put on
	/// (see Refit). That covers a changed slider, OK and Cancel, spawning, another character and loading a world.
	/// Everything here but Job.Run is on the game's main thread.
	/// </summary>
	public static class OwnBody
	{
		static readonly HashSet<string> s_failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		static MyCharacterDefinition s_definition;      // the character the next three belong to
		static Kit s_kit;                               // null: not one of ours
		static IDictionary<string, float> s_preset;
		static string s_wanted;                         // the model it should draw; null: to be worked out
		static IDictionary<string, float> s_wantedValues;
		static Dress s_wantedDress;
		static bool s_wantedIsPreview;
		static bool s_noted;                            // Bodies knows the character wears it

		static Dye.Colours s_colours;                   // the character's and its faction's
		static int s_colouredAt;
		static bool s_takesColours;                     // what was chosen to wear may follow them, even if it can't be put on

		static Appearance s_appearance;                 // null: read the file again
		static string s_previewKit;
		static Dictionary<string, float> s_preview;
		static Outfit s_previewOutfit;                  // null: the saved one
		static Job s_job;
		static bool s_off;

		/// <summary>Shows these values on the character until EndPreview, with nothing on: clothes would hide the shape.</summary>
		public static void Preview(string kit, IDictionary<string, float> values)
		{
			s_previewKit = kit;
			s_preview = new Dictionary<string, float>(values, StringComparer.OrdinalIgnoreCase);
			s_wanted = null;
		}

		/// <summary>Shows the saved body in this outfit until EndPreview.</summary>
		public static void Preview(string kit, Outfit outfit)
		{
			s_previewKit = kit;
			s_previewOutfit = outfit.Copy();
			s_wanted = null;
		}

		/// <summary>Back to the saved body and outfit.</summary>
		public static void EndPreview()
		{
			s_preview = null;
			s_previewOutfit = null;
			s_wanted = null;
			Paint.Forget();
		}

		/// <summary>The saved file changed.</summary>
		public static void Reload()
		{
			s_appearance = null;
			s_wanted = null;
		}

		/// <summary>A world was left: nothing read from its mods is kept, and what failed is tried again.</summary>
		public static void Reset()
		{
			EndPreview();
			Reload();
			s_definition = null;
			s_kit = null;
			s_preset = null;
			s_wantedValues = null;
			s_job = null;
			s_failed.Clear();
			s_off = false;
		}

		public static void Update()
		{
			Leftovers.Update(MySession.Static?.LocalCharacter?.Model?.AssetName, s_wanted, s_job?.Path);
			if (s_off || !Patches.Settings.Enabled || !Patches.Settings.Bake)
				return;
			try
			{
				MyCharacter character = MySession.Static?.LocalCharacter;
				if (character == null || character.Closed || character.MarkedForClose || character.IsDead || !character.InScene || character.Definition == null)
					return;
				Know(character.Definition);
				if (s_kit == null)
					return;
				Follow(character);
				if (s_wanted == null)
					Decide();
				if (s_failed.Contains(s_wanted))
					return;
				if (string.Equals(character.Model?.AssetName, s_wanted, StringComparison.OrdinalIgnoreCase))
				{
					if (!s_noted)
						Bodies.Worn(s_wanted, lasting: !s_wantedIsPreview);
					s_noted = true;
					return;
				}
				if (s_job != null && !s_job.Done)
					return;
				Job job = s_job;
				s_job = null;
				if (job == null || job.Path != s_wanted)
				{
					Leftovers.Note(s_wanted);
					s_job = new Job(s_kit, s_wantedValues, s_wantedDress, s_wanted);
					Parallel.Start(s_job.Run);
					return;
				}
				if (job.Error != null)
				{
					Fail(job.Path, job.Error);
					return;
				}
				PutOn(character, job.Model);
				if (!s_wantedIsPreview)
					Paint.Forget();
			}
			catch (Exception e)
			{
				s_off = true;
				MyLog.Default.WriteLine("CharacterCreator: the sliders' body can't be put on the character, it keeps the one it has: " + e);
			}
		}

		/// <summary>The colours clothes can take over from a character: its suit's, and its faction's.</summary>
		public static Dye.Colours ColoursOf(MyCharacter character)
		{
			var colours = default(Dye.Colours);
			if (character == null)
				return colours;
			colours.Suit = Rgb(character.ColorMask);
			MyFaction faction = MySession.Static?.Factions?.GetPlayerFaction(character.GetPlayerIdentityId());
			if (faction != null)
			{
				colours.Faction = Rgb(faction.CustomColor);
				colours.Ink = Rgb(faction.IconColor);
				colours.Icon = faction.FactionIcon?.String;
			}
			return colours;

			int Rgb(Vector3 mask)
			{
				Color c = MyColorPickerConstants.HSVOffsetToHSV(mask).HSVtoColor();
				return (c.R << 16) | (c.G << 8) | c.B;
			}
		}

		static void PutOn(MyCharacter character, MyModel model)
		{
			string problem = Refit.Problem(character, model);
			if (problem != null)
			{
				Fail(s_wanted, new InvalidOperationException(problem));
				return;
			}
			Refit.PutOn(character, model);
		}

		static void Fail(string path, Exception e)
		{
			s_failed.Add(path);
			if (s_wantedDress.IsBare || path != s_wanted)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not make your character's body, it keeps the one it has: " + e);
				return;
			}
			s_wanted = null;            // Decide now leaves the clothes out
			MyLog.Default.WriteLine("CharacterCreator: could not dress your character, it goes without what you chose: " + e);
		}

		/// <summary>Looks a character definition up once, not each frame.</summary>
		static void Know(MyCharacterDefinition definition)
		{
			if (definition == s_definition)
				return;
			s_definition = definition;
			s_wanted = null;
			s_kit = null;
			try
			{
				if (Bodies.Describe(definition, out Kit kit, out Presets presets, out _))
				{
					s_kit = kit;
					s_preset = presets.Values(presets.Find(definition.Id.SubtypeName));
				}
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not read how " + definition.Id.SubtypeName + " is built, it keeps its own model: " + e);
			}
		}

		/// <summary>Looks twice a second whether the character's or its faction's colours have changed.</summary>
		static void Follow(MyCharacter character)
		{
			if (s_wanted != null && Environment.TickCount - s_colouredAt < 500)
				return;
			s_colouredAt = Environment.TickCount;
			Dye.Colours now = ColoursOf(character);
			if (now.Equals(s_colours))
				return;
			s_colours = now;
			if (s_takesColours)
				s_wanted = null;
		}

		static void Decide()
		{
			if (s_appearance == null)
			{
				try
				{
					s_appearance = Appearance.Load();
				}
				catch (Exception e)
				{
					s_appearance = new Appearance(); // only read here, never saved: the file stays as it is
					MyLog.Default.WriteLine("CharacterCreator: could not read " + Appearance.FilePath + ", characters keep their presets: " + e);
				}
			}
			s_wantedIsPreview = (s_preview != null || s_previewOutfit != null) && string.Equals(s_previewKit, s_kit.Name, StringComparison.OrdinalIgnoreCase);
			bool shaping = s_wantedIsPreview && s_preview != null;
			s_wantedValues = shaping ? s_preview : Appearance.Over(s_preset, s_appearance.Body(s_kit.Name));
			Outfit outfit = shaping ? null : s_wantedIsPreview ? s_previewOutfit : s_appearance.Outfit(s_kit.Name);
			s_wantedDress = Dress.For(s_kit, Bodies.ClothesFor(s_kit), outfit, s_colours);
			s_takesColours = s_wantedDress.Worn.Count > 0;
			try
			{
				s_wanted = Bodies.PathFor(s_kit, s_wantedValues, s_wantedDress);
			}
			catch (Exception e) when (!s_wantedDress.IsBare)
			{
				s_wanted = null;
				MyLog.Default.WriteLine("CharacterCreator: could not dress your character, it goes without what you chose: " + e);
			}
			if (s_wanted == null || (s_failed.Contains(s_wanted) && !s_wantedDress.IsBare))
			{
				s_wantedDress = Dress.None;
				s_wanted = Bodies.PathFor(s_kit, s_wantedValues, s_wantedDress);
			}
			s_noted = false;
		}

		/// <summary>Bakes and loads one model on a worker thread.</summary>
		sealed class Job
		{
			public readonly string Path;
			public MyModel Model;
			public Exception Error;
			readonly Kit m_kit;
			readonly IDictionary<string, float> m_values;
			readonly Dress m_dress;
			volatile bool m_done;

			public Job(Kit kit, IDictionary<string, float> values, Dress dress, string path)
			{
				m_kit = kit;
				m_values = values;
				m_dress = dress;
				Path = path;
			}

			/// <summary>True once Model or Error is set.</summary>
			public bool Done => m_done;

			public void Run()
			{
				Bodies.Pin(Path);
				try
				{
					Bodies.Make(m_kit, m_values, m_dress, Path, "your body");
					Model = MyModels.GetModelOnlyData(Path);
					if (Model.Bones == null)
						Model.LoadAnimationData(forceReload: true);
				}
				catch (Exception e)
				{
					Error = e;
				}
				finally
				{
					Bodies.Unpin(Path);
				}
				m_done = true;
			}
		}
	}
}

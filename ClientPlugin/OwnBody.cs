using System;
using System.Collections.Generic;
using ParallelTasks;
using Sandbox.Definitions;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using VRage.Game.Models;
using VRage.Utils;

namespace CharacterCreator
{
	/// <summary>
	/// Keeps the player's own character in the body the player set with the sliders. Each frame it compares the model
	/// the character draws with the one it should: the sliders' while their screen is open, else the saved body, else
	/// the character's own preset. When they differ, the right model is baked and loaded in the background and put on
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
		static bool s_wantedIsPreview;
		static bool s_noted;                            // Bodies knows the character wears it

		static Appearance s_appearance;                 // null: read the file again
		static string s_previewKit;
		static Dictionary<string, float> s_preview;
		static Job s_job;
		static bool s_off;

		/// <summary>Shows these values on the character until EndPreview.</summary>
		public static void Preview(string kit, IDictionary<string, float> values)
		{
			s_previewKit = kit;
			s_preview = new Dictionary<string, float>(values, StringComparer.OrdinalIgnoreCase);
			s_wanted = null;
		}

		/// <summary>Back to the saved body.</summary>
		public static void EndPreview()
		{
			s_preview = null;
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
					s_job = new Job(s_kit, s_wantedValues, s_wanted);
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
			MyLog.Default.WriteLine("CharacterCreator: could not make your character's body, it keeps the one it has: " + e);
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
			s_wantedIsPreview = s_preview != null && string.Equals(s_previewKit, s_kit.Name, StringComparison.OrdinalIgnoreCase);
			s_wantedValues = s_wantedIsPreview ? s_preview : Appearance.Over(s_preset, s_appearance.Body(s_kit.Name));
			s_wanted = Bodies.PathFor(s_kit, s_wantedValues);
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
			volatile bool m_done;

			public Job(Kit kit, IDictionary<string, float> values, string path)
			{
				m_kit = kit;
				m_values = values;
				Path = path;
			}

			/// <summary>True once Model or Error is set.</summary>
			public bool Done => m_done;

			public void Run()
			{
				Bodies.Pin(Path);
				try
				{
					Bodies.Make(m_kit, m_values, Path, "your body");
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

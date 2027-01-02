using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using VRage.FileSystem;
using VRage.Game.Entity;
using VRage.Game.Models;
using VRage.Utils;
using VRageRender;
using VRageRender.Messages;

namespace CharacterCreator
{
	/// <summary>
	/// Draws each character the character creator builds with a model baked from its preset, on this machine only.
	/// The character keeps its definition, so game rules, saves and other players see the same character as before;
	/// players without the plugin see the definition's own model. Baked models are cached by kit and values in
	/// &lt;user data&gt;\CharacterCreator\Models, the most recently used ones kept.
	/// </summary>
	public static class Bodies
	{
		/// <summary>How many baked models stay on disk (about 8 MB each).</summary>
		const int KeepModels = 50;

		/// <summary>The same for painted textures (a skin is about 6 MB, hair 1.4 MB).</summary>
		const int KeepTextures = 80;

		static readonly object s_lock = new object();
		static readonly object s_bakeLock = new object();     // one bake at a time; taken after s_lock, never before it
		static readonly Dictionary<string, Presets> s_mods = new Dictionary<string, Presets>(StringComparer.OrdinalIgnoreCase);
		static readonly HashSet<string> s_failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		static readonly HashSet<string> s_used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // this game run
		static readonly Dictionary<string, int> s_pinned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);  // being made or loaded, by how many jobs
		static readonly Dictionary<string, string[]> s_textures = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase); // each model's painted ones
		static readonly Dictionary<string, Clothes> s_clothes = new Dictionary<string, Clothes>(StringComparer.OrdinalIgnoreCase);    // by the kit's mod
		static Clips s_clips;               // this world's
		static List<string> s_addOns;       // this world's; null until asked for
		static bool s_patchFailed;

		public static string CacheFolder => Path.Combine(MyFileSystem.UserDataPath, "CharacterCreator", "Models");

		public static string TextureFolder => Path.Combine(MyFileSystem.UserDataPath, "CharacterCreator", "Textures");

		/// <summary>The clips a character without the space suit moves with; null before one of ours was seen.</summary>
		public static Clips Clips => s_clips ?? (Patches.Settings.ClipsFrom == null ? null : s_clips = ClipsOf(Patches.Settings.ClipsFrom));

		public static void Apply(Harmony h)
		{
			h.Patch(
				AccessTools.Method(typeof(MySkinnedEntity), nameof(MySkinnedEntity.Init), new[] { typeof(StringBuilder), typeof(string), typeof(MyEntity), typeof(float?), typeof(string) }),
				prefix: new HarmonyMethod(typeof(Bodies), nameof(InitPrefix)));
		}

		/// <summary>A world was left: mods and their presets are read again in the next one, and failed bakes retried.</summary>
		public static void Reset()
		{
			lock (s_lock)
			{
				s_mods.Clear();
				s_clothes.Clear();
				s_failed.Clear();
				s_addOns = null;
				s_clips = null;
				Kit.Reset();
			}
		}

		/// <summary>The kit, presets and preset behind a character definition; false when it isn't one of ours.</summary>
		public static bool Describe(MyCharacterDefinition definition, out Kit kit, out Presets presets, out string preset)
		{
			kit = null;
			presets = null;
			preset = null;
			string modRoot = definition?.Context?.ModPath;
			if (string.IsNullOrEmpty(modRoot) || definition.Context.IsBaseGame)
				return false;
			lock (s_lock)
			{
				if (!s_mods.TryGetValue(modRoot, out presets))
				{
					presets = Presets.Load(modRoot);
					s_mods.Add(modRoot, presets);
					// not every mod with characters has clips
					if (presets != null && (s_clips == null || s_clips.Count == 0))
						s_clips = ClipsOf(modRoot);
				}
				Presets.Body body = presets?.Find(definition.Id.SubtypeName);
				if (body == null)
					return false;
				kit = Kit.Open(Path.Combine(modRoot, Presets.Folder, body.Kit), modRoot, s_addOns ?? (s_addOns = AddOns.Find()));
				foreach (Heritage group in presets.Heritages(body.Kit))
					group.Join(kit.Look.Choices(Look.Hair));
				preset = body.Preset;
				return true;
			}
		}

		/// <summary>The clothes there are for a kit in this world: its own mod's and the add-ons'.</summary>
		public static Clothes ClothesFor(Kit kit)
		{
			lock (s_lock)
			{
				if (!s_clothes.TryGetValue(kit.ModRoot, out Clothes clothes))
				{
					var roots = new List<string> { kit.ModRoot };
					foreach (string root in s_addOns ?? (s_addOns = AddOns.Find()))
					{
						if (!string.Equals(root, kit.ModRoot, StringComparison.OrdinalIgnoreCase))
							roots.Add(root);
					}
					clothes = Clothes.Load(roots);
					s_clothes.Add(kit.ModRoot, clothes);
				}
				return clothes;
			}
		}

		/// <summary>Where the baked model for these values and what is worn is, or would be.</summary>
		public static string PathFor(Kit kit, IDictionary<string, float> values, Dress dress) =>
			Path.Combine(CacheFolder, Baker.CacheName(kit, values, suit: dress.Suit, worn: dress.Worn, emblems: dress.Emblems));

		/// <summary>Bakes a model and paints its textures unless they are there already. Safe on any thread; throws when it fails.</summary>
		public static void Make(Kit kit, IDictionary<string, float> values, Dress dress, string path, string what)
		{
			lock (s_bakeLock)
			{
				List<Paint.Texture> textures = Paint.Plan(kit, values, TextureFolder);
				textures.AddRange(Dye.Plan(dress.Worn, TextureFolder));
				textures.AddRange(Emblem.Plan(dress.Emblems, TextureFolder));
				lock (s_textures)
					s_textures[path] = textures.ConvertAll(t => t.Path).ToArray();
				var watch = Stopwatch.StartNew();
				bool there = File.Exists(path);
				int painted = 0;
				foreach (Paint.Texture t in textures)
				{
					if (File.Exists(t.Path))
						continue;
					Paint.Make(t);
					painted++;
				}
				long paint = watch.ElapsedMilliseconds;

				// The renderer doesn't load a texture again that DropTextures unloaded, when a body comes back to it: it shows
				// a tiny blurred copy (pale skin, no makeup). Asking for it, as for any preloaded texture, does. Not before
				// s_textures has it, or a drop could follow.
				MyRenderProxy.PreloadTextures(textures.ConvertAll(t => t.Path), TextureType.ColorMetal);
				if (!there)
					Baker.Bake(kit, values, path, textures, suit: dress.Suit, worn: dress.Worn, emblems: dress.Emblems);
				if (!there || painted > 0)
					MyLog.Default.WriteLine("CharacterCreator: made " + what + " in " + watch.ElapsedMilliseconds + " ms (" + painted + " textures in " + paint + " ms): " + path);
			}
		}

		/// <summary>Keeps this model's file, which may not be there yet, until as many calls of Unpin: it is being made or loaded.</summary>
		public static void Pin(string path)
		{
			lock (s_lock)
			{
				s_pinned.TryGetValue(path, out int jobs);
				s_pinned[path] = jobs + 1;
			}
		}

		public static void Unpin(string path)
		{
			lock (s_lock)
			{
				if (s_pinned.TryGetValue(path, out int jobs) && jobs > 1)
					s_pinned[path] = jobs - 1;
				else
					s_pinned.Remove(path);
			}
		}

		/// <summary>A model made by Make is on a character now. One that lasts is kept on disk while the game runs.</summary>
		public static void Worn(string path, bool lasting)
		{
			lock (s_lock)
			{
				if (lasting && s_used.Add(path))
					Touch(path);
				Prune();
			}
		}

		/// <summary>Whether a character other than a passing preview uses this model in this game run.</summary>
		public static bool Lasting(string path)
		{
			lock (s_lock)
				return s_used.Contains(path);
		}

		/// <summary>Frees a passing preview's model data and, if asked, its file. Does nothing to a lasting one.</summary>
		public static void Discard(string path, bool deleteFile)
		{
			lock (s_lock)
			{
				if (s_used.Contains(path))
					return;
				MyModel model = MyModels.GetModel(path);
				if (model != null)
				{
					Patches.Forget(model);
					model.UnloadData();
				}
				if (!deleteFile)
					return;
				DropTextures(path);
				try
				{
					File.Delete(path);
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					// Prune gets it later
				}
			}
		}

		/// <summary>The baked model for a character definition, baking it if needed; null when it isn't one of ours.</summary>
		public static string ModelFor(MyCharacterDefinition definition)
		{
			string modRoot = definition?.Context?.ModPath;
			if (string.IsNullOrEmpty(modRoot) || definition.Context.IsBaseGame)
				return null;
			string character = definition.Id.SubtypeName;
			string failure = modRoot + "|" + character;
			lock (s_lock)
			{
				if (s_failed.Contains(failure))
					return null;
				try
				{
					if (!Describe(definition, out Kit kit, out Presets presets, out string preset))
						return null;
					IDictionary<string, float> values = presets.Values(presets.Find(character));
					string path = PathFor(kit, values, Dress.None);
					Make(kit, values, Dress.None, path, character + " (preset " + preset + ")");
					Paint.Forget();
					if (s_used.Add(path))
					{
						WarnUnknown(kit, preset, values);
						Touch(path);
						Prune();
					}
					return path;
				}
				catch (Exception e)
				{
					s_failed.Add(failure);
					MyLog.Default.WriteLine("CharacterCreator: could not bake " + character + ", it keeps its own model: " + e);
					return null;
				}
			}
		}

		/// <summary>A mod's clips; none when they can't be read, so that they are tried once.</summary>
		static Clips ClipsOf(string modRoot)
		{
			try
			{
				Clips clips = Clips.Load(modRoot);
				MyLog.Default.WriteLine("CharacterCreator: " + clips.Count + " clips for characters without the space suit");
				return clips;
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: the clips could not be read, the game's stay: " + e);
				return new Clips();
			}
		}

		static void WarnUnknown(Kit kit, string preset, IDictionary<string, float> values)
		{
			foreach (string name in values.Keys)
			{
				if (kit.Find(name) == null)
					MyLog.Default.WriteLine("CharacterCreator: preset " + preset + " sets " + name + ", which kit " + kit.Name + " doesn't have; ignored");
			}
		}

		/// <summary>Takes the textures only this model showed out of the renderer; their files stay for the next time.</summary>
		static void DropTextures(string path)
		{
			lock (s_textures)
			{
				if (!s_textures.TryGetValue(path, out string[] own))
					return;
				s_textures.Remove(path);
				foreach (string t in own)
				{
					if (!s_textures.Values.Any(others => others.Contains(t)))
						MyRenderProxy.UnloadTexture(t);
				}
			}
		}

		/// <summary>Marks a cached model and its textures as just used, for Prune.</summary>
		static void Touch(string path)
		{
			string[] textures;
			lock (s_textures)
				s_textures.TryGetValue(path, out textures);
			TouchFile(path);
			foreach (string t in textures ?? Array.Empty<string>())
				TouchFile(t);
		}

		static void TouchFile(string path)
		{
			try
			{
				File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				// only its place in the queue
			}
		}

		/// <summary>Deletes the longest unused models and textures beyond what is kept, never one used in this game run.</summary>
		static void Prune()
		{
			var models = new HashSet<string>(s_used, StringComparer.OrdinalIgnoreCase);
			models.UnionWith(s_pinned.Keys);
			Prune(CacheFolder, "*.mwm", KeepModels, models);
			var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			// Locked until the files are gone: Make lists a model's textures here before it looks for their files.
			lock (s_textures)
			{
				foreach (string[] t in s_textures.Values)
					textures.UnionWith(t);
				Prune(TextureFolder, "*.dds", KeepTextures, textures);
			}
		}

		static void Prune(string folder, string pattern, int keep, HashSet<string> used)
		{
			try
			{
				if (!Directory.Exists(folder))
					return;
				var files = new List<FileInfo>(new DirectoryInfo(folder).GetFiles(pattern));
				files.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
				for (int i = keep; i < files.Count; i++)
				{
					if (!used.Contains(files[i].FullName))
						files[i].Delete();
				}
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not clean up " + folder + ": " + e.Message);
			}
		}

		/// <summary>A skinned entity loads its model: one of our characters gets its baked model instead.</summary>
		static void InitPrefix(MySkinnedEntity __instance, ref string model)
		{
			if (s_patchFailed || !Patches.Settings.Enabled || !Patches.Settings.Bake || !(__instance is MyCharacter character))
				return;
			try
			{
				string baked = ModelFor(character.Definition);
				if (baked != null)
					model = baked;
			}
			catch (Exception e)
			{
				s_patchFailed = true;
				MyLog.Default.WriteLine("CharacterCreator: the model swap failed, characters keep their own models from now on: " + e);
			}
		}
	}
}

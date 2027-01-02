using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Game.Entities.Character;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.Models;
using VRage.Utils;
using VRageMath;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// The hooks into the game's animation code. Each character's controller gets an Adapter when its skeleton is
	/// one of ours; every other character is left exactly as the game animates it.
	/// </summary>
	public static class Patches
	{
		const float StillSpeed = 0.1f;      // m/s: slower than this, a character stands

		static readonly ConditionalWeakTable<MyAnimationController, Entry> s_entries = new ConditionalWeakTable<MyAnimationController, Entry>();
		static readonly object s_lock = new object();
		static ConditionalWeakTable<MyModel, Rig> s_rigs = new ConditionalWeakTable<MyModel, Rig>();
		static bool s_tracksPatched;

		// found in ApplyTracks, so that a game without them loses that hook only
		static AccessTools.FieldRef<MyAnimationTreeNodeTrack, int[]> s_mapping;
		static AccessTools.FieldRef<MyAnimationTreeNodeTrack, MyAnimationClip> s_clip;

		public static Settings Settings { get; set; } = new Settings();

		public static void ApplyTracks(Harmony h)
		{
			s_mapping = AccessTools.FieldRefAccess<MyAnimationTreeNodeTrack, int[]>("m_boneIndicesMapping");
			s_clip = AccessTools.FieldRefAccess<MyAnimationTreeNodeTrack, MyAnimationClip>("m_animationClip");
			h.Patch(
				AccessTools.Method(typeof(MyAnimationTreeNodeTrack), nameof(MyAnimationTreeNodeTrack.Update)),
				prefix: new HarmonyMethod(typeof(Patches), nameof(TrackPrefix)),
				postfix: new HarmonyMethod(typeof(Patches), nameof(TrackPostfix)));
			s_tracksPatched = true;
		}

		public static void ApplyPose(Harmony h)
		{
			h.Patch(
				AccessTools.Method(typeof(MyAnimationController), nameof(MyAnimationController.Update)),
				postfix: new HarmonyMethod(typeof(Patches), nameof(PosePostfix)));
		}

		public static void ApplyModels(Harmony h)
		{
			h.Patch(
				AccessTools.Method(typeof(MyAnimationControllerComponent), nameof(MyAnimationControllerComponent.SetCharacterBones)),
				postfix: new HarmonyMethod(typeof(Patches), nameof(BonesPostfix)));
		}

		/// <summary>A world was left: skeletons are read again in the next one, as a mod may have changed by then.</summary>
		public static void Reset()
		{
			lock (s_lock)
				s_rigs = new ConditionalWeakTable<MyModel, Rig>();
		}

		/// <summary>This model is being unloaded: its skeleton data can go too.</summary>
		public static void Forget(MyModel model)
		{
			lock (s_lock)
				s_rigs.Remove(model);
		}

		/// <summary>This controller's character draws another model from now on: adapt afresh.</summary>
		public static void Remodelled(MyAnimationController controller, MyModel model, MyEntity entity)
		{
			var entry = new Entry { Model = model, Entity = new WeakReference<MyEntity>(entity) };
			lock (s_lock)
			{
				s_entries.Remove(controller);
				s_entries.Add(controller, entry);
			}
		}

		/// <summary>A character's bones were set up (MySkinnedEntity.ObtainBones): note its model, adapt afresh.</summary>
		static void BonesPostfix(MyAnimationControllerComponent __instance)
		{
			try
			{
				var entity = __instance.Entity as MyEntity;
				Remodelled(__instance.Controller, entity?.Model, entity);
			}
			catch (Exception e)
			{
				MyLog.Default.WriteLine("CharacterCreator: could not note a character's model: " + e);
			}
		}

		/// <summary>A body without the suit plays our clip in place of the game's, at the same share of its length; in the suit, or once adapting it failed, the game's again.</summary>
		static void TrackPrefix(MyAnimationTreeNodeTrack __instance, ref MyAnimationUpdateData data)
		{
			if (!Settings.Enabled || data.Controller == null || Bodies.Clips == null)
				return;
			try
			{
				Adapter adapter = AdapterOf(data.Controller, data.CharacterBones);
				MyAnimationClip other = Bodies.Clips.Instead(s_clip(__instance), adapter != null && adapter.Rig.IsBare && Settings.Clips);
				if (other == null)
					return;
				float share = __instance.GetLocalTimeNormalized();
				__instance.SetClip(other);
				__instance.SetLocalTimeNormalized(share);
			}
			catch (Exception e)
			{
				GiveUp(data.Controller, "changing a clip", e);
			}
		}

		static void TrackPostfix(MyAnimationTreeNodeTrack __instance, ref MyAnimationUpdateData data)
		{
			if (!Settings.Enabled || data.Controller == null)
				return;
			try
			{
				Adapter adapter = AdapterOf(data.Controller, data.CharacterBones);
				if (adapter != null)
					adapter.AdaptTrack(ref data, s_clip(__instance), s_mapping(__instance));
			}
			catch (Exception e)
			{
				GiveUp(data.Controller, "adapting a clip", e);
			}
		}

		static void PosePostfix(MyAnimationController __instance, ref MyAnimationUpdateData animationUpdateData)
		{
			// The pose step takes the clip step's offsets off again to find the game's own pose: never one without the other.
			if (!s_tracksPatched || !Settings.Enabled)
				return;
			try
			{
				Adapter adapter = AdapterOf(__instance, animationUpdateData.CharacterBones);
				if (adapter == null)
					return;
				MatrixD? place = null;
				var gravity = new Vector3(0, -9.81f, 0); // for a skeleton without a character (SE Offline)
				if (EntityOf(__instance) is MyCharacter character)
				{
					place = character.PositionComp?.WorldMatrixRef;
					gravity = character.Gravity;
				}
				MyAnimationVariableStorage v = __instance.Variables;
				bool sitting = Flag(v, MyAnimationVariableStorageHints.StrIdSitting);
				bool ladder = Flag(v, MyAnimationVariableStorageHints.StrIdLadder);
				bool tool = Flag(v, MyAnimationVariableStorageHints.StrIdHoldingTool);
				bool flying = Flag(v, MyAnimationVariableStorageHints.StrIdFlying);
				bool still = !sitting && !ladder && !tool && !flying && Value(v, MyAnimationVariableStorageHints.StrIdSpeed) < StillSpeed && !Flag(v, MyAnimationVariableStorageHints.StrIdCrouch)
					&& !Flag(v, MyAnimationVariableStorageHints.StrIdFalling) && !Flag(v, MyAnimationVariableStorageHints.StrIdJumping);
				adapter.AdaptPose(animationUpdateData.BonesResult, (float)animationUpdateData.DeltaTimeInSecondsForMainLayer, sitting, ladder, tool, flying, still, place, gravity, Settings);
			}
			catch (Exception e)
			{
				GiveUp(__instance, "adapting a pose", e);
			}
		}

		/// <summary>One character's adaptation failed: both steps stop for it, and it plays the game's own animations.</summary>
		static void GiveUp(MyAnimationController controller, string what, Exception e)
		{
			lock (s_lock)
			{
				if (s_entries.TryGetValue(controller, out Entry entry))
				{
					if (entry.Failed)
						return;         // giving its clips back failed too: said once is enough
					entry.Failed = true;
					entry.Built = true;
					entry.Adapter = null;
				}
			}
			MyLog.Default.WriteLine("CharacterCreator: " + what + " failed, this character plays the game's own animations: " + e);
		}

		static MyEntity EntityOf(MyAnimationController controller)
		{
			lock (s_lock)
				return s_entries.TryGetValue(controller, out Entry entry) && entry.Entity != null && entry.Entity.TryGetTarget(out MyEntity e) ? e : null;
		}

		static float Value(MyAnimationVariableStorage v, MyStringId id) => v.GetValue(id, out float f) ? f : 0;

		static bool Flag(MyAnimationVariableStorage v, MyStringId id) => v.GetValue(id, out float f) && f > 0.5f;

		/// <summary>The controller's adapter, built the first time; null when its skeleton isn't ours.</summary>
		static Adapter AdapterOf(MyAnimationController controller, MyCharacterBone[] bones)
		{
			if (bones == null)
				return null;
			Entry entry;
			lock (s_lock)
			{
				if (!s_entries.TryGetValue(controller, out entry))
				{
					entry = new Entry();
					s_entries.Add(controller, entry);
				}
				if (entry.Built)
					return entry.Adapter?.Rig.Count == bones.Length ? entry.Adapter : null;
				entry.Built = true;
				if (!Rig.IsOurs(bones))
					return null;
				MyModel model = entry.Model ?? FindModel(bones);
				Rig rig = null;
				if (model != null && s_rigs.TryGetValue(model, out Rig cached) && cached.Count == bones.Length)
					rig = cached;
				if (rig == null)
				{
					rig = Rig.Build(bones, model);
					if (model != null)
					{
						s_rigs.Remove(model);
						s_rigs.Add(model, rig);
					}
					MyLog.Default.WriteLine("CharacterCreator: adapting animations to " + (model?.AssetName ?? "a model not found")
						+ (rig.LegProfiles == null ? " (no mesh: no contact step)" : ""));
				}
				entry.Adapter = new Adapter(rig);
				return entry.Adapter;
			}
		}

		/// <summary>
		/// The loaded model these bones were made from, when no character told us (SE Offline drives a controller of
		/// its own): the one whose bones have the same names and bind offsets.
		/// </summary>
		static MyModel FindModel(MyCharacterBone[] bones)
		{
			FieldInfo field = AccessTools.Field(typeof(MyModels), "m_models");
			FieldInfo lockField = AccessTools.Field(typeof(MyModels), "m_lockObject");
			if (!(field?.GetValue(null) is IDictionary models))
				return null;
			var candidates = new List<MyModel>();
			lock (lockField?.GetValue(null) ?? models)
			{
				foreach (object m in models.Values)
				{
					if (m is MyModel model)
						candidates.Add(model);
				}
			}
			foreach (MyModel model in candidates)
			{
				MyModelBone[] mb = model.Bones;
				if (mb == null || mb.Length != bones.Length || model.GetTrianglesCount() <= 0)
					continue;
				bool same = true;
				for (int i = 0; i < mb.Length && same; i++)
					same = mb[i].Name == bones[i].Name && Vector3.DistanceSquared(mb[i].Transform.Translation, bones[i].BindTransform.Translation) < 1e-8f;
				if (same)
					return model;
			}
			return null;
		}

		/// <summary>One controller: the model its character draws (when known) and its adapter (null: not ours).</summary>
		sealed class Entry
		{
			public MyModel Model;
			public WeakReference<MyEntity> Entity;
			public bool Built;
			public bool Failed;
			public Adapter Adapter;
		}
	}
}

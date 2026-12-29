using System;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Engine.Networking;
using Sandbox.Engine.Physics;
using Sandbox.Game.Components;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Character.Components;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.Models;
using VRage.GameServices;
using VRageMath;
using VRageRender;
using VRageRender.Animations;
using VRageRender.Import;

namespace CharacterCreator
{
	/// <summary>
	/// Gives a living character another model of the same skeleton (same joints, other lengths and mesh). The game's own
	/// model change closes the character's physics, inventory and tools and builds them anew; this moves the rest
	/// offsets of the bones it has and draws it afresh, so nothing the game rules or the network know about changes.
	/// Main thread only.
	/// </summary>
	public static class Refit
	{
		static readonly Action<MyCharacterBone, Matrix> s_setBind =
			AccessTools.MethodDelegate<Action<MyCharacterBone, Matrix>>(AccessTools.Method(typeof(MyCharacterBone), "SetBindTransform"));
		static readonly Action<MyCharacter, bool> s_updateHead =
			AccessTools.MethodDelegate<Action<MyCharacter, bool>>(AccessTools.Method(typeof(MyCharacter), "UpdateHeadModelProperties"));
		static readonly Action<MyRagdollMapper> s_initRagdollRig =
			AccessTools.MethodDelegate<Action<MyRagdollMapper>>(AccessTools.Method(typeof(MyRagdollMapper), "InitRigTransforms"));
		static readonly AccessTools.FieldRef<MyCharacter, bool> s_bag = AccessTools.FieldRefAccess<MyCharacter, bool>("m_enableBag");
		static readonly System.Reflection.FieldInfo s_swap = AccessTools.Field(typeof(MyAnimationControllerComponent), "m_boneDataSwap");
		static readonly System.Reflection.FieldInfo s_swapBones = AccessTools.Field(s_swap.FieldType, "Bones");

		/// <summary>Why the character can't take this model; null when it can.</summary>
		public static string Problem(MyCharacter character, MyModel model) => Problem(character.AnimationController.CharacterBones, model);

		public static string Problem(MyCharacterBone[] bones, MyModel model)
		{
			MyModelBone[] other = model?.Bones;
			if (bones == null || other == null)
				return "no skeleton";
			if (bones.Length != other.Length)
				return "the character has " + bones.Length + " bones, the model " + other.Length;
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i].Name != other[i].Name || (bones[i].Parent?.Index ?? -1) != other[i].Parent)
					return "bone " + i + " is " + bones[i].Name + " on the character, " + other[i].Name + " in the model";
			}
			return null;
		}

		public static void PutOn(MyCharacter character, MyModel model)
		{
			Reshape(character.AnimationController, model);

			// The ragdoll keeps where each of its bodies sits on its bone at rest.
			if (character.Components.TryGet(out MyCharacterRagdollComponent ragdoll) && ragdoll.RagdollMapper != null
				&& character.Physics?.Ragdoll != null && !ragdoll.RagdollMapper.IsActive)
				s_initRagdollRig(ragdoll.RagdollMapper);

			var render = (MyRenderComponentCharacter)character.Render;
			bool drawn = render.RenderObjectIDs[0] != uint.MaxValue;
			if (drawn)
				render.RemoveRenderObjects();
			render.ModelStorage = model;
			if (!drawn)
				return;
			render.AddRenderObjects();

			// What the game set on the old render object.
			character.EnableBag(s_bag(character));
			s_updateHead(character, character.HeadRenderingEnabled);
			render.UpdateShadowIgnoredObjects();
			render.UpdateLight(character.CurrentLightPower, updateRenderObject: true, updateBasicLight: false);
			Dress(character);
		}

		/// <summary>Gives the bones the model's rest offsets; the pose stays, on the new lengths.</summary>
		public static void Reshape(MyAnimationControllerComponent animation, MyModel model)
		{
			var working = (MyCharacterBone[])s_swapBones.GetValue(s_swap.GetValue(animation));
			MyAnimationController controller = animation.Controller;

			// The animation step runs on a worker between two simulation steps: the locks it takes, in its order.
			lock (working)
			{
				lock (controller)
				{
					Set(working, model.Bones);
					Set(animation.CharacterBones, model.Bones);
					controller.ResultBonesPool.Reset(working);
					Patches.Remodelled(controller, model, animation.Entity as MyEntity);
				}
			}
			animation.UpdateTransformations();
		}

		static void Set(MyCharacterBone[] bones, MyModelBone[] rest)
		{
			for (int i = 0; i < bones.Length; i++)
				s_setBind(bones[i], rest[i].Transform);
			foreach (MyCharacterBone b in bones)
				b.SkinTransform = Matrix.Invert(b.GetAbsoluteRigTransform());
		}

		/// <summary>
		/// Puts the skins the character wears on the new render object. Drawn directly: the game's own call would send
		/// them to every player again.
		/// </summary>
		static void Dress(MyCharacter character)
		{
			if (!MyGameService.IsActive || MyGameService.InventoryItems == null)
				return;
			foreach (MyGameInventoryItem item in MyGameService.InventoryItems)
			{
				if (!item.UsingCharacters.Contains(character.EntityId))
					continue;
				MyDefinitionManager.MyAssetModifiers skin = MyDefinitionManager.Static.GetAssetModifierDefinitionForRender(item.ItemDefinition.AssetModifierId);
				if (skin.SkinTextureChanges != null)
					MyRenderProxy.ChangeMaterialTexture(character.Render.RenderObjectIDs[0], skin.SkinTextureChanges);
			}
		}
	}
}

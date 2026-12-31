using System;
using System.Collections.Generic;
using System.Globalization;

namespace CharacterCreator
{
	/// <summary>
	/// How the slider screen names, groups and orders a kit's controls, and the page each is on: the ones most players want
	/// on their area's page, the finer ones on the Advanced page. A control this table doesn't know still shows there, under
	/// Body and "Other" with its own name.
	/// </summary>
	public static class SliderNames
	{
		public const string Other = "Other";
		public const string Body = "Body";
		public const string Face = "Face";
		public const string Skin = "Skin";
		public const string Hair = "Hair";

		public const string Advanced = "Advanced";
		public static readonly string[] Areas = { Body, Face, Skin, Hair };

		/// <summary>The controls on the pages themselves; every other one is on the Advanced page, by area.</summary>
		static readonly HashSet<string> s_main = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"weight", "muscle", "proportions", "age", "cupsize", "firmness", "measure-shoulder-dist", "measure-waist-circ",
			"measure-hips-circ", "buttocks-volume", "measure-upperleg-height", "measure-thigh-circ", "measure-neck-height",
			"head-scale-horiz", "head-fat", "eye-scale", "eye-trans-horiz", "eye-corner2", "eyebrows-trans", "eyebrows-angle",
			"nose-scale-horiz", "nose-scale-vert", "nose-hump", "nose-point", "mouth-scale-horiz", "mouth-upperlip-volume",
			"mouth-lowerlip-volume", "cheek-bones", "cheek-volume", "chin-width", "chin-height", "chin-prominent", "ear-scale",
			"skin-tone", "skin-warmth", "skin-age", "freckles", "lips", "lips-hue", "shadow", "liner", "blush", "nails",
			Look.Hair, Look.Brows, "brow-shade", Look.Lashes, Look.Eyes, Look.Beard, Look.BeardLength, "beard-amount", "beard-shade",
		};

		/// <summary>What men have on the pages themselves besides, and what is called something else.</summary>
		static readonly HashSet<string> s_menMain = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "torso-muscle-pectoral", "torso-vshape", "stomach-tone", "upperarm-muscle" };

		static readonly Dictionary<string, string> s_menNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			{ "measure-bust-circ", "Chest size" },
			{ "measure-underbust-circ", "Ribcage size" },
		};

		static readonly string[,] s_table =
		{
			{ "Body", "weight", "Build", "Weight" },
			{ "Body", "muscle", "Build", "Muscle" },
			{ "Body", "proportions", "Build", "Proportions" },
			{ "Body", "age", "Build", "Age" },
			{ "Body", "cupsize", "Chest", "Cup size" },
			{ "Body", "firmness", "Chest", "Firmness" },
			{ "Body", "breast-dist", "Chest", "Spacing" },
			{ "Body", "breast-point", "Chest", "Point" },
			{ "Body", "breast-trans", "Chest", "Height" },
			{ "Body", "breast-volume-vert", "Chest", "Fullness" },
			{ "Body", "measure-bust-circ", "Chest", "Bust" },
			{ "Body", "measure-underbust-circ", "Chest", "Underbust" },
			{ "Body", "measure-shoulder-dist", "Torso", "Shoulder width" },
			{ "Body", "measure-frontchest-dist", "Torso", "Chest width" },
			{ "Body", "torso-vshape", "Torso", "V shape" },
			{ "Body", "torso-scale-horiz", "Torso", "Width" },
			{ "Body", "torso-scale-depth", "Torso", "Depth" },
			{ "Body", "torso-muscle-pectoral", "Torso", "Chest muscle" },
			{ "Body", "stomach-tone", "Torso", "Abs" },
			{ "Body", "torso-muscle-dorsi", "Torso", "Back muscle" },
			{ "Body", "measure-napetowaist-dist", "Torso", "Upper body length" },
			{ "Body", "measure-waist-circ", "Waist and hips", "Waist" },
			{ "Body", "measure-waisttohip-dist", "Waist and hips", "Waist to hip length" },
			{ "Body", "hip-waist", "Waist and hips", "Waist position" },
			{ "Body", "measure-hips-circ", "Waist and hips", "Hips" },
			{ "Body", "hip-scale-horiz", "Waist and hips", "Hip width" },
			{ "Body", "hip-scale-depth", "Waist and hips", "Hip depth" },
			{ "Body", "buttocks-volume", "Waist and hips", "Buttocks" },
			{ "Body", "measure-upperarm-circ", "Arms", "Upper arm size" },
			{ "Body", "upperarm-fat", "Arms", "Upper arm fat" },
			{ "Body", "upperarm-muscle", "Arms", "Upper arm muscle" },
			{ "Body", "upperarm-shoulder-muscle", "Arms", "Shoulder muscle" },
			{ "Body", "lowerarm-fat", "Arms", "Forearm fat" },
			{ "Body", "lowerarm-muscle", "Arms", "Forearm muscle" },
			{ "Body", "measure-upperleg-height", "Legs", "Leg length" },
			{ "Body", "measure-thigh-circ", "Legs", "Thigh size" },
			{ "Body", "upperleg-fat", "Legs", "Thigh fat" },
			{ "Body", "upperleg-muscle", "Legs", "Thigh muscle" },
			{ "Body", "measure-knee-circ", "Legs", "Knee size" },
			{ "Body", "measure-calf-circ", "Legs", "Calf size" },
			{ "Body", "lowerleg-fat", "Legs", "Calf fat" },
			{ "Body", "measure-neck-circ", "Neck", "Neck size" },
			{ "Body", "measure-neck-height", "Neck", "Neck length" },
			{ "Body", "neck-scale-horiz", "Neck", "Width" },
			{ "Body", "neck-scale-depth", "Neck", "Depth" },
			{ "Body", "neck-double", "Neck", "Double chin" },
			{ "Face", "head-oval", "Head", "Oval" },
			{ "Face", "head-round", "Head", "Round" },
			{ "Face", "head-rectangular", "Head", "Rectangular" },
			{ "Face", "head-square", "Head", "Square" },
			{ "Face", "head-triangular", "Head", "Triangular" },
			{ "Face", "head-invertedtriangular", "Head", "Heart" },
			{ "Face", "head-diamond", "Head", "Diamond" },
			{ "Face", "head-fat", "Head", "Fullness" },
			{ "Face", "head-scale-horiz", "Head", "Width" },
			{ "Face", "head-scale-vert", "Head", "Height" },
			{ "Face", "head-scale-depth", "Head", "Depth" },
			{ "Face", "head-back-scale-depth", "Head", "Back of head" },
			{ "Face", "head-angle", "Head", "Tilt" },
			{ "Face", "forehead-scale-vert", "Forehead", "Height" },
			{ "Face", "forehead-trans", "Forehead", "Slope" },
			{ "Face", "forehead-temple", "Forehead", "Temples" },
			{ "Face", "forehead-nubian", "Forehead", "Curve" },
			{ "Face", "eye-scale", "Eyes", "Size" },
			{ "Face", "eye-trans-horiz", "Eyes", "Spacing" },
			{ "Face", "eye-trans-vert", "Eyes", "Position" },
			{ "Face", "eye-height1", "Eyes", "Inner opening" },
			{ "Face", "eye-height2", "Eyes", "Middle opening" },
			{ "Face", "eye-height3", "Eyes", "Outer opening" },
			{ "Face", "eye-corner1", "Eyes", "Inner corner" },
			{ "Face", "eye-corner2", "Eyes", "Outer corner" },
			{ "Face", "eye-push1", "Eyes", "Inner depth" },
			{ "Face", "eye-push2", "Eyes", "Outer depth" },
			{ "Face", "eye-eyefold", "Eyes", "Eyelid fold" },
			{ "Face", "eye-eyefold-angle", "Eyes", "Fold angle" },
			{ "Face", "eye-epicanthus", "Eyes", "Inner fold" },
			{ "Face", "eye-bag", "Eyes", "Eye bags" },
			{ "Face", "eyebrows-trans", "Eyes", "Brow height" },
			{ "Face", "eyebrows-angle", "Eyes", "Brow angle" },
			{ "Face", "nose-scale-vert", "Nose", "Length" },
			{ "Face", "nose-scale-horiz", "Nose", "Width" },
			{ "Face", "nose-scale-depth", "Nose", "Depth" },
			{ "Face", "nose-volume", "Nose", "Volume" },
			{ "Face", "nose-trans-vert", "Nose", "Position" },
			{ "Face", "nose-width1", "Nose", "Upper bridge" },
			{ "Face", "nose-width2", "Nose", "Lower bridge" },
			{ "Face", "nose-width3", "Nose", "Wings" },
			{ "Face", "nose-hump", "Nose", "Hump" },
			{ "Face", "nose-curve", "Nose", "Curve" },
			{ "Face", "nose-greek", "Nose", "Straight brow line" },
			{ "Face", "nose-compression", "Nose", "Flatness" },
			{ "Face", "nose-point", "Nose", "Tip height" },
			{ "Face", "nose-point-width", "Nose", "Tip width" },
			{ "Face", "nose-base", "Nose", "Base" },
			{ "Face", "nose-nostrils-width", "Nose", "Nostril width" },
			{ "Face", "nose-nostrils-angle", "Nose", "Nostril angle" },
			{ "Face", "nose-flaring", "Nose", "Flare" },
			{ "Face", "mouth-scale-horiz", "Mouth", "Width" },
			{ "Face", "mouth-scale-vert", "Mouth", "Height" },
			{ "Face", "mouth-scale-depth", "Mouth", "Depth" },
			{ "Face", "mouth-trans-vert", "Mouth", "Position" },
			{ "Face", "mouth-angles", "Mouth", "Corners" },
			{ "Face", "mouth-upperlip-volume", "Mouth", "Upper lip volume" },
			{ "Face", "mouth-upperlip-height", "Mouth", "Upper lip height" },
			{ "Face", "mouth-upperlip-width", "Mouth", "Upper lip width" },
			{ "Face", "mouth-upperlip-middle", "Mouth", "Upper lip middle" },
			{ "Face", "mouth-lowerlip-volume", "Mouth", "Lower lip volume" },
			{ "Face", "mouth-lowerlip-height", "Mouth", "Lower lip height" },
			{ "Face", "mouth-lowerlip-width", "Mouth", "Lower lip width" },
			{ "Face", "mouth-lowerlip-middle", "Mouth", "Lower lip middle" },
			{ "Face", "mouth-cupidsbow", "Mouth", "Cupid's bow" },
			{ "Face", "mouth-cupidsbow-width", "Mouth", "Bow width" },
			{ "Face", "mouth-philtrum-volume", "Mouth", "Philtrum" },
			{ "Face", "mouth-dimples", "Mouth", "Dimples" },
			{ "Face", "mouth-laugh-lines", "Mouth", "Laugh lines" },
			{ "Face", "cheek-bones", "Cheeks", "Cheekbones" },
			{ "Face", "cheek-volume", "Cheeks", "Fullness" },
			{ "Face", "cheek-inner", "Cheeks", "Inner cheek" },
			{ "Face", "cheek-trans", "Cheeks", "Position" },
			{ "Face", "chin-width", "Chin and jaw", "Width" },
			{ "Face", "chin-height", "Chin and jaw", "Height" },
			{ "Face", "chin-prominent", "Chin and jaw", "Chin forward" },
			{ "Face", "chin-prognathism", "Chin and jaw", "Jaw forward" },
			{ "Face", "chin-jaw-drop", "Chin and jaw", "Jaw drop" },
			{ "Face", "chin-bones", "Chin and jaw", "Jaw bones" },
			{ "Face", "chin-triangle", "Chin and jaw", "Pointed" },
			{ "Face", "chin-cleft", "Chin and jaw", "Cleft" },
			{ "Face", "ear-scale", "Ears", "Size" },
			{ "Face", "ear-scale-vert", "Ears", "Height" },
			{ "Face", "ear-scale-depth", "Ears", "Depth" },
			{ "Face", "ear-wing", "Ears", "Sticking out" },
			{ "Face", "ear-trans-vert", "Ears", "Position" },
			{ "Face", "ear-rot", "Ears", "Turn" },
			{ "Face", "ear-lobe", "Ears", "Lobes" },
			{ "Face", "ear-shape-pointed", "Ears", "Pointed" },
			{ "Face", "ear-shape-round", "Ears", "Round" },
			{ "Skin", "skin-tone", "Skin", "Lighter / darker" },
			{ "Skin", "skin-warmth", "Skin", "Cooler / warmer" },
			{ "Skin", "skin-age", "Skin", "Skin age" },
			{ "Skin", "freckles", "Skin", "Freckles" },
			{ "Skin", "lips", "Lipstick", "Amount" },
			{ "Skin", "lips-hue", "Lipstick", "Hue" },
			{ "Skin", "lips-saturation", "Lipstick", "Saturation" },
			{ "Skin", "lips-brightness", "Lipstick", "Brightness" },
			{ "Skin", "shadow", "Eye shadow", "Amount" },
			{ "Skin", "shadow-hue", "Eye shadow", "Hue" },
			{ "Skin", "shadow-saturation", "Eye shadow", "Saturation" },
			{ "Skin", "shadow-brightness", "Eye shadow", "Brightness" },
			{ "Skin", "liner", "Eyeliner", "Amount" },
			{ "Skin", "blush", "Blush", "Amount" },
			{ "Skin", "blush-hue", "Blush", "Hue" },
			{ "Skin", "blush-saturation", "Blush", "Saturation" },
			{ "Skin", "blush-brightness", "Blush", "Brightness" },
			{ "Skin", "nails", "Nail polish", "Amount" },
			{ "Skin", "nails-hue", "Nail polish", "Hue" },
			{ "Skin", "nails-saturation", "Nail polish", "Saturation" },
			{ "Skin", "nails-brightness", "Nail polish", "Brightness" },
			{ "Hair", "hair", "Hair", "Style" },
			{ "Hair", "hair-hue", "Hair", "Hue" },
			{ "Hair", "hair-saturation", "Hair", "Saturation" },
			{ "Hair", "hair-brightness", "Hair", "Brightness" },
			{ "Hair", "brows", "Brows and lashes", "Brow style" },
			{ "Hair", "brow-shade", "Brows and lashes", "Brow shade" },
			{ "Hair", "lashes", "Brows and lashes", "Lashes" },
			{ "Hair", "beard", "Facial hair", "Style" },
			{ "Hair", "beard-length", "Facial hair", "Length" },
			{ "Hair", "beard-amount", "Facial hair", "Thickness" },
			{ "Hair", "beard-shade", "Facial hair", "Shade" },
			{ "Hair", "eyes", "Eyes", "Colour" },
		};

		/// <summary>The kit's controls in screen order.</summary>
		public static List<Entry> Arrange(Kit kit)
		{
			var entries = new List<Entry>();
			var known = new HashSet<string>(Look.Ancestries, StringComparer.OrdinalIgnoreCase); // set by the ethnicity, not with sliders
			for (int i = 0; i < s_table.GetLength(0); i++)
			{
				string name = s_table[i, 1];
				known.Add(name);
				Shapes.Control c = kit.Find(name);
				if (c != null)
					entries.Add(new Entry { Page = s_table[i, 0], Group = s_table[i, 2], Label = kit.Look.Base == Rig.Male && s_menNames.TryGetValue(name, out string label) ? label : s_table[i, 3], Fine = !s_main.Contains(name) && !(kit.Look.Base == Rig.Male && s_menMain.Contains(name)), Control = c, Choices = kit.Look.Choices(name) });
			}
			foreach (Shapes.Control c in kit.Shapes.Controls)
			{
				if (!known.Contains(c.Name))
					entries.Add(new Entry { Page = Body, Group = Other, Label = c.Name, Fine = true, Control = c, Choices = Array.Empty<Look.Choice>() });
			}
			return entries;
		}

		/// <summary>One slider on the screen. With Choices, it steps through them (none first).</summary>
		public sealed class Entry
		{
			public string Page;     // its area
			public bool Fine;       // on the Advanced page
			public string Group;
			public string Label;
			public Shapes.Control Control;
			public IReadOnlyList<Look.Choice> Choices;

			bool Degrees => Control.High > 1;

			bool Percent => Control.Low >= 0 && Page != Body;

			/// <summary>The value as the screen shows it: a style's name, a hue in degrees, or -100 to 100 with 0 at the base.</summary>
			public string Show(float value)
			{
				if (Choices.Count > 0)
				{
					foreach (Look.Choice c in Choices)
					{
						if (c.Id == (int)Math.Round(value))
							return c.Label;
					}
					return Control.Name == Look.Hair ? "Shaved" : Control.Name == Look.Beard ? "Clean-shaven" : "None";
				}
				int p = (int)Math.Round(Number(value));
				return Degrees ? p + "\u00B0" : Percent ? p + "%" : p > 0 ? "+" + p : p.ToString(CultureInfo.InvariantCulture);
			}

			/// <summary>The number the screen shows for a value, not rounded; not for styles.</summary>
			public float Number(float value)
			{
				if (Degrees)
					return value;
				if (Percent)
					return 100 * value;
				bool high = Control.Lean(value, out float t);
				return high ? 100 * t : -100 * t;
			}

			/// <summary>The value for a number as the screen shows it.</summary>
			public float Value(float number) =>
				Degrees ? number : Percent ? number / 100 : Control.Base + (number / 100 * (number > 0 ? Control.High - Control.Base : Control.Base - Control.Low));
		}
	}
}

# SE Character Creator

A character creator for Space Engineers 1. Shape your engineer with sliders and presets: body, face, skin,
makeup and hair.

This is an unofficial community project. It is not made or endorsed by Keen Software House.

**Status:** early development, and not on the plugin list yet. The plugin needs a mod with characters made for it, and
that companion mod isn't released yet.

## What works today

- A **Body** button on the Character screen in a world opens the creator, with pages for body, face, skin and hair, and an
  **Advanced** page with every finer control. Your character takes on each change when you let go of the slider.
- A woman and a man, each with sliders and body types of their own.
- Eight styles of facial hair for him, from stubble to a long beard, in any colour and length.
- Body types to start from, and presets of your own that keep everything.
- Pick an ethnicity from a list to start from a typical face, skin, hair and eyes. Face shape, body proportions
  and hairstyles then stay in a typical range for it, while every skin tone, eye and hair colour stays open. "Any" leaves
  only the limits that fit a woman or a man.
- The view moves in on the face on the face, skin and hair pages, and the mouse wheel zooms.
- Skin tone, age and freckles; lipstick, eye shadow, eyeliner, blush and nail polish in any colour.
- Ten hairstyles for her and nine for him in any colour, with brows, lashes and eye colours. Long hair, braids and
  ponytails swing and lie on the body and clothes instead of passing through them.
- An optional second mod, *Character Creator - Extras*, adds 20 hairstyles for her, and four and a beard for him, by
  MakeHuman community members. It needs the main mod. Without the Extras, characters fall back to the main mod's styles.
- Your body is saved on your PC and used in every world with the mod.
- The game's own animations are adapted to each body's skeleton, so every body moves naturally, sits in seats and
  climbs ladders with one animation set.

The plugin changes only what your own game draws. Nothing is sent to the server or to other players, who see the
character's own preset.

## Planned

- The companion mod on the Workshop, and the Extras mod beside it.
- Other players seeing your shape.
- Clothes to pick in game, and the game's own space suit, both fitted to the body. The fitting is built; the screens to
  choose and wear them are next.
- Sliders in the main menu.

## How it works

A mod supplies one base body, its shape data (how far each point of the body moves at the ends of each slider) and
pictures of skins, makeup and hair. From your slider values the plugin mixes a body, keeps the clothes outside the skin,
paints its textures, and writes it all as an ordinary game model in a cache folder. Your character then draws that model
instead of the mod's own. The mod's files and your saves stay as they are.

## Building

You need Space Engineers, [Pulsar](https://github.com/SpaceGT/Pulsar) and the .NET 10 SDK.

    dotnet build ClientPlugin/ClientPlugin.csproj -c Release

The build finds the game through Steam and copies the plugin into Pulsar's `Local` folder. If your folders are
elsewhere, set `Bin64` and `Pulsar` in a `Directory.Build.props.user` file.

`Mod/` holds the companion mod's own text files; its models and textures are built. `tools/` holds the scripts that build
and check body data. Some need a body pipeline and test tools that aren't part of this repository.

## Credits and licence

- This project's own code: [MIT](LICENSE).
- Space Engineers belongs to Keen Software House. No game files are included here, and use with the game is subject to
  the [Space Engineers EULA](https://www.spaceengineersgame.com/eula/).
- Base body, shapes, skins and hair for the character mods: [MakeHuman](http://www.makehumancommunity.org/) through
  MPFB, released under CC0, and clothes by MakeHuman community members under CC0. The Extras mod is made from
  community items under CC BY, credited in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and in the mod itself.
- Build files based on the [CometWorks client plugin template](https://github.com/CometWorks/client-plugin-template).

Details: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

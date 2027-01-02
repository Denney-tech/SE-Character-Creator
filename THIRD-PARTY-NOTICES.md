# Third-party notices

The [MIT License](LICENSE) covers this project's own code. It doesn't cover the work of others below.

## Client Plugin Template

The build files (`Directory.Build.props`, `Version.Build.props`, `ClientPlugin/ClientPlugin.csproj` and
`CharacterCreator.xml`) descend from the
[CometWorks client plugin template](https://github.com/CometWorks/client-plugin-template), under this licence:

```text
MIT License

Copyright (c) 2026

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Space Engineers

Space Engineers, its code and its assets belong to Keen Software House. Parts of
`Mod/Data/Characters.sbc` are modified from the game's own character definitions. They remain Keen's and aren't covered by the
MIT License. This repository contains no other game files. The plugin uses the assemblies of the player's own installed copy, and its use with the game is subject to the
[Space Engineers EULA](https://www.spaceengineersgame.com/eula/).

## Used, not included

- [Harmony](https://github.com/pardeike/Harmony) (MIT), supplied by the plugin loader.
- [StyleCop.Analyzers](https://github.com/DotNetAnalyzers/StyleCopAnalyzers) (MIT), used only while building.
- [MakeHuman](http://www.makehumancommunity.org/) and MPFB body, shape, skin, hair and mask data (CC0), which the character mods for this
  plugin are built from.
- The Viking beard and Viking moustache by Rehman Polanski (CC0), from the MakeHuman community's
  [Bodyparts 05](https://static.makehumancommunity.org/assets/assetpacks/bodyparts05.html) pack.
- The standing and walking clips of characters without the space suit: made with [tools/clips.py](tools/clips.py) from the
  human animations of [Mesh2Motion](https://github.com/Mesh2Motion/mesh2motion-app) (CC0).
- The main mod's clothes (CC0; listed in [tools/clothes_items.py](tools/clothes_items.py)): MakeHuman's own, and community items by
  Cortu, MRT, MatCreator, Rehman Polanski and wolgade, from the [asset packs](https://static.makehumancommunity.org/assets/assetpacks.html).
- The threads and grain of both mods' clothes: made with [tools/clothes_weave.py](tools/clothes_weave.py) from fabric and leather photographs
  of [Poly Haven](https://polyhaven.com/textures/fabric) (CC0).

## In the Extras mod only

These MakeHuman community items are shared under Creative Commons Attribution, not under this project's licence. They were
changed: fitted to our characters, some thinned or with clips and ornaments left out. The hair's pictures were turned into grey
maps that take the chosen hair colour, the clothes' were made smaller and cut to what shows, the coveralls' replaced by a plain
colour, the curved seams on the jeans' back pockets and makers' names on labels, buttons, waistbands and shoes taken out; low crotches were raised
and shoes' soles made level. Players can change the clothes' colours. The authors don't endorse this project. "CC BY" without a version
is how the author states it; the current licence text is at <https://creativecommons.org/licenses/by/4.0/>.

| In the mod | Title | Author | Licence | Pack |
|---|---|---|---|---|
| Side-parted bob | [elvs_thejournalist1](http://www.makehumancommunity.org/node/1479) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long, centre part | [elvs_daisyhair1](http://www.makehumancommunity.org/node/1859) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long, tied back | [elvs_keylth_hair_m1](http://www.makehumancommunity.org/node/2173) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Braided bun | [elvs_braid_bun_q1](http://www.makehumancommunity.org/node/2177) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Spiked | [maxwell_hair_mh](http://www.makehumancommunity.org/node/1639) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Half up | [elvs_island_princess1](http://www.makehumancommunity.org/node/1811) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Bob, centre part | [elvs_short_daisyh1](http://www.makehumancommunity.org/node/1860) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Retro updo | [elv_50supdo1](http://www.makehumancommunity.org/node/2001) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long side sweep | [elvs_adrienne_hair1](http://www.makehumancommunity.org/node/1862) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Choppy bob | [elvs_inverted_curlybob1](http://www.makehumancommunity.org/node/2683) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Shoulder waves | [elvs_ashley_mayhair1](http://www.makehumancommunity.org/node/1861) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Afro puffs | [elvs_mickey_afro](http://www.makehumancommunity.org/node/2817) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Retro waves | [elvscurly_bob1](http://www.makehumancommunity.org/node/1551) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Very long | [elvs_hazel_hair](http://www.makehumancommunity.org/node/2816) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Combed side part | [elvs_grumphair](http://www.makehumancommunity.org/node/2796) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long layers | [elvs_that80sbabe_m1](http://www.makehumancommunity.org/node/2174) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long with fringe | [elvs_katherinehair1](http://www.makehumancommunity.org/node/1863) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Cornrows with beads | [cornrowsofelv5](http://www.makehumancommunity.org/node/1659) | Elvaerwyn | CC BY | [hair02](https://static.makehumancommunity.org/assets/assetpacks/hair02.html) |
| Long curls | [o4saken_curly01](http://www.makehumancommunity.org/node/1466) | 04saken (shared by punkduck) | CC BY 4.0 | [hair03](https://static.makehumancommunity.org/assets/assetpacks/hair03.html) |
| Inverted bob | [o4saken_chinesebob01](http://www.makehumancommunity.org/node/1474) | 04saken (shared by punkduck) | CC BY 4.0 | [hair03](https://static.makehumancommunity.org/assets/assetpacks/hair03.html) |
| Long shaggy | [o4saken_long01](http://www.makehumancommunity.org/node/1471) | 04saken (shared by punkduck) | CC BY 4.0 | [hair01](https://static.makehumancommunity.org/assets/assetpacks/hair01.html) |
| Long wavy beard | [elvs_beard1_longscruffy3](http://www.makehumancommunity.org/node/2611) | Elvaerwyn | CC BY | [bodyparts06](https://static.makehumancommunity.org/assets/assetpacks/bodyparts06.html) |
| Tank top (women's) | [Tank_Top_01](http://www.makehumancommunity.org/node/341) | Mindfront (Sweden) | CC BY 4.0 | [shirts03](https://static.makehumancommunity.org/assets/assetpacks/shirts03.html) |
| Tank top (men's) | [m_wifebeater_elv1](http://www.makehumancommunity.org/node/1431) | Elvaerwyn | CC BY | [shirts03](https://static.makehumancommunity.org/assets/assetpacks/shirts03.html) |
| Camouflage T-shirt | [short_tail_camo_tee](http://www.makehumancommunity.org/node/433) | DredNicolson | CC BY | [shirts03](https://static.makehumancommunity.org/assets/assetpacks/shirts03.html) |
| Shirt, untucked | [mens_shirt_untuck_elvbhp1f](http://www.makehumancommunity.org/node/1800) | Elvaerwyn | CC BY | [shirts02](https://static.makehumancommunity.org/assets/assetpacks/shirts02.html) |
| Knitted sweater | [Knitted_Sweater_01](http://www.makehumancommunity.org/node/660) | Mindfront (Sweden) | CC BY 4.0 | [shirts02](https://static.makehumancommunity.org/assets/assetpacks/shirts02.html) |
| Hooded jacket | [ladieshoodiedown1](http://www.makehumancommunity.org/node/1450) | Elvaerwyn | CC BY | [shirts02](https://static.makehumancommunity.org/assets/assetpacks/shirts02.html) |
| Tight jeans | [Tightjeans](http://www.makehumancommunity.org/node/391) | punkduck | CC BY 3.0 | [pants02](https://static.makehumancommunity.org/assets/assetpacks/pants02.html) |
| Classic jeans | [male-classic-jeans](http://www.makehumancommunity.org/node/1655) | punkduck | CC BY 4.0 | [pants02](https://static.makehumancommunity.org/assets/assetpacks/pants02.html) |
| Rugged trousers | [M_Trousers_01](http://www.makehumancommunity.org/node/746) | Mindfront (Sweden) | CC BY 4.0 | [pants02](https://static.makehumancommunity.org/assets/assetpacks/pants02.html) |
| Rescue trousers (men's) | [rescueteam-pants-male](http://www.makehumancommunity.org/node/1954) | Elvaerwyn + Punkduck | CC BY 4.0 | [suits03](https://static.makehumancommunity.org/assets/assetpacks/suits03.html) |
| Rescue trousers (women's) | [rescueteam-pants-female](http://www.makehumancommunity.org/node/1959) | Elvaerwyn + Punkduck | CC BY 4.0 | [suits03](https://static.makehumancommunity.org/assets/assetpacks/suits03.html) |
| Shorts with belt | [mens_trouser_short_elv1crf](http://www.makehumancommunity.org/node/1801) | Elvaerwyn | CC BY | [pants03](https://static.makehumancommunity.org/assets/assetpacks/pants03.html) |
| Black mini skirt | [miniskirt](http://www.makehumancommunity.org/node/421) | punkduck | CC BY 3.0 | [skirts02](https://static.makehumancommunity.org/assets/assetpacks/skirts02.html) |
| Midi skirt | [elvs_gored_midiskirt1](http://www.makehumancommunity.org/node/2576) | Elvaerwyn | CC BY | [skirts02](https://static.makehumancommunity.org/assets/assetpacks/skirts02.html) |
| Cocktail dress | [Cocktaildress](http://www.makehumancommunity.org/node/379) | punkduck | CC BY 3.0 | [dress03](https://static.makehumancommunity.org/assets/assetpacks/dress03.html) |
| Mechanic's coveralls | [elvs_male_mechanics_coverall1a](http://www.makehumancommunity.org/node/2698) | Elvaerwyn | CC BY | [suits03](https://static.makehumancommunity.org/assets/assetpacks/suits03.html) |
| Dark suit | [M_Suit_01](http://www.makehumancommunity.org/node/390) | Mindfront (Sweden) | CC BY 4.0 | [suits03](https://static.makehumancommunity.org/assets/assetpacks/suits03.html) |
| Winter coat | [Coat](http://www.makehumancommunity.org/node/443) | punkduck | CC BY 3.0 | [dress03](https://static.makehumancommunity.org/assets/assetpacks/dress03.html) |
| Long cardigan | [F_Cardigan_Long_Open_Front](http://www.makehumancommunity.org/node/1528) | Mindfront (Sweden) | CC BY 4.0 | [shirts02](https://static.makehumancommunity.org/assets/assetpacks/shirts02.html) |
| Tactical vest (men's) | [Tactical_Vest_male](http://www.makehumancommunity.org/node/848) | Mindfront (Sweden) | CC BY 4.0 | [equipment03](https://static.makehumancommunity.org/assets/assetpacks/equipment03.html) |
| Tactical vest (women's) | [Tactical_Vest_female](http://www.makehumancommunity.org/node/847) | Mindfront (Sweden) | CC BY 4.0 | [equipment03](https://static.makehumancommunity.org/assets/assetpacks/equipment03.html) |
| Running shoes | [RunningShoes](http://www.makehumancommunity.org/node/570) | punkduck | CC BY 3.0 | [shoes02](https://static.makehumancommunity.org/assets/assetpacks/shoes02.html) |
| Biker boots (women's) | [Shoes_Biker_Boots_female](http://www.makehumancommunity.org/node/623) | Mindfront (Sweden) | CC BY 4.0 | [shoes03](https://static.makehumancommunity.org/assets/assetpacks/shoes03.html) |
| Biker boots (men's) | [Shoes_Biker_Boots_male](http://www.makehumancommunity.org/node/624) | Mindfront (Sweden) | CC BY 4.0 | [shoes03](https://static.makehumancommunity.org/assets/assetpacks/shoes03.html) |
| Winter boots | [WinterBoots](http://www.makehumancommunity.org/node/444) | punkduck | CC BY 3.0 | [shoes03](https://static.makehumancommunity.org/assets/assetpacks/shoes03.html) |
| Bikini, strapless | [F_Bikini_01](http://www.makehumancommunity.org/node/336) | Mindfront (Sweden) | CC BY 4.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Bandeau bikini | [bandbikinibra](http://www.makehumancommunity.org/node/460) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Bandeau bikini | [bandbikinislip](http://www.makehumancommunity.org/node/461) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Halter bikini | [bikinibra2](http://www.makehumancommunity.org/node/513) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Halter bikini | [bikinislip2](http://www.makehumancommunity.org/node/514) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Frilled bikini | [frill-bikini-top](http://www.makehumancommunity.org/node/1505) | punkduck | CC BY 4.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Frilled bikini | [frill-bikini-bottom](http://www.makehumancommunity.org/node/1504) | punkduck | CC BY 4.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Sports bra | [sport-bra01](http://www.makehumancommunity.org/node/1225) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Sports briefs | [sport-briefs01](http://www.makehumancommunity.org/node/749) | punkduck | CC BY 3.0 | [underwear02](https://static.makehumancommunity.org/assets/assetpacks/underwear02.html) |
| Plain bra | [plain_bra](http://www.makehumancommunity.org/node/3384) | Joel Palmius | CC BY | [underwear03](https://static.makehumancommunity.org/assets/assetpacks/underwear03.html) |
| High-waisted briefs | [shapewear](http://www.makehumancommunity.org/node/555) | punkduck | CC BY 3.0 | [underwear03](https://static.makehumancommunity.org/assets/assetpacks/underwear03.html) |
| Swimsuit with trim | [F_One-piece_Swimsuit_01](http://www.makehumancommunity.org/node/331) | Mindfront (Sweden) | CC BY 4.0 | [underwear03](https://static.makehumancommunity.org/assets/assetpacks/underwear03.html) |
| Plain swimsuit | [OnePieceBikini01](http://www.makehumancommunity.org/node/1483) | punkduck | CC BY 4.0 | [underwear03](https://static.makehumancommunity.org/assets/assetpacks/underwear03.html) |
| Swim shorts | [elvs_male_shorts1](http://www.makehumancommunity.org/node/1321) | Elvaerwyn | CC BY | [pants03](https://static.makehumancommunity.org/assets/assetpacks/pants03.html) |
| Loose swimming trunks | [M_Swimming_trunks_01](http://www.makehumancommunity.org/node/329) | Mindfront (Sweden) | CC BY 4.0 | [pants03](https://static.makehumancommunity.org/assets/assetpacks/pants03.html) |
| Patterned swimming trunks | [M_Swimming_trunks_02](http://www.makehumancommunity.org/node/340) | Mindfront (Sweden) | CC BY 4.0 | [pants03](https://static.makehumancommunity.org/assets/assetpacks/pants03.html) |
| Swimming briefs | [M_Swimming_trunks_03](http://www.makehumancommunity.org/node/851) | Mindfront (Sweden) | CC BY 4.0 | [pants03](https://static.makehumancommunity.org/assets/assetpacks/pants03.html) |

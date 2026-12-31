"""The clothes of the main mod (see tools/clothes.py). Every item is CC0. Ids are saved with players' outfits: only add, never rename.

id, item, label, slots it takes, layer (a piece lies over those with a lower one), kits, and what else is done to it:
part: of an outfit made of parts that aren't joined, only the one that reaches lowest ("bottom") or all but that one ("top")
gloss: how smooth it is, 0..1        metal: how much of it is metal, 0..1        faces: triangles it is thinned to
loose: 1 for what hangs round the legs, as skirts and coats do
hard: parts of it that aren't joined to the rest and are no larger than this (m) never bend or change size: pouches, buckles, plates
sized: 1 if those come in the wearer's size, as armour does: larger or smaller as a whole
default: 1 for the underwear that is on the kits' templates already: what is worn where nothing else is chosen
states: what its own file says of the licence, where the page says CC BY, which counts
fitted: 1 to draw it in to the chest and beneath it, for a dress made too wide there
colour: in place of its picture (red, green, blue), for one with a logo on it; its folds stay
page: where it is said to be CC0, when its own file says nothing of a licence
Look at every new item's picture first: no maker's mark or logo may show.
"""
PACKS = "https://static.makehumancommunity.org/assets/assetpacks/"
BOTH = ("Female", "Male")
WOMEN = ("Female",)
MEN = ("Male",)
UNDER, TUCKED, SHOES, LEGS, SHIRT, HIGH, JACKET, COAT, PLATES = 5, 10, 15, 20, 30, 35, 40, 45, 50       # layers


def table(rows):
    return [dict(zip(("id", "item", "label", "slots", "layer", "kits"), row[:6]), **(row[6] if len(row) > 6 else {})) for row in rows]


CLOTHES = table((
    ("cc.tee", "toigo_basic_tucked_t-shirt", "T-shirt, tucked in", "Top", TUCKED, BOTH),
    ("cc.tee-white", "male_casualsuit06", "White T-shirt", "Top", SHIRT, MEN, {"part": "top", "colour": (225, 226, 230)}),
    ("cc.sweater", "toigo_fisherman_sweater", "Fisherman's sweater", "Top", SHIRT, BOTH),
    ("cc.shirt-striped", "male_casualsuit03", "Striped shirt", "Top", SHIRT, MEN, {"part": "top"}),
    ("cc.blouse-striped", "female_elegantsuit01", "Striped blouse", "Top", SHIRT, WOMEN, {"part": "top"}),
    ("cc.jacket-field", "male_casualsuit05", "Field jacket and shirt", "Top", JACKET, MEN, {"part": "top"}),
    ("cc.jacket-suit", "male_elegantsuit01", "Suit jacket and tie", "Top", JACKET, MEN, {"part": "top"}),
    ("cc.top-sport", "female_sportsuit01", "Sports top", "Top", TUCKED, WOMEN, {"part": "top"}),
    ("cc.trousers", "toigo_wool_pants", "Wool trousers", "Bottoms", LEGS, BOTH),
    ("cc.trousers-suit", "male_elegantsuit01", "Suit trousers", "Bottoms", LEGS, MEN, {"part": "bottom"}),
    ("cc.cargo", "cortu_cargo_pants", "Work trousers", "Bottoms", LEGS, BOTH, {"page": PACKS + "pants01.html"}),
    ("cc.jeans", "male_casualsuit03", "Jeans", "Bottoms", LEGS, MEN, {"part": "bottom"}),
    ("cc.jeans-w", "female_casualsuit01", "Jeans", "Bottoms", LEGS, WOMEN, {"part": "bottom"}),
    ("cc.leggings", "female_sportsuit01", "Sports leggings", "Bottoms", LEGS, WOMEN, {"part": "bottom"}),
    ("cc.shorts-jeans", "cortu_jeans_shorts", "Denim shorts", "Bottoms", LEGS, WOMEN, {"page": PACKS + "pants01.html"}),
    ("cc.skirt-pencil", "female_elegantsuit01", "Pencil skirt", "Bottoms", LEGS, WOMEN, {"part": "bottom", "loose": 1}),
    ("cc.skirt-tiered", "toigo_tiered_mini_skirt", "Tiered mini skirt", "Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("cc.skirt-long", "toigo_long_full_skirt", "Long full skirt", "Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("cc.dress-shift", "toigo_shift_dress", "Shift dress", "Top Bottoms", LEGS, WOMEN, {"loose": 1, "fitted": 1}),
    ("cc.dress-midi", "toigo_halter_dress_midi", "Halter dress", "Top Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("cc.denim", "male_casualsuit01", "Denim shirt and trousers", "Top Bottoms", LEGS, MEN),
    ("cc.workwear", "male_worksuit01", "Dungarees and T-shirt", "Top Bottoms", LEGS, MEN),
    ("cc.suit-skirt", "toigo_female_suit", "Suit with skirt", "Top Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("cc.bodysuit", "matcreator_mc-bodysuit-2021", "Bodysuit", "Top Bottoms", TUCKED, BOTH, {"gloss": 0.4}),
    ("cc.mail", "rehmanpolanski_viking_tunic", "Mail tunic", "Top", SHIRT, MEN, {"loose": 1, "hard": 0.07}),
    ("cc.trousers-leather", "rehmanpolanski_viking_pants", "Padded trousers", "Bottoms", LEGS, MEN),
    ("cc.armour", "matcreator_mc-scifi-armor_jupiter7", "Armour plates and boots", "Armour Boots", PLATES, BOTH, {"gloss": 0.5, "hard": 0.205, "sized": 1}),
    ("cc.boots-ankle", "toigo_ankle_boots_female", "Ankle boots", "Boots", SHOES, WOMEN, {"gloss": 0.45, "picture": ("toigo_ankle_boots_male", "BootsAnkleM.png")}),
    ("cc.boots-ankle-m", "toigo_ankle_boots_male", "Ankle boots", "Boots", SHOES, MEN, {"gloss": 0.45}),
    ("cc.boots-leather", "rehmanpolanski_viking_boots", "Leather boots", "Boots", HIGH, MEN, {"gloss": 0.35}),
    ("cc.shoes-leather", "shoes01", "Leather shoes and socks", "Boots", SHOES, BOTH, {"gloss": 0.5}),
    ("cc.shoes-black", "shoes03", "Black shoes", "Boots", SHOES, BOTH, {"gloss": 0.5}),
    ("cc.flats", "toigo_ballet_flats", "Ballet flats", "Boots", SHOES, WOMEN, {"gloss": 0.45}),
    ("cc.gloves", "toigo_gloves_short", "Gloves", "Gloves", SHOES, BOTH, {"gloss": 0.35}),
    ("cc.gloves-long", "toigo_gloves_long", "Long gloves", "Gloves", SHOES, WOMEN, {"gloss": 0.35}),
    ("cc.bra", "wolgade_female_top_01", "Simple top", "UnderwearTop", UNDER, WOMEN, {"default": 1}),
    ("cc.briefs", "wolgade_female_panties_01", "Simple briefs", "Underwear", UNDER, WOMEN, {"default": 1}),
    ("cc.shorts-high", "own_shorts_high", "High shorts", "Underwear", UNDER, WOMEN),
    ("cc.boxers", "own_boxers", "Boxer briefs", "Underwear", UNDER, MEN, {"default": 1}),
    ("cc.trunks", "own_trunks_short", "Short trunks", "Underwear", UNDER, MEN),
    ("cc.briefs-m", "own_briefs", "Briefs", "Underwear", UNDER, MEN),
))

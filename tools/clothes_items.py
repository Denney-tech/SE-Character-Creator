"""The clothes of the main mod (see tools/clothes.py). Every item is CC0. Ids are saved with players' outfits: only add, never rename.

id, item, label, slots it takes, layer (a piece lies over those with a lower one), kits, and what else is done to it:
gloss: how smooth it is, 0..1        metal: how much of it is metal, 0..1        faces: triangles it is thinned to
page: where it is said to be CC0, when its own file says nothing of a licence
"""
PACKS = "https://static.makehumancommunity.org/assets/assetpacks/"
BOTH = ("Female", "Male")
WOMEN = ("Female",)
MEN = ("Male",)

CLOTHES = [dict(zip(("id", "item", "label", "slots", "layer", "kits"), row[:6]), **(row[6] if len(row) > 6 else {})) for row in (
    ("cc.tee", "toigo_basic_tucked_t-shirt", "T-shirt", "Top", 10, BOTH),
    ("cc.polo", "namuhekam_male_polo_shirt", "Polo shirt", "Top", 30, MEN),
    ("cc.sweater", "toigo_fisherman_sweater", "Fisherman's sweater", "Top", 30, BOTH),
    ("cc.trousers", "toigo_wool_pants", "Wool trousers", "Bottoms", 20, BOTH),
    ("cc.cargo", "cortu_cargo_pants", "Work trousers", "Bottoms", 20, BOTH, {"page": PACKS + "pants01.html"}),
    ("cc.skirt-long", "toigo_long_full_skirt", "Long full skirt", "Bottoms", 20, WOMEN),
    ("cc.dress-shift", "toigo_shift_dress", "Shift dress", "Top Bottoms", 20, WOMEN),
    ("cc.workwear", "male_worksuit01", "Dungarees and T-shirt", "Top Bottoms", 20, MEN),
    ("cc.boots-ankle", "toigo_ankle_boots_female", "Ankle boots", "Boots", 15, WOMEN, {"gloss": 0.45}),
    ("cc.boots-ankle-m", "toigo_ankle_boots_male", "Ankle boots", "Boots", 15, MEN, {"gloss": 0.45}),
    ("cc.shoes-leather", "shoes01", "Leather shoes and socks", "Boots", 15, BOTH, {"gloss": 0.5}),
    ("cc.gloves", "toigo_gloves_short", "Gloves", "Gloves", 15, BOTH, {"gloss": 0.35}),
)]

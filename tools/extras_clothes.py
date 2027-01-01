"""The clothes of the Extras mod (see tools/clothes.py and tools/clothes_items.py). Every item is under CC BY; each has a line in CREDITS."""
from clothes_items import BOTH, COAT, HIGH, JACKET, LEGS, MEN, PLATES, SHIRT, SHOES, TUCKED, WOMEN, table

# the curved seams on the jeans' back pockets, which look like a maker's mark (see mended in tools/clothes.py)
TIGHT = (
    (0.02, 0.012, ((0.644, 0.1265), (0.656, 0.124), (0.665, 0.1265), (0.675, 0.133), (0.683, 0.141), (0.6875, 0.150),
                   (0.692, 0.143), (0.700, 0.136), (0.710, 0.129), (0.722, 0.125), (0.732, 0.127), (0.7395, 0.132))),
    (0.02, 0.012, ((0.780, 0.127), (0.786, 0.121), (0.795, 0.1185), (0.805, 0.1205), (0.815, 0.127), (0.824, 0.1355), (0.832, 0.146),
                   (0.835, 0.137), (0.842, 0.129), (0.851, 0.122), (0.862, 0.118), (0.875, 0.120))),
)
CLASSIC = ((-0.0405, 0.0395, ((0.675, 0.2005), (0.975, 0.2005))),)

CLOTHES = table((
    ("x.tank", "mindfront_tank_top_01", "Tank top", "Top", TUCKED, WOMEN),
    ("x.tank-m", "elvs_male_athletic_tank1", "Tank top", "Top", SHIRT, MEN),
    ("x.tee-camo", "drednicolson_short-tail_camo_tee", "Camouflage T-shirt", "Top", SHIRT, WOMEN),
    ("x.shirt", "elvs_male_shirt_untucked_bd1", "Shirt, untucked", "Top", SHIRT, MEN),
    ("x.sweater-knit", "mindfront_knitted_sweater_01", "Knitted sweater", "Top", SHIRT, WOMEN),
    ("x.hoodie", "elvs_hooded_sweat_jacket1", "Hooded jacket", "Top", JACKET, WOMEN),
    ("x.jeans-tight", "punkduck_female_tight_jeans", "Tight jeans", "Bottoms", LEGS, WOMEN, {"mend": TIGHT}),
    ("x.jeans-classic", "punkduck_male_classic_jeans", "Classic jeans", "Bottoms", LEGS, MEN, {"mend": CLASSIC}),
    ("x.trousers-m", "mindfront_male_trousers_1", "Rugged trousers", "Bottoms", LEGS, MEN),
    ("x.trousers-rescue-m", "elvs_emt_uniform_pants_male", "Rescue trousers", "Bottoms", LEGS, MEN),
    ("x.trousers-rescue", "elvs_emt_uniform_pants_female", "Rescue trousers", "Bottoms", LEGS, WOMEN),
    ("x.shorts-m", "elvs_male_trouser_short_1", "Shorts with belt", "Bottoms", LEGS, MEN, {"hard": 0.1}),
    ("x.skirt-mini", "punkduck_black_mini_skirt", "Black mini skirt", "Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("x.skirt-midi", "elvs_gored_midi_skirt", "Midi skirt", "Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("x.dress-cocktail", "punkduck_black_cocktail_dress", "Cocktail dress", "Top Bottoms", LEGS, WOMEN, {"loose": 1}),
    ("x.coveralls", "elvs_male_coveralls_1", "Mechanic's coveralls", "Top Bottoms", LEGS, MEN, {"colour": (21, 24, 52), "hard": 0.08}),
    ("x.suit-m", "mindfront_m_suit_01", "Dark suit", "Top Bottoms", LEGS, MEN),
    ("x.coat-winter", "punkduck_winter_coat", "Winter coat", "Coat", COAT, WOMEN, {"loose": 1, "hard": 0.1}),
    ("x.cardigan", "mindfront_cardigan_long_open_front", "Long cardigan", "Coat", COAT, WOMEN, {"loose": 1, "hard": 0.08}),
    ("x.vest-m", "mindfront_tactical_vest_male", "Tactical vest", "Armour", PLATES, MEN, {"hard": 0.23}),
    ("x.vest", "mindfront_tactical_vest_female", "Tactical vest", "Armour", PLATES, WOMEN, {"hard": 0.23}),
    ("x.shoes-running", "punkduck_running_shoes_01", "Running shoes", "Boots", SHOES, BOTH, {"gloss": 0.35}),
    ("x.boots-biker", "mindfront_shoes_biker_boots_female", "Biker boots", "Boots", HIGH, WOMEN, {"gloss": 0.45}),
    ("x.boots-biker-m", "mindfront_shoes_biker_boots_male", "Biker boots", "Boots", HIGH, MEN, {"gloss": 0.45}),
    ("x.boots-winter", "punkduck_winter_boots", "Winter boots", "Boots", HIGH, BOTH),
))

# item: its title, author, page, licence, pack
CREDITS = {
    "punkduck_female_tight_jeans": ("Tightjeans", "punkduck", "http://www.makehumancommunity.org/node/391", "CC BY 3.0", "pants02"),
    "punkduck_male_classic_jeans": ("male-classic-jeans", "punkduck", "http://www.makehumancommunity.org/node/1655", "CC BY 4.0", "pants02"),
    "mindfront_male_trousers_1": ("M_Trousers_01", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/746", "CC BY 4.0", "pants02"),
    "punkduck_winter_coat": ("Coat", "punkduck", "http://www.makehumancommunity.org/node/443", "CC BY 3.0", "dress03"),
    "mindfront_knitted_sweater_01": ("Knitted_Sweater_01", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/660", "CC BY 4.0", "shirts02"),
    "elvs_hooded_sweat_jacket1": ("ladieshoodiedown1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1450", "CC BY", "shirts02"),
    "punkduck_running_shoes_01": ("RunningShoes", "punkduck", "http://www.makehumancommunity.org/node/570", "CC BY 3.0", "shoes02"),
    "mindfront_shoes_biker_boots_female": ("Shoes_Biker_Boots_female", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/623", "CC BY 4.0", "shoes03"),
    "mindfront_shoes_biker_boots_male": ("Shoes_Biker_Boots_male", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/624", "CC BY 4.0", "shoes03"),
    "punkduck_winter_boots": ("WinterBoots", "punkduck", "http://www.makehumancommunity.org/node/444", "CC BY 3.0", "shoes03"),
    "elvs_male_coveralls_1": ("elvs_male_mechanics_coverall1a", "Elvaerwyn", "http://www.makehumancommunity.org/node/2698", "CC BY", "suits03"),
    "elvs_male_shirt_untucked_bd1": ("mens_shirt_untuck_elvbhp1f", "Elvaerwyn", "http://www.makehumancommunity.org/node/1800", "CC BY", "shirts02"),
    "mindfront_tank_top_01": ("Tank_Top_01", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/341", "CC BY 4.0", "shirts03"),
    "elvs_male_athletic_tank1": ("m_wifebeater_elv1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1431", "CC BY", "shirts03"),
    "punkduck_black_cocktail_dress": ("Cocktaildress", "punkduck", "http://www.makehumancommunity.org/node/379", "CC BY 3.0", "dress03"),
    "punkduck_black_mini_skirt": ("miniskirt", "punkduck", "http://www.makehumancommunity.org/node/421", "CC BY 3.0", "skirts02"),
    "elvs_gored_midi_skirt": ("elvs_gored_midiskirt1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2576", "CC BY", "skirts02"),
    "mindfront_m_suit_01": ("M_Suit_01", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/390", "CC BY 4.0", "suits03"),
    "mindfront_tactical_vest_male": ("Tactical_Vest_male", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/848", "CC BY 4.0", "equipment03"),
    "mindfront_tactical_vest_female": ("Tactical_Vest_female", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/847", "CC BY 4.0", "equipment03"),
    "mindfront_cardigan_long_open_front": ("F_Cardigan_Long_Open_Front", "Mindfront (Sweden)", "http://www.makehumancommunity.org/node/1528", "CC BY 4.0", "shirts02"),
    "elvs_emt_uniform_pants_male": ("rescueteam-pants-male", "Elvaerwyn + Punkduck", "http://www.makehumancommunity.org/node/1954", "CC BY 4.0", "suits03"),
    "elvs_emt_uniform_pants_female": ("rescueteam-pants-female", "Elvaerwyn + Punkduck", "http://www.makehumancommunity.org/node/1959", "CC BY 4.0", "suits03"),
    "drednicolson_short-tail_camo_tee": ("short_tail_camo_tee", "DredNicolson", "http://www.makehumancommunity.org/node/433", "CC BY", "shirts03"),
    "elvs_male_trouser_short_1": ("mens_trouser_short_elv1crf", "Elvaerwyn", "http://www.makehumancommunity.org/node/1801", "CC BY", "pants03"),
}

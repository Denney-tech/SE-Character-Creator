"""Which parts of the clothes' pictures take a colour of the player's (see tools/clothes.py), and which marks on them are covered.

By the name of a piece's textures (painted_as): its zones, {id: (label, kind)}, and the rules that say which place belongs to which. Zone
ids are saved with players' outfits: only add, never rename. A picture has at most four. Places in no zone keep their colour, whatever is
chosen: soles, heels, linings of shoes. Kinds: cloth takes any colour, leather the colours leather comes in, metal the metals, plate any
colour or metal.

A rule is a region and a zone, or a region and the colours that tell its zones apart, [(zone, (red, green, blue)), ...], for stripes and
trims; None is no zone. A later rule counts over an earlier one. A region is ALL, a box (left, top, right, bottom) or a polygon
((across, down), ...), 0..1 from the picture's top left.
"""
ALL = (0, 0, 1, 1)
CLOTH, LEATHER, METAL, PLATE = "cloth", "leather", "metal", "plate"


def plain(label, kind=CLOTH):
    return {"main": (label, kind)}, [(ALL, "main")]


BOOTS_ANKLE = ({"main": ("Leather", LEATHER)},
               [(ALL, "main"), ((0, 0, 0.49, 0.21), None), ((0.49, 0.03, 0.64, 0.17), None), ((0.14, 0.27, 0.70, 0.36), None), ((0.91, 0, 1, 1), None)])
BOOTS_BIKER = ({"main": ("Leather", LEATHER), "straps": ("Straps", LEATHER), "buckles": ("Buckles", METAL), "lining": ("Lining", CLOTH)},
               [(ALL, "main"), ((0, 0, 1, 0.13), "lining"), ((0.40, 0.11, 1, 0.37), None), ((0.50, 0.215, 0.96, 0.30), "straps"),
                ((0.04, 0.16, 0.21, 0.32), "buckles"), ((0.73, 0.36, 0.98, 1), None)])
STRIPED = [("shirt", (34, 27, 28)), ("stripes", (137, 24, 50)), ("stripes", (126, 111, 114))]
LEGGINGS = [("legs", (51, 51, 51)), ("stripe", (241, 241, 241))]
VEST = ({"main": ("Webbing", CLOTH), "pouches": ("Pouches", CLOTH), "ground": ("Ground", CLOTH)},
        [(ALL, "pouches")]
        + [(r, [("ground", (15, 16, 15)), ("main", (113, 114, 73)), ("main", (129, 132, 87))]) for r in ((0.22, 0, 0.78, 0.30), (0.34, 0.30, 0.65, 1), (0.26, 0.70, 0.72, 1))]
        + [((0, 0.34, 0.30, 0.53), None), ((0.69, 0.30, 1, 0.47), None), ((0, 0, 0.22, 0.17), None)])
OWN = {"main": ("Cloth", CLOTH), "band": ("Waistband", CLOTH)}, [(ALL, "main"), ((0, 0, 1, 0.055), "band")]
RESCUE = {"main": ("Cloth", CLOTH), "stripe": ("Bands", CLOTH)}, [(ALL, "main"), ((0.47, 0.03, 0.88, 0.13), "stripe")]

ZONES = {
    "cortu_cargo_pants": plain("Cloth"),
    "cortu_jeans_shorts": plain("Denim"),
    "female_casualsuit01": ({"main": ("Denim", CLOTH)}, [(ALL, "main"), ((0.43, 0.45, 0.505, 0.48), None)]),
    "female_elegantsuit01": ({"skirt": ("Skirt", CLOTH), "shirt": ("Blouse", CLOTH), "stripes": ("Stripes", CLOTH)},
                             [(ALL, STRIPED), ((0, 0, 0.785, 0.52), "skirt"), ((0.15, 0.51, 0.785, 0.57), "skirt")]),
    "female_sportsuit01": ({"top": ("Top", CLOTH), "legs": ("Leggings", CLOTH), "stripe": ("Stripes", CLOTH), "accent": ("Trim", CLOTH)},
                           [(ALL, [("top", (44, 85, 141)), ("top", (8, 58, 126)), ("accent", (225, 140, 60)), ("stripe", (241, 241, 241))]),
                            ((0, 0.415, 0.715, 1), LEGGINGS), ((0.70, 0.415, 0.775, 0.57), LEGGINGS)]),
    "male_casualsuit01": ({"shirt": ("Shirt", CLOTH), "denim": ("Trousers", CLOTH)}, [(ALL, "shirt"), ((0.345, 0, 0.712, 1), "denim")]),
    "male_casualsuit03": ({"shirt": ("Shirt", CLOTH), "stripes": ("Stripes", CLOTH), "denim": ("Denim", CLOTH)},
                          [(ALL, STRIPED),
                           (((0.10, 0), (0.045, 0.16), (0.105, 0.25), (0.146, 0.40), (0.158, 0.593), (0.405, 0.593), (0.425, 0.30), (0.442, 0.15), (0.37, 0)), "denim"),
                           (((0.47, 0), (0.447, 0.15), (0.49, 0.30), (0.525, 0.585), (0.78, 0.585), (0.785, 0.35), (0.80, 0.20), (0.835, 0.12), (0.76, 0)), "denim"),
                           ((0.53, 0.01, 0.605, 0.05), None)]),
    "male_casualsuit05": ({"main": ("Jacket", CLOTH), "shirt": ("Shirt", CLOTH), "stripes": ("Stripes", CLOTH)},
                          [(ALL, "main")] + [(r, [("shirt", (36, 26, 28)), ("stripes", (137, 60, 75))])
                                             for r in ((0, 0.17, 0.22, 0.225), (0.57, 0, 0.70, 0.31), (0.83, 0.25, 0.97, 0.555), (0.60, 0.555, 0.80, 0.64))]),
    "male_casualsuit06_plain": plain("Cloth"),
    "male_elegantsuit01": ({"main": ("Suit", CLOTH), "shirt": ("Shirt", CLOTH), "tie": ("Tie", CLOTH), "buttons": ("Buttons", CLOTH)},
                           [(ALL, "main"), ((0.32, 0.01, 0.49, 0.47), [("main", (30, 30, 30)), ("shirt", (215, 215, 215))]),
                            (((0.385, 0.055), (0.415, 0.10), (0.368, 0.19), (0.352, 0.165)), "tie"), ((0.11, 0, 0.33, 0.11), "buttons")]),
    "male_worksuit01": ({"main": ("Dungarees", CLOTH), "shirt": ("T-shirt", CLOTH), "shoes": ("Shoes", LEATHER), "buckles": ("Buckles", METAL)},
                        [(ALL, "main"), ((0.31, 0.03, 0.69, 0.35), [("main", (100, 145, 205)), ("shirt", (255, 255, 255))]),
                         ((0.03, 0, 0.29, 0.20), "shoes"), ((0.19, 0.78, 0.25, 0.86), "buckles")]),
    "matcreator_mc_bodysuit_2021_gloss0.4": plain("Suit"),
    "matcreator_mc_scifi_armor_jupiter7_gloss0.5": ({"main": ("Plates", PLATE), "trim": ("Edges", PLATE), "under": ("Between them", CLOTH), "straps": ("Straps", LEATHER)},
                                                    [(ALL, [("main", (124, 119, 113)), ("main", (74, 72, 68)), ("trim", (197, 199, 191)), ("under", (5, 5, 4)), ("straps", (110, 65, 50))])]),
    "rehmanpolanski_viking_boots_gloss0.35": ({"main": ("Leather", LEATHER), "straps": ("Straps", LEATHER)},
                                              [(((0.08, 0.55), (0.20, 0.41), (0.45, 0.345), (0.75, 0.36), (0.93, 0.50), (0.93, 0.75), (0.70, 0.86), (0.40, 0.87), (0.20, 0.80), (0.08, 0.66)), "main"),
                                               ((0.52, 0.13, 1, 0.30), "straps")]),
    "rehmanpolanski_viking_pants": plain("Leather", LEATHER),
    "rehmanpolanski_viking_tunic": ({"mail": ("Mail", METAL), "main": ("Leather", LEATHER), "cloth": ("Sleeves", CLOTH), "belt": ("Belt", LEATHER)},
                                    [(ALL, "main"), ((0.12, 0.165, 0.355, 0.455), "mail"), ((0.55, 0.165, 0.84, 0.455), "mail"), ((0, 0.71, 0.545, 1), "cloth"), ((0.857, 0.17, 1, 0.70), "belt"), ((0.545, 0.78, 1, 1), None)]),
    "shoes01_gloss0.5": ({"main": ("Leather", LEATHER), "socks": ("Socks", CLOTH)},
                         [(((0.06, 0.63), (0.10, 0.48), (0.25, 0.39), (0.42, 0.37), (0.62, 0.385), (0.80, 0.42), (0.93, 0.50), (0.79, 0.64), (0.93, 0.78), (0.80, 0.85), (0.62, 0.88),
                            (0.42, 0.90), (0.25, 0.87), (0.10, 0.78)), "main"), ((0.825, 0, 1, 0.27), "socks")]),
    "shoes03_gloss0.5": ({"main": ("Leather", LEATHER), "socks": ("Socks", CLOTH)},
                         [(((0.27, 0.20), (0.44, 0.21), (0.44, 0.52), (0.40, 0.66), (0.53, 0.58), (0.60, 0.645), (0.84, 0.62), (0.86, 0.79), (0.50, 0.865), (0.30, 0.83), (0.18, 0.70)), "main"),
                          ((0, 0.81, 0.22, 0.97), "main"), ((0.22, 0, 0.54, 0.205), "socks")]),
    "toigo_ankle_boots_female_gloss0.45_toigo_ankle_boots_male": BOOTS_ANKLE,
    "toigo_ankle_boots_male_gloss0.45": BOOTS_ANKLE,
    "toigo_ballet_flats_gloss0.45": ({"main": ("Leather", LEATHER)}, [(ALL, "main"), ((0.08, 0.17, 0.70, 0.42), None), ((0.61, 0.43, 0.80, 0.61), None)]),
    "toigo_basic_tucked_t_shirt": plain("Cloth"),
    "toigo_female_suit": ({"main": ("Suit", CLOTH), "shirt": ("Blouse", CLOTH), "brooch": ("Brooch", METAL), "buttons": ("Buttons", CLOTH)},
                          [(ALL, "main"), ((0.63, 0, 1, 0.31), "shirt"), ((0.76, 0.293, 1, 0.56), None), ((0.72, 0.56, 1, 0.90), "brooch"), ((0.75, 0.90, 1, 1), "buttons")]),
    "toigo_fisherman_sweater": plain("Wool"),
    "toigo_gloves_long_gloss0.35": plain("Leather", LEATHER),
    "toigo_gloves_short_gloss0.35": plain("Leather", LEATHER),
    "toigo_halter_dress_midi": plain("Cloth"),
    "toigo_long_full_skirt": ({"main": ("Ground", CLOTH), "flowers": ("Flowers", CLOTH)},
                              [(ALL, [("main", (29, 28, 28)), ("flowers", (50, 66, 66)), ("flowers", (78, 92, 92)), ("flowers", (112, 119, 121)), ("flowers", (145, 150, 148))])]),
    "toigo_shift_dress": plain("Cloth"),
    "toigo_tiered_mini_skirt": plain("Cloth"),
    "toigo_wool_pants": plain("Wool"),
    "wolgade_female_top_01": plain("Cloth"),
    "wolgade_female_panties_01": plain("Cloth"),
    "own_boxers": OWN,
    "own_trunks_short": OWN,
    "own_briefs": OWN,
    "own_shorts_high": OWN,
    # the Extras mod's
    "mindfront_bikini_01": ({"main": ("Cloth", CLOTH), "second": ("Panels", CLOTH)}, [(ALL, [("main", (33, 33, 33)), ("second", (186, 174, 106))])]),
    "punkduck_bandeau_bikini_bra": ({"main": ("Cloth", CLOTH), "second": ("Spots", CLOTH), "straps": ("Straps", LEATHER), "metal": ("Buckles", METAL)},
        [(ALL, [("main", (0, 104, 178)), ("second", (170, 112, 92))]), ((0.49, 0, 0.655, 0.18), "straps"), ((0.655, 0, 0.79, 0.16), "metal")]),
    "punkduck_bandeau_bikini_slip": ({"main": ("Cloth", CLOTH), "second": ("Spots", CLOTH), "straps": ("Straps", LEATHER), "metal": ("Buckles", METAL)},
        [(ALL, [("main", (0, 104, 178)), ("second", (170, 112, 92))]), ((0.06, 0.31, 0.19, 0.80), "straps"), ((0.81, 0.03, 0.94, 0.53), "straps"), ((0.82, 0.54, 1, 0.76), "metal")]),
    "punkduck_bikini02_bra": plain("Cloth"),
    "punkduck_bikini02_slip": plain("Cloth"),
    "punkduck_frill_bikini_top": plain("Cloth"),
    "punkduck_frill_bikini_bottom": plain("Cloth"),
    "punkduck_sport_bra": plain("Cloth"),
    "punkduck_sport_briefs": plain("Cloth"),
    "joepal_plain_bra": plain("Cloth"),
    "punkduck_shapewear": ({"main": ("Cloth", CLOTH), "second": ("Pattern", CLOTH)}, [(ALL, [("main", (232, 28, 110)), ("second", (22, 2, 12))])]),
    "mindfront_f_one_piece_swimsuit_01": ({"main": ("Cloth", CLOTH), "trim": ("Trim", CLOTH)}, [(ALL, [("main", (230, 138, 0)), ("trim", (12, 12, 12))])]),
    "punkduck_one_piece_bikini01": plain("Cloth"),
    "elvs_male_swim_shorts1": plain("Cloth"),
    "mindfront_male_swimming_trunks_01": plain("Cloth"),
    "mindfront_male_swimming_trunks_02": plain("Cloth"),
    "mindfront_male_swimming_trunks_03": plain("Cloth"),
    "drednicolson_short_tail_camo_tee": ({"main": ("First colour", CLOTH), "second": ("Second colour", CLOTH), "third": ("Third colour", CLOTH)},
                                         [(ALL, [("main", (48, 45, 17)), ("second", (39, 51, 14)), ("third", (61, 52, 20))])]),
    "elvs_emt_uniform_pants_female": RESCUE,
    "elvs_emt_uniform_pants_male": RESCUE,
    "elvs_gored_midi_skirt": ({"main": ("Panels", CLOTH), "second": ("Plain panels", CLOTH), "waist": ("Waistband", CLOTH)},
                              [(ALL, "main"), (((0, 0.14), (0.20, 0.06), (0.335, 0.09), (0.30, 0.30), (0.265, 0.66), (0.22, 0.64)), "second"), ((0.20, 0, 1, 0.08), "waist")]),
    "elvs_hooded_sweat_jacket1": ({"main": ("Cloth", CLOTH)}, [(ALL, [("main", (0, 0, 18)), ("main", (0, 0, 1)), (None, (246, 247, 247)), (None, (75, 75, 130))])]),
    "elvs_male_athletic_tank1": ({"main": ("Cloth", CLOTH), "trim": ("Trim", CLOTH)}, [(ALL, [("main", (215, 215, 215)), ("trim", (255, 255, 255))])]),
    "elvs_male_coveralls_1_plain": plain("Cloth"),
    "elvs_male_shirt_untucked_bd1": ({"main": ("Cloth", CLOTH), "buttons": ("Buttons", CLOTH)}, [(ALL, "main"), ((0.86, 0.35, 0.925, 0.51), "buttons")]),
    "elvs_male_trouser_short_1": ({"main": ("Cloth", CLOTH), "belt": ("Belt", LEATHER), "buckles": ("Buckle", METAL)},
                                  [(ALL, "main"), ((0, 0.32, 0.85, 0.45), "belt"),
                                   ((0.57, 0, 1, 0.37), [("main", (31, 31, 31)), ("buckles", (75, 74, 74)), ("buckles", (156, 156, 157)), ("buckles", (230, 230, 230))])]),
    "mindfront_cardigan_long_open_front": plain("Wool"),
    "mindfront_knitted_sweater_01": plain("Wool"),
    "mindfront_m_suit_01": ({"main": ("Suit", CLOTH), "shirt": ("Shirt", CLOTH), "tie": ("Tie", CLOTH), "buttons": ("Buttons", CLOTH)},
                            [(ALL, "main"), ((0.03, 0.32, 0.19, 0.40), "shirt"), ((0.66, 0.32, 0.825, 0.40), "shirt"), ((0.73, 0.795, 1, 1), "shirt"),
                             (((0.356, 0.675), (0.416, 0.675), (0.414, 0.99), (0.357, 0.99)), "tie"), ((0.35, 0.41, 0.42, 0.51), "buttons")]),
    "mindfront_male_trousers_1": ({"main": ("Denim", CLOTH)}, [(ALL, "main"), ((0, 0.03, 0.25, 0.23), None), ((0.558, 0.392, 0.625, 0.430), None)]),
    "mindfront_shoes_biker_boots_female_gloss0.45": BOOTS_BIKER,
    "mindfront_shoes_biker_boots_male_gloss0.45": BOOTS_BIKER,
    "mindfront_tactical_vest_female": VEST,
    "mindfront_tactical_vest_male": VEST,
    "mindfront_tank_top_01": ({"main": ("Cloth", CLOTH), "trim": ("Trim", CLOTH)}, [(ALL, [("main", (24, 24, 24)), ("trim", (107, 135, 70))])]),
    "punkduck_black_cocktail_dress": ({"main": ("Cloth", CLOTH), "zip": ("Zip", METAL)}, [(ALL, "main"), ((0, 0, 0.175, 0.135), "zip")]),
    "punkduck_black_mini_skirt": ({"main": ("Cloth", CLOTH), "zip": ("Zip", METAL)},
                                  [(ALL, "main"), ((0.11, 0, 0.28, 0.34), "zip"), ((0.30, 0.02, 0.46, 0.43), [(None, (22, 20, 23)), ("zip", (90, 89, 91)), ("zip", (165, 165, 165))])]),
    "punkduck_female_tight_jeans": ({"main": ("Denim", CLOTH), "metal": ("Buttons", METAL)}, [(ALL, "main"), ((0.795, 0.205, 1, 0.32), "metal"), ((0.93, 0.135, 1, 0.22), "metal")]),
    "punkduck_male_classic_jeans": ({"main": ("Denim", CLOTH), "patch": ("Patch", LEATHER), "metal": ("Buttons", METAL)},
                                    [(ALL, "main"), ((0, 0.39, 0.135, 0.505), "patch"), ((0, 0.505, 0.13, 0.67), "metal")]),
    "punkduck_running_shoes_01_gloss0.35": ({"main": ("Shoe", CLOTH), "accent": ("Laces", CLOTH)},
                                            [(ALL, "main"), ((0, 0, 0.225, 0.24), [("main", (24, 23, 18)), ("accent", (177, 170, 74))]), ((0.23, 0.135, 0.75, 0.76), None), ((0.26, 0, 1, 0.14), None)]),
    "punkduck_winter_boots": ({"main": ("Leather", LEATHER), "lining": ("Trim", CLOTH)},
                              [(ALL, "main"), ((0.56, 0.445, 1, 0.53), "lining"), ((0, 0.528, 1, 0.815), "lining"), ((0, 0.815, 1, 1), None)]),
    "punkduck_winter_coat": ({"main": ("Cloth", CLOTH), "lining": ("Trim", CLOTH), "zip": ("Zip", METAL)},
                             [(ALL, [("main", (187, 193, 205)), ("main", (212, 216, 224)), ("lining", (247, 239, 228))]), ((0.832, 0.245, 0.865, 0.5), "zip")]),
}

# names and signs on the pictures, covered with what is round them: a box, and the mark's own colour, or None for all that is in the box
MARKS = {
    "punkduck_sport_bra": (((0.415, 0.12, 0.505, 0.225), None), ((0.755, 0.04, 0.80, 0.80), None)),
    "punkduck_sport_briefs": (((0, 0, 1, 0.30), (25, 25, 25)),),
    "punkduck_running_shoes_01_gloss0.35": (((0.18, 0.86, 0.82, 1), (193, 180, 42)), ((0.87, 0.14, 0.96, 0.22), (193, 180, 42)),
                                            ((0.355, 0.49, 0.405, 0.63), (40, 40, 45)), ((0.58, 0.49, 0.625, 0.63), (40, 40, 45))),
    "punkduck_male_classic_jeans": (((0.005, 0.395, 0.130, 0.500), None), ((0.045, 0.508, 0.128, 0.585), None)),
    "punkduck_female_tight_jeans": (((0.903, 0.225, 0.995, 0.315), None),),
    "mindfront_male_trousers_1": (((0.045, 0.125, 0.24, 0.215), None), ((0.558, 0.392, 0.625, 0.430), None), ((0.603, 0.478, 0.640, 0.500), (25, 25, 30))),
}

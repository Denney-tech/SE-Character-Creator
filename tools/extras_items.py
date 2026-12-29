"""What the Extras mod is made of (see tools/extras.py). Every item is under CC BY; each has a line in CREDITS."""

STRAIGHT = "1 2 3 4 5 6 7 8 10 15 16"                       # ethnicities (tools/heritage.py) a style is typical for
COILED = "9 11 12 13 14"
ALL = STRAIGHT + " " + COILED
ROUND_NECK = (6, 4, -0.03, 0.06, 1)                         # strands, links, top, loose (as HANGS in tools/look.py), and 1: two of
                                                            # the strands are for the locks before the shoulders

# id, item, file, label, ethnicities, how it hangs (None: all of it moves with the head), and what else is done to it:
# without: pieces whose place in the picture lies in one of these boxes (left, top, right, bottom) are left out: clips, flowers
# strength: how strong its light and dark is, where 0.36 would show how the picture is stretched
# sexes: the kits it is offered in, else the women's only (men's long hair is to look rugged)
# undercoat: 0 leaves out the main mod's short straight hair on the scalp beneath it
# keep, rows: for hair of very many strips, the share of them kept, and every how manieth row along them
HAIR = [dict(zip(("id", "item", "file", "label", "groups", "hang"), row[:6]), **(row[6] if len(row) > 6 else {})) for row in (
    (101, "elvs_short_side_do", "side_bob", "Side-parted bob", STRAIGHT, None, {"strength": 0.13}),
    (102, "elvs_daisy_hair", "centre_long", "Long, centre part", STRAIGHT, ROUND_NECK),
    (103, "elvs_keylth_hair", "swept_long", "Long, tied back", STRAIGHT, ROUND_NECK, {"without": [(0, 0.7, 0.25, 1)]}),
    (104, "elvs_braid_bun", "braided_bun", "Braided bun", COILED, None),
    (105, "elvs_maxwell_hair", "spiked", "Spiked", STRAIGHT, None, {"sexes": ("Female", "Male")}),
    (106, "elvs_island_princess_hair", "half_up", "Half up", STRAIGHT, ROUND_NECK, {"without": [(0.38, 0.7, 1, 1)]}),
    (107, "elvs_short_daisy_hair", "centre_bob", "Bob, centre part", STRAIGHT, None),
    (108, "elvs_50s_updo", "updo", "Retro updo", STRAIGHT, None),
    (109, "elvs_adrienne_hair", "side_long", "Long side sweep", STRAIGHT, ROUND_NECK),
    (110, "elvs_inverted_curly_bob", "choppy_bob", "Choppy bob", STRAIGHT, None),
    (111, "elvs_ashley_may_hair", "shoulder_waves", "Shoulder waves", STRAIGHT, ROUND_NECK),
    (112, "elvs_micky_afro", "afro_puffs", "Afro puffs", COILED, None, {"round": 0, "undercoat": 0}),
    (113, "elvs_wavy_bob", "retro_waves", "Retro waves", STRAIGHT, None),
    (114, "elvs_hazel_hair", "very_long", "Very long", STRAIGHT, ROUND_NECK),
    (115, "elvs_grump_hair", "side_comb", "Combed side part", STRAIGHT, None, {"sexes": ("Male",)}),
    (116, "elvs_that_80s_babe_hair", "layers", "Long layers", STRAIGHT, ROUND_NECK),
    (117, "elvs_katherine_hair", "fringe", "Long with fringe", STRAIGHT, ROUND_NECK),
    (118, "elvs_braided_rows", "cornrows", "Cornrows with beads", COILED, None, {"sexes": ("Female", "Male")}),
    (119, "o4saken_curly01", "curls", "Long curls", ALL, ROUND_NECK, {"keep": 0.3, "rows": 1}),
    (120, "o4saken_chinesebob01", "inverted_bob", "Inverted bob", STRAIGHT, None),
    (121, "o4saken_long01", "shaggy", "Long shaggy", STRAIGHT, ROUND_NECK, {"sexes": ("Female", "Male")}),
)]

BEARDS = [{"id": 101, "item": "elvs_scruffy_beard1", "label": "Long wavy beard", "under": 2, "strips": 1500}]

# item: (title, author, source page, licence as the item's own files state it, pack it came in)
CREDITS = {
    "elvs_short_side_do": ("elvs_thejournalist1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1479", "CC BY", "hair02"),
    "elvs_daisy_hair": ("elvs_daisyhair1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1859", "CC BY", "hair02"),
    "elvs_keylth_hair": ("elvs_keylth_hair_m1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2173", "CC BY", "hair02"),
    "elvs_braid_bun": ("elvs_braid_bun_q1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2177", "CC BY", "hair02"),
    "elvs_maxwell_hair": ("maxwell_hair_mh", "Elvaerwyn", "http://www.makehumancommunity.org/node/1639", "CC BY", "hair02"),
    "elvs_island_princess_hair": ("elvs_island_princess1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1811", "CC BY", "hair02"),
    "elvs_short_daisy_hair": ("elvs_short_daisyh1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1860", "CC BY", "hair02"),
    "elvs_50s_updo": ("elv_50supdo1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2001", "CC BY", "hair02"),
    "elvs_adrienne_hair": ("elvs_adrienne_hair1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1862", "CC BY", "hair02"),
    "elvs_inverted_curly_bob": ("elvs_inverted_curlybob1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2683", "CC BY", "hair02"),
    "elvs_ashley_may_hair": ("elvs_ashley_mayhair1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1861", "CC BY", "hair02"),
    "elvs_micky_afro": ("elvs_mickey_afro", "Elvaerwyn", "http://www.makehumancommunity.org/node/2817", "CC BY", "hair02"),
    "elvs_wavy_bob": ("elvscurly_bob1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1551", "CC BY", "hair02"),
    "elvs_hazel_hair": ("elvs_hazel_hair", "Elvaerwyn", "http://www.makehumancommunity.org/node/2816", "CC BY", "hair02"),
    "elvs_grump_hair": ("elvs_grumphair", "Elvaerwyn", "http://www.makehumancommunity.org/node/2796", "CC BY", "hair02"),
    "elvs_that_80s_babe_hair": ("elvs_that80sbabe_m1", "Elvaerwyn", "http://www.makehumancommunity.org/node/2174", "CC BY", "hair02"),
    "elvs_katherine_hair": ("elvs_katherinehair1", "Elvaerwyn", "http://www.makehumancommunity.org/node/1863", "CC BY", "hair02"),
    "elvs_braided_rows": ("cornrowsofelv5", "Elvaerwyn", "http://www.makehumancommunity.org/node/1659", "CC BY", "hair02"),
    "o4saken_curly01": ("o4saken_curly01", "04saken (shared by punkduck)", "http://www.makehumancommunity.org/node/1466", "CC BY 4.0", "hair03"),
    "o4saken_chinesebob01": ("o4saken_chinesebob01", "04saken (shared by punkduck)", "http://www.makehumancommunity.org/node/1474", "CC BY 4.0", "hair03"),
    "o4saken_long01": ("o4saken_long01", "04saken (shared by punkduck)", "http://www.makehumancommunity.org/node/1471", "CC BY 4.0", "hair01"),
    "elvs_scruffy_beard1": ("elvs_beard1_longscruffy3", "Elvaerwyn", "http://www.makehumancommunity.org/node/2611", "CC BY", "bodyparts06"),
}

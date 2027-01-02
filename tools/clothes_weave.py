"""The cloth of clothes whose makers left it out: threads, knit, felt or grain, as relief and as faint unevenness of the colour.

Taken from photographs of cloth (PHOTOS, all CC0 from polyhaven.com, in the folder FABRICS names), or where there is none made here from
numbers alone. Both in millimetres on the body, so every piece's threads are the same size whatever its picture's scale.
WEAVES says what each set of textures (painted_as in tools/clothes.py) is made of: one word for all of it, or one for each of its zones.
Sets whose own relief shows the cloth aren't listed.
"""
import functools
import glob
import os

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, zoom

# how far apart threads or grains are (mm), how steep the relief is, how uneven the colour, and how much of the picture's folds is made relief
KINDS = {
    "jersey": (2.6, 0.20, 0.012, 0.6),
    "plain": (2.0, 0.16, 0.013, 0.6),
    "twill": (2.8, 0.22, 0.018, 0.6),
    "denim": (3.0, 0.30, 0.035, 0.6),
    "wool": (3.2, 0.26, 0.035, 0.6),
    "knit": (4.5, 0.12, 0.020, 2.2),
    "fleece": (3.6, 0.24, 0.030, 0.6),
    "leather": (3.4, 0.24, 0.030, 0.8),
}
# by kind: Poly Haven's name, how wide the picture lies on the body (mm; wider than life, or its threads were too fine to see),
# how steep the relief is, how uneven the colour, and how uneven the shine
PHOTOS = {
    "jersey": ("jogging_melange", 750, 0.17, 0.020, 0.25),
    "plain": ("rough_linen", 740, 0.15, 0.022, 0.25),
    "twill": ("poly_wool_herringbone", 860, 0.20, 0.035, 0.35),
    "denim": ("denim_fabric_03", 740, 0.26, 0.060, 0.35),
    "wool": ("poly_wool_herringbone", 960, 0.24, 0.055, 0.35),
    "knit": ("knitted_fleece", 930, 0.16, 0.030, 0.3),
    "fleece": ("polar_fleece", 300, 0.22, 0.040, 0.35),
    "leather": ("brown_leather", 420, 0.22, 0.060, 0.5),
}
FABRICS = None              # the folder with a folder for each of these, or None
LEAST = 3.6                 # px a thread or grain takes up at least: finer ones would shimmer
FINE = 1.2                  # mm to a pixel: coarser pictures get relief twice their size

WEAVES = {
    "toigo_basic_tucked_t_shirt": "jersey",
    "male_casualsuit06_plain": "jersey",
    "female_sportsuit01": "jersey",
    "toigo_halter_dress_midi": "jersey",
    "toigo_shift_dress": "wool",
    "toigo_wool_pants": "wool",
    "toigo_fisherman_sweater": "knit",
    "toigo_long_full_skirt": "plain",
    "toigo_gloves_long_gloss0.35": "leather",
    "toigo_gloves_short_gloss0.35": "leather",
    "toigo_female_suit": {"main": "twill", "shirt": "plain"},
    "male_elegantsuit01": {"main": "twill", "shirt": "plain", "tie": "plain"},
    "female_elegantsuit01": {"skirt": "twill", "shirt": "plain", "stripes": "plain"},
    "male_casualsuit01": "denim",
    "female_casualsuit01": "denim",
    "male_casualsuit03": {"shirt": "plain", "stripes": "plain", "denim": "denim"},
    "male_casualsuit05": {"main": "twill", "shirt": "plain", "stripes": "plain"},
    "male_worksuit01": {"main": "denim", "shirt": "jersey", "shoes": "leather"},
    "rehmanpolanski_viking_pants": "leather",
    "rehmanpolanski_viking_boots_gloss0.35": "leather",
    "shoes03_gloss0.5": {"main": "leather", "socks": "jersey"},
    "own_boxers": {"main": "jersey"},
    "own_trunks_short": {"main": "jersey"},
    "own_briefs": {"main": "jersey"},
    "own_shorts_high": {"main": "jersey"},
    "wolgade_female_top_01": "jersey",
    "wolgade_female_panties_01": "jersey",
    # the Extras mod's
    "elvs_male_shirt_untucked_bd1": {"main": "plain"},
    "elvs_male_coveralls_1_plain": "twill",
    "elvs_male_athletic_tank1": "jersey",
    "elvs_male_trouser_short_1": {"main": "twill", "belt": "leather"},
    "elvs_hooded_sweat_jacket1": "fleece",
    "elvs_emt_uniform_pants_female": "twill",
    "elvs_emt_uniform_pants_male": "twill",
    "mindfront_m_suit_01": {"main": "twill", "shirt": "plain", "tie": "plain"},
    "mindfront_f_one_piece_swimsuit_01": "jersey",
    "mindfront_male_swimming_trunks_01": "plain",
    "punkduck_winter_coat": {"main": "wool", "lining": "wool"},
    "punkduck_black_cocktail_dress": {"main": "plain"},
    "punkduck_winter_boots": {"main": "leather", "lining": "fleece"},
}


def noise(size, across, down, seed):
    """Unevenness, about -2..2, in spots so many pixels wide and high; it goes on over the picture's edges."""
    n = gaussian_filter(np.random.default_rng(seed).standard_normal((size, size)).astype(np.float32), (down, across), mode="wrap")
    return n / n.std()


@functools.lru_cache(16)
def photo(kind, mm):
    """A photograph's slopes (right, up the picture), its unevenness of colour and its shine, at so many mm to a pixel; None without one."""
    if FABRICS is None or kind not in PHOTOS:
        return None
    name, wide = PHOTOS[kind][:2]

    def read(*words):
        found = [f for w in words for f in sorted(glob.glob(os.path.join(glob.escape(os.path.join(FABRICS, name)), "*_%s_*" % w)))]
        if not found:
            raise SystemExit("error: no %s picture of %s in %s" % (words[0], name, FABRICS))
        with Image.open(found[0]) as im:
            return np.asarray(im.convert("RGB")).astype(np.float32)

    def sized(a):
        side = max(8, round(wide / mm))
        return np.asarray(Image.fromarray(a).resize((side, max(8, round(side * a.shape[0] / a.shape[1]))), Image.BOX if side < a.shape[1] else Image.BICUBIC))

    def even(a):                                            # without what is broad, so that the tiles don't show
        a = a - gaussian_filter(a, len(a) / 12, mode="wrap")
        return np.clip(a / max(1e-6, a.std()), -3, 3)
    n = read("nor_gl") / 127.5 - 1
    slopes = [even(sized(n[..., c] / np.maximum(n[..., 2], 0.2))) for c in (0, 1)]
    grey = even(sized(np.log(read("diff", "albedo").mean(-1) + 8)))
    return slopes[0], slopes[1], grey, -even(sized(read("arm")[..., 1]))


def tiled(a, size):
    return a[np.arange(size)[:, None] % a.shape[0], np.arange(size)[None] % a.shape[1]]


def cloth(kind, size, mm):
    """The height of one kind of cloth, about -1..1, on a picture so many pixels wide, each mm wide."""
    step = max(KINDS[kind][0] / mm, LEAST)
    count = 2 * max(1, round(size / step / 2))              # whole pairs of threads, so that it goes on over the picture's edges
    y, x = np.meshgrid(*[np.arange(size, dtype=np.float32) * count / size] * 2, indexing="ij")
    wave = lambda t: np.sin(2 * np.pi * t)  # noqa: E731
    if kind in ("jersey", "knit"):                          # columns of small Vs
        return 0.6 * np.abs(wave(x / 2)) + 0.6 * wave(y + np.abs((x % 1) - 0.5)) - 0.4
    if kind == "plain":
        return wave(x / 2) * wave(y / 2) + 0.3 * noise(size, 6 * step, 0.5, 1) * 0.5 + 0.3 * noise(size, 0.5, 6 * step, 2) * 0.5
    if kind in ("twill", "denim"):
        return 0.8 * wave(x / 2 + y / 2) + 0.25 * wave(y) + 0.2 * noise(size, 0.5, 5 * step, 3)
    if kind == "wool":
        return 0.45 * wave(x / 2 + y / 2) + 0.5 * noise(size, step / 5, step / 5, 4)
    if kind == "fleece":
        return 0.7 * noise(size, step / 5, step / 5, 5)
    return grain(size, step)


def grain(size, step):
    """Leather's: small cushions with creases between them."""
    from scipy.spatial import cKDTree
    n = max(2, round(size / step))
    rng = np.random.default_rng(6)
    at = (np.stack(np.meshgrid(np.arange(n), np.arange(n)), -1).reshape(-1, 2) + rng.random((n * n, 2))) * size / n
    y, x = np.mgrid[:size, :size]
    d = cKDTree(at % size, boxsize=size).query(np.stack([x, y], -1).reshape(-1, 2), 2, workers=2)[0]
    return np.clip((d[:, 1] - d[:, 0]) / step * 3, 0, 1).reshape(size, size).astype(np.float32) * 1.6 - 0.8


def of(name, much):
    """How much of each kind of cloth is where, by kind: much is how much of each pixel is of which zone."""
    kinds = WEAVES.get(name, {})
    if isinstance(kinds, str):
        kinds = dict.fromkeys(much, kinds)
    parts = {}
    for zone, kind in kinds.items():
        parts[kind] = parts.get(kind, 0) + much[zone]
    return parts


def uneven(px, parts, mm):
    """The picture with its cloth's threads not all of one colour."""
    size = len(px)
    by = np.zeros((size, size), np.float32)
    for kind, much in parts.items():
        real = photo(kind, mm)
        if real:
            by += much * PHOTOS[kind][3] * tiled(real[2], size)
            continue
        s = KINDS[kind][0] / mm
        n = noise(size, s / 3, s / 3, 7) if kind in ("leather", "fleece", "knit", "jersey", "wool") else 0.7 * (noise(size, 0.6, 5 * s, 8) + noise(size, 5 * s, 0.6, 9))
        by += much * KINDS[kind][2] * n
    out = px.copy()
    light = px[..., :3].astype(np.float32)
    out[..., :3] = np.clip(np.round(light * (1 + by[..., None]) + 25 * by[..., None]), 0, 255)       # black cloth shows it too
    return out


def relief(ng, px, parts, mm, own):
    """The normal map with the cloth's relief on it, larger where the picture is coarse. own: it had relief of its own, folds and all."""
    size = len(px)
    big = size * 2 if mm > FINE else size
    k = big // size
    at = np.stack([zoom(ng[..., c].astype(np.float32), big / len(ng), order=1) if len(ng) != big else ng[..., c].astype(np.float32) for c in range(4)], -1)
    n = at[..., :3] / 127.5 - 1
    slope = n[..., :2] / np.maximum(n[..., 2:], 0.2)
    grey = px[..., :3].astype(np.float32).mean(-1)
    folds = np.log(grey + 12) - np.log(gaussian_filter(grey, 40, mode="wrap") + 12)
    for kind, much in parts.items():
        _, steep, _, fold = KINDS[kind]
        w = zoom(much.astype(np.float32), k, order=1) if k > 1 else much
        if own:
            fold = 0
        real = photo(kind, mm / k)
        if real:
            for c in (0, 1):
                slope[..., c] += w * PHOTOS[kind][2] / 2 ** 0.5 * tiled(real[c], big)
            at[..., 3] *= 1 + (w * PHOTOS[kind][4] * tiled(real[3], big))
        else:
            gy, gx = np.gradient(cloth(kind, big, mm / k))
            s = steep / max(1e-6, np.sqrt((gx ** 2 + gy ** 2).mean()))
            slope[..., 0] -= w * s * gx
            slope[..., 1] += w * s * gy                     # green points up the picture
        if fold:
            f = gaussian_filter(folds, 0.7 if kind == "knit" else 1.5)
            f = zoom(f, k, order=1) if k > 1 else f
            gy, gx = np.gradient(f)
            slope[..., 0] -= w * np.clip(gx * k * fold * 3, -0.4, 0.4)
            slope[..., 1] += w * np.clip(gy * k * fold * 3, -0.4, 0.4)
    n = np.dstack([slope, np.ones((big, big), np.float32)])
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return np.dstack([np.round((n + 1) * 127.5), np.round(at[..., 3])]).clip(0, 255).astype(np.uint8)

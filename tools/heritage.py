r"""Writes the ethnicities the character screen offers (Heritage.xml in a kit's folder).

usage: python -I tools/heritage.py KIT

Each group is a starting point (face, skin, hair and eye colour) and the range its shapes stay in while it is chosen: the face, the
length of the legs, the width of the hips, and the hairstyles. Colours of skin, hair and eyes are only a start (decided 2026-12-28).
KIT is the body kit's folder, whose skin pictures turn a skin tone into the tone slider's value: the tones below are ITA degrees
(individual typology angle: above 55 very light, 41-55 light, 28-41 intermediate, 10-28 tan, -30-10 brown, below dark).

The groups are broad regions, and people within one differ more than the groups do from each other; the ranges are
typical, not strict, and "Any" lifts them. What women and men each have (SEXES) limits every group and "Any" too.

Where the numbers come from:
  nose, lips, face width and length: Zhuang et al. 2010, Ann Occup Hyg 54(4), table 4 (3,997 US workers; against white
    workers, African-American: nose 7.6 mm wider and 2.3 mm flatter, lips 3.7 mm wider; Hispanic: nose 2.7 mm wider, face
    3.6 mm wider; others, mostly Asian: nose 3.5 mm wider and 2.1 mm flatter, face 5.0 mm wider)
  eye spacing: a 2022 meta-analysis of the intercanthal distance (PMC9029890; women: African 37.1 mm, Asian 35.9,
    Southeast Asian 32.7, Hispanic 32.2, Middle Eastern 30.9, white 30.7)
  nose length in the Middle East: Farkas et al. 2005, J Craniofac Surg 16(4)
  hair and eye colours and eye folds: Wikipedia, "Human hair color", "Blond", "Eye color", "Epicanthic fold"
  legs and hips: Bogin and Varela-Silva 2010, Int J Environ Res Public Health 7(3) (PMC2872302) on sitting height against
    stature: longest legs for Australian Aboriginals, then African groups, shortest for Asian and Indigenous American ones, with
    much overlap; so the ranges only move their ends. Which way each goes is from there, how far is our judgement
  women and men: Kesterke et al. 2016, Biol Sex Differ 7:23 (men: larger nose, brow ridge and chin, less cheek and eye); how far a
    slider goes is our judgement, wide enough for a soft-faced man or a strong-faced woman
  skin tones and hairstyles: our own judgement, from the ITA classes; no one study covers every group
A group's first hairstyle is what a character gets whose own style isn't among them.
Group ids are saved with players' bodies: never renumber one, only add.
"""
import math
import os
import sys
from xml.sax.saxutils import quoteattr

import numpy as np
from PIL import Image

SHARES = ("african", "asian", "caucasian")
EVERY_STYLE = tuple(range(1, 11))
LOOSE = tuple(i for i in EVERY_STYLE if i != 6)             # straight to curly: all but the afro
MEN_LOOSE = (7, 8, 9, 10, 11, 12, 13, 1)                    # the men's: no braid or bobs, long hair rugged
MEN_COILED = (6, 7, 10, 1)
COILED = (6, 7, 10, 1, 3)                                   # ponytail, braid, afro, short crop, slicked back
DARK = ("Black", "Dark brown")
FOLD = "eye-epicanthus"
SPREAD = 0.5                # how far a face slider goes to either side of the group's start
FACE = ["head-scale-horiz", "head-scale-vert", "forehead-nubian", "eye-scale", "eye-trans-horiz", "eye-corner1", "eye-corner2",
        "eye-eyefold", "nose-scale-horiz", "nose-scale-vert", "nose-scale-depth", "nose-width1", "nose-width2", "nose-width3", "nose-hump",
        "nose-compression", "nose-flaring", "nose-nostrils-width", "mouth-scale-horiz", "mouth-upperlip-volume", "mouth-lowerlip-volume",
        "cheek-bones"]

LEGS, HIPS = "measure-upperleg-height", "hip-scale-horiz"
LONG_LEGS, MIDDLE_LEGS, SHORT_LEGS = (-0.45, 1), (-0.75, 0.95), (-1, 0.65)
LEG_RANGE = {5: SHORT_LEGS, 6: SHORT_LEGS, 7: SHORT_LEGS, 8: SHORT_LEGS, 9: MIDDLE_LEGS, 10: (-0.3, 1), 11: LONG_LEGS, 12: (-0.35, 1), 13: LONG_LEGS,
             14: LONG_LEGS, 15: SHORT_LEGS}
HIP_RANGE = {1: (-0.7, 1), 8: (-0.6, 1), 10: (-1, 0.6), 11: (-1, 0.75), 12: (-1, 0.6), 13: (-1, 0.75), 14: (-1, 0.75)}
SEXES = {
    "female": {"chin-width": (-1, 0.45), "chin-height": (-1, 0.5), "chin-prominent": (-1, 0.5), "chin-bones": (-1, 0.5), "nose-scale-horiz": (-1, 0.65),
               "nose-scale-vert": (-1, 0.65), "nose-volume": (-1, 0.6), "head-square": (0, 0.5), "head-rectangular": (0, 0.6), "eye-scale": (-0.6, 1),
               "mouth-upperlip-volume": (-0.7, 1), "mouth-lowerlip-volume": (-0.7, 1), "measure-neck-circ": (-1, 0.45), "measure-shoulder-dist": (-1, 0.6),
               "torso-vshape": (-1, 0.5), HIPS: (-0.6, 1)},
    "male": {"chin-width": (-0.4, 1), "chin-height": (-0.5, 1), "chin-prominent": (-0.6, 1), "chin-bones": (-0.4, 1), "chin-triangle": (-1, 0.5), "nose-scale-horiz": (-0.6, 1),
             "nose-scale-vert": (-0.6, 1), "nose-volume": (-0.6, 1), "nose-point": (-1, 0.5), "head-invertedtriangular": (0, 0.5), "head-round": (0, 0.7),
             "eye-scale": (-1, 0.35), "mouth-upperlip-volume": (-1, 0.35), "mouth-lowerlip-volume": (-1, 0.45), "cheek-volume": (-1, 0.6),
             "measure-neck-circ": (-0.45, 1), "measure-shoulder-dist": (-0.5, 1), "torso-vshape": (-0.4, 1), HIPS: (-1, 0.4), "buttocks-volume": (-1, 0.5)},
}

# id, name, face shares and skin shares (African, Asian, Caucasian), tone (darkest and lightest typical, for the record; only the start, between them, is used), face sliders on top of
# the shares, highest inner eye fold, hairstyles, hair colours, eye colours
GROUPS = [
    (1, "Northern European", (0, 0, 1), (0, 0, 1), (38, 54, 66), {}, 0.15, LOOSE,
     ("Dark brown", "Brown", "Light brown", "Auburn", "Ginger", "Dark blonde", "Blonde", "Platinum"), (1, 2, 3, 4, 5, 6, 7, 8, 9)),
    (2, "Southern European", (0.05, 0, 0.95), (0, 0, 1), (27, 42, 54), {"nose-hump": 0.2, "nose-scale-vert": 0.1}, 0.1, LOOSE,
     ("Black", "Dark brown", "Brown", "Light brown", "Auburn", "Dark blonde"), (1, 2, 3, 4, 5, 9)),
    (3, "Middle Eastern & North African", (0.12, 0.05, 0.83), (0.1, 0, 0.9), (10, 31, 48), {"nose-hump": 0.3, "nose-scale-vert": 0.25},
     0.15, LOOSE, ("Black", "Dark brown", "Brown", "Light brown", "Auburn"), (1, 2, 3, 4, 9)),
    (4, "South Asian", (0.2, 0.12, 0.68), (0.35, 0, 0.65), (-25, 10, 38), {"nose-hump": 0.1, "eye-scale": 0.15}, 0.2, LOOSE,
     ("Black", "Dark brown", "Brown"), (1, 2, 3)),
    (5, "Central Asian", (0, 0.55, 0.45), (0, 0.5, 0.5), (18, 38, 54), {}, 0.8, LOOSE,
     ("Black", "Dark brown", "Brown", "Light brown"), (1, 2, 3, 4)),
    (6, "East Asian", (0, 1, 0), (0, 1, 0), (25, 43, 57), {}, 1, LOOSE, DARK, (1, 2)),
    (7, "Southeast Asian", (0.15, 0.85, 0), (0.15, 0.85, 0), (2, 24, 45), {}, 0.8, LOOSE, DARK, (1, 2)),
    (8, "Polynesian & Micronesian", (0.25, 0.6, 0.15), (0.3, 0.6, 0.1), (-20, 10, 32), {"head-scale-horiz": 0.1}, 0.6, LOOSE, DARK, (1, 2)),
    (9, "Melanesian", (0.75, 0.15, 0.1), (0.85, 0.15, 0), (-65, -42, -12), {}, 0.3, COILED,
     ("Black", "Dark brown", "Brown", "Dark blonde", "Blonde"), (1, 2)),
    (10, "Aboriginal Australian", (0.65, 0.1, 0.25), (0.85, 0, 0.15), (-65, -40, -8), {}, 0.2, LOOSE, ("Black", "Dark brown", "Brown"), (1, 2)),
    (11, "West & Central African", (1, 0, 0), (1, 0, 0), (-74, -52, -25), {}, 0.2, COILED, DARK, (1, 2)),
    (12, "East African", (0.72, 0, 0.28), (0.9, 0, 0.1), (-68, -38, -5), {"head-scale-horiz": -0.15}, 0.2, COILED, DARK, (1, 2)),
    (13, "Southern African", (0.85, 0.15, 0), (0.8, 0.2, 0), (-60, -28, 8), {}, 0.6, COILED, DARK, (1, 2)),
    (14, "African American & Caribbean", (0.8, 0, 0.2), (0.8, 0, 0.2), (-62, -28, 18), {}, 0.2, COILED, ("Black", "Dark brown", "Brown"), (1, 2, 3)),
    (15, "Indigenous American", (0, 0.7, 0.3), (0.1, 0.75, 0.15), (3, 24, 42), {"cheek-bones": 0.15, "nose-hump": 0.1}, 0.7, LOOSE, DARK, (1, 2)),
    (16, "Latin American", (0.1, 0.28, 0.62), (0.1, 0.2, 0.7), (0, 30, 52), {}, 0.4, LOOSE,
     ("Black", "Dark brown", "Brown", "Light brown", "Dark blonde"), (1, 2, 3, 4)),
]


def ita(rgb):
    c = np.clip(np.asarray(rgb) / 255, 0, 1)
    c = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    xyz = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]]) @ c / (0.9505, 1, 1.089)
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return math.degrees(math.atan2(116 * f[1] - 66, 200 * (f[1] - f[2])))


def main(kit):
    out = os.path.join(kit, "Heritage.xml")
    sex = "male" if os.path.exists(os.path.join(kit, "Skins", "young_asian_male.png")) else "female"
    face = {}
    for a in SHARES:                                        # the cheeks, nose and brow of each skin
        im = Image.open(os.path.join(kit, "Skins", "young_%s_%s.png" % (a, sex))).convert("RGB")
        face[a] = np.asarray(im, np.float32)[850:1270, 1560:1680].reshape(-1, 3).mean(0)

    def tone(shares, wanted):
        """The tone slider's value that gives this ITA (Paint.Skin's curve)."""
        base = sum(face[a] * s for a, s in zip(SHARES, shares))
        steps = np.linspace(-1, 1, 201)
        found = [ita(255 * (base / 255) ** (2 ** (0.9 * t))) for t in steps]
        return round(float(steps[int(np.argmin(np.abs(np.array(found) - wanted)))]), 2)

    lines = ['<?xml version="1.0" encoding="utf-8"?>',
             "<!-- Written by tools/heritage.py, which says where the numbers come from. Change them there. -->", "<Heritage>"]
    limits = SEXES[sex]

    def limited(control, low=-9, high=9, start=None):
        """A control's range: the group's and the sex's."""
        least, most = limits.get(control, (-9, 9))
        low, high = max(low, least), min(high, most)
        if start is not None and not low <= start <= high or low >= high:
            raise SystemExit("error: %s starts outside its range" % control)
        return '\t\t<Control Name="%s"%s Low="%g" High="%g" />' % (control, "" if start is None else ' Start="%g"' % start, low, high)

    lines += ['\t<Group Id="0" Name="Any">'] + [limited(c) for c in sorted(limits)] + ["\t</Group>"]
    for i, name, shares, skins, (dark, start, light), extra, fold, styles, colours, eyes in GROUPS:
        if sex == "male":
            styles = MEN_COILED if styles == COILED else MEN_LOOSE
        lines.append("\t<Group Id=\"%d\" Name=%s Hair=\"%s\" HairColours=%s Eyes=\"%s\">" % (
            i, quoteattr(name), " ".join(map(str, styles)), quoteattr(",".join(colours)), " ".join(map(str, eyes))))
        for prefix, share in (("", shares), ("skin-", skins)):
            for a, s in zip(SHARES, share):
                lines.append('\t\t<Control Name="%s%s" Start="%g" />' % (prefix, a, s))
        lines.append('\t\t<Control Name="skin-tone" Start="%g" />' % tone(skins, start))
        lines.append('\t\t<Control Name="skin-warmth" Start="0" />')
        lines.append('\t\t<Control Name="%s" Start="0" Low="%g" High="%g" />' % (FOLD, -1 if fold < 0.5 else -0.7, fold))
        for c in FACE:
            s = extra.get(c, 0)
            lines.append(limited(c, max(-1, s - SPREAD), min(1, s + SPREAD), s))
        body = {LEGS: LEG_RANGE.get(i, MIDDLE_LEGS), HIPS: HIP_RANGE.get(i, (-1, 1))}
        lines += [limited(c, *r) for c, r in body.items()]
        lines += [limited(c) for c in sorted(limits) if c not in body and c not in FACE]
        unknown = set(extra) - set(FACE)
        if unknown:
            raise SystemExit("error: %s sets %s, which has no range" % (name, unknown))
        lines.append("\t</Group>")
    lines.append("</Heritage>")
    with open(out, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("\n".join(lines) + "\n")
    print("wrote %s: %d groups" % (out, len(GROUPS)))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

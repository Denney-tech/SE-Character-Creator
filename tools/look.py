r"""Builds the look half of a body kit: Look.xml and the pictures the plugin paints skins, makeup, hair and eyes from.

usage: python -I tools/look.py BASE_SAMPLE ASSETS MPFB_TEXTURES OUT [CLOTHES]

BASE_SAMPLE is the kit's base sample (skins/ holds its skins, layers.json its materials); ASSETS a folder of MakeHuman's
system assets (hair/, eyebrows/, eyelashes/, eyes/); MPFB_TEXTURES MPFB's own masks (mpfb_lips.jpg, ...); all CC0.
OUT is the kit's folder. For the men,
CLOTHES holds the CC0 community beards (MESHES) and BASE_SAMPLE/body.npz the base body's vertices, helpers included (co: Blender
space, m). Ids in the tables below are saved with players' bodies: never renumber one, only add.
Hair and brow pictures become grey maps of light and dark, average half grey, which the plugin multiplies by the
chosen colour. The masks are drawn on MakeHuman's UV map. Needs numpy, scipy and Pillow.
"""
import gzip
import json
import os
import re
import struct
import sys
import tempfile
from xml.sax.saxutils import quoteattr

import numpy as np
from PIL import Image, ImageDraw, ImageFile
from scipy.ndimage import binary_closing, binary_dilation, distance_transform_edt, gaussian_filter, label

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import kit  # noqa: E402  (tools/kit.py)

ImageFile.LOAD_TRUNCATED_IMAGES = True                 # some community pictures have a damaged colour profile, which this skips
SIZE = 2048
HAIR = [(1, "ponytail01", "Ponytail"), (2, "long01", "Long"), (3, "braid01", "Braid"), (4, "bob01", "Side bob"),
        (5, "bob02", "Bob"), (6, "afro01", "Afro"), (7, "short01", "Short crop"), (8, "short02", "Tousled"),
        (9, "short03", "Side sweep"), (10, "short04", "Slicked back")]
# Long styles hang on bones of their own: strands across the back, links down each, where they leave the head (m above
# the head bone), and how far below that a hair card must reach to hang (m). None: the whole style moves with the head, not with the neck and shoulders it was fitted over.
HANGS = {1: (1, 6, 0.02, 0.1), 2: (6, 4, -0.03, 0.06), 3: (1, 8, -0.03, 0.06), 4: None, 5: None}
ROUND = {"afro01"}             # made of cards at all angles: lit as one round shape, not card by card
BROWS = [(i, "eyebrow%03d" % i, "Style %d" % i) for i in range(1, 13)]
LASHES = [(i, "eyelashes%02d" % i, "Style %d" % i) for i in range(1, 5)]
EYES = [(1, "brown", "Brown"), (2, "brownlight", "Light brown"), (3, "green", "Green"), (4, "bluegreen", "Blue green"),
        (5, "blue", "Blue"), (6, "lightblue", "Light blue"), (7, "deepblue", "Deep blue"), (8, "ice", "Ice"), (9, "grey", "Grey")]
FOREHEAD = np.s_[980:1140, 1610:1650]
CARDS = {2: 2300, 3: 900, 4: 450, 5: 550, 6: 1000, 7: 1500}         # strips of hair per facial hair style; stubble is only painted
MESHES = {7: ("rehmanpolanski_beard_viking", "rehmanpolanski_moustache_viking"), 8: ("rehmanpolanski_moustache_viking",)}      # facial hair that is a ready mesh
UNDER = {7: "full", 8: "moustache"}                    # the painted style beneath it
ATLAS = {"strips": (0.5, 0, 0.5, 0.5), "rehmanpolanski_beard_viking": (0, 0, 0.5, 1), "rehmanpolanski_moustache_viking": (0.5, 0.5, 0.25, 0.5)}
BEARDS = [(1, "stubble", "Stubble"), (2, "full", "Full beard"), (3, "goatee", "Goatee"), (4, "moustache", "Moustache"),
          (5, "chin", "Chin beard"), (6, "jaw", "Jawline beard"),
          (7, "viking", "Viking beard"), (8, "viking_moustache", "Viking moustache")]
UNDERCOAT = 4400                                       # strips of short hair on the scalp
STRAY = 0.014                                          # m past the hairline where fine hairs are planted, for hairstyles that reach farther
BROW_HAIRS = 420                                       # strips in a pair of brows
BROW_ASSETS = [None]                                   # the folder with the brows' pictures
HAIRLINE = 0.012                                       # m over which they thin out towards the bare skin
RETIRED = {"male": {2, 3, 4, 5}}                         # kept for bodies saved with them, not offered: too soft a look for the men
COVERED = {1, 2, 3, 4, 5, 7, 8, 9, 10}                 # the hairstyles with them underneath; not the tightly curled
AGES = {"young": 0.0, "middleage": 0.5, "old": 1.0}

# On the 2048 map the face lies on its side: up is towards smaller x, its middle is y = 1060, mirrored about it.
MIDDLE = 1060.0
EYE = (1717.0, 76.0)          # the lid gap's middle: x, and how far from the face's middle line


def places(model, names=("CC_Head_Skin",)):
    """Where each pixel of the head's skin (or these materials') is on the body (m, game space), or NaN."""
    pos, uv, parts = kit.read_model(model, tempfile.mkdtemp())[:3]
    out = np.full((SIZE, SIZE, 3), np.nan, np.float32)
    for name, indices in parts:
        if name not in names:
            continue
        for t in np.asarray(indices).reshape(-1, 3):
            a, b, c = uv[t] * SIZE
            d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
            if abs(d) < 1e-9:
                continue
            lo = np.maximum(np.floor(np.min((a, b, c), axis=0)).astype(int) - 1, 0)
            hi = np.minimum(np.ceil(np.max((a, b, c), axis=0)).astype(int) + 2, SIZE)
            x, y = np.meshgrid(np.arange(lo[0], hi[0]) + 0.5, np.arange(lo[1], hi[1]) + 0.5)
            u = ((b[1] - c[1]) * (x - c[0]) + (c[0] - b[0]) * (y - c[1])) / d
            v = ((c[1] - a[1]) * (x - c[0]) + (a[0] - c[0]) * (y - c[1])) / d
            inside = (u >= -0.05) & (v >= -0.05) & (u + v <= 1.05)
            u, v = u[inside][:, None], v[inside][:, None]
            j, i = np.nonzero(inside)
            out[j + lo[1], i + lo[0]] = u * pos[t[0]] + v * pos[t[1]] + (1 - u - v) * pos[t[2]]
    return out


def beards(at, lips):
    """The facial hair masks: areas given on the head itself, in the height from the chin (0) to the eyes (1), filled with short
    hairs."""
    eye, chin = at[1136, 1717], at[1060, 2020]
    h = eye[1] - chin[1]
    side, up, front = np.abs(at[..., 0]) / h, (at[..., 1] - chin[1]) / h, (eye[2] - at[..., 2]) / h   # front: 0 at the eyes, less towards the ears
    soft = lambda d, w=0.035: 1 / (1 + np.exp(-np.clip(np.nan_to_num(d, nan=-9) / w * 4, -40, 40)))
    rng = np.random.default_rng(11)
    wobble = gaussian_filter(rng.normal(size=(SIZE, SIZE)).astype(np.float32), 5)
    wobble *= 0.012 / wobble.std()
    up = up + wobble                                        # no edge as clean as a cut
    bare = 1 - np.clip(gaussian_filter(np.maximum(lips, 0), 2) * 1.6, 0, 1)
    cheek = 0.40 + 0.22 * np.clip((-front - 0.05) / 0.45, 0, 1)      # the cheek line, rising from the mouth to the ear
    burn = soft(0.95 - up) * soft(-front - 0.52) * soft(0.80 + front) * soft(0.575 - side, 0.02)          # the sideburns, before the ears
    throat = soft(up + 0.10 + 0.5 * np.clip(front + 0.2, -0.4, 0))
    ear = 1 - soft(up - 0.42) * soft(side - 0.575, 0.02)
    jaw = np.maximum(soft(cheek - up) * soft(0.80 + front) * ear, burn) * throat
    lip = soft(up - 0.42 + 0.35 * side) * soft(0.60 - 0.55 * side - up) * soft(0.31 - side, 0.06) * soft(front + 0.25)      # slants down
    chin_ = soft(0.27 - side) * soft(0.36 - up) * throat * soft(front + 0.35)
    corner = soft(side - 0.17) * soft(0.30 - side) * soft(0.50 - up) * soft(up) * soft(front + 0.35)
    low = soft(0.20 - up) * soft(0.80 + front) * throat
    areas = {"stubble": np.maximum.reduce([jaw, lip, corner]), "full": np.maximum.reduce([jaw, lip, corner]), "goatee": np.maximum.reduce([lip, chin_, corner]),
             "moustache": lip, "chin": chin_, "jaw": np.maximum(low, burn * throat)}
    hairs = np.zeros((SIZE, SIZE), np.float32)              # short strokes, down the face (towards larger x)
    n = 45000
    x, y = rng.uniform(1480, SIZE - 16, n), rng.uniform(560, 1560, n)
    slope, dark = rng.normal(0, 0.35, n), rng.uniform(0.45, 1, n)
    for k in range(9):
        np.maximum.at(hairs, ((y + slope * k).astype(int), (x + k).astype(int)), dark)
    hairs = gaussian_filter(hairs, 0.6)
    hairs /= np.percentile(hairs[600:1500, 1500:2000], 90)
    dots = gaussian_filter((rng.random((SIZE, SIZE)) < 0.10).astype(np.float32), 0.8)
    dots /= np.percentile(dots, 95)
    out = {}
    for name, area in areas.items():
        fill = 0.22 + 0.38 * np.clip(dots, 0, 1) if name == "stubble" else 0.84 + 0.15 * np.clip(hairs, 0, 1)
        edge = np.clip(1.6 * area - 0.6 * (1 - np.clip(hairs, 0, 1)), 0, 1) * (area > 0.02)      # single hairs at the edge
        out[name] = Image.fromarray(np.round(np.clip(edge * fill * bare, 0, 1) * 255).astype(np.uint8), "L")
    return out, {name: area * bare for name, area in areas.items()}


LICENCES = {"CC0": r"cc-?0\b", "CC BY": r"cc[-_ ]*by\b(?![-_ ]*(sa|nc|nd))"}


def fitted(clothes, name, body, licence="CC0"):
    """A community mesh on the base body, as its .mhclo binds it: places (game space), triangles of (vertex, uv) and uvs. No licence:
    the item's own file says nothing of one, only its page does."""
    d = os.path.join(clothes, name)
    text = open(os.path.join(d, name + ".mhclo"), encoding="utf-8", errors="replace").read().splitlines()
    stated = [line for line in text if re.match(r"license|this asset was explicitly released as ", line.lstrip("# "), re.I)]
    if stated if licence is None else not stated or not all(re.search(LICENCES[licence], line, re.I) for line in stated):
        raise SystemExit("error: %s doesn't say it is %s" % (name, licence))
    scale, rows, obj, reading = {}, [], None, False
    for line in text:
        w = line.split()
        if not w or w[0].startswith("#"):
            continue
        if w[0] in ("x_scale", "y_scale", "z_scale"):
            axis = {"x": 0, "y": 2, "z": 1}[w[0][0]]            # MakeHuman's up is y, Blender's z
            scale[w[0][0]] = abs(body[int(w[1]), axis] - body[int(w[2]), axis]) / float(w[3])
        elif re.fullmatch(r"(l_)?shear_[xyz]", w[0]):           # an older form: where the two lay, not how far apart
            axis = {"x": 0, "y": 2, "z": 1}[w[0][-1]]
            scale[w[0][-1]] = abs(body[int(w[1]), axis] - body[int(w[2]), axis]) / abs(float(w[3]) - float(w[4]))
        elif w[0] == "obj_file":
            obj = w[1]
        elif w[0] == "verts":
            reading = True
        elif reading and len(w) == 9:
            rows.append([float(x) for x in w])
        elif reading and len(w) == 1 and w[0].isdigit():
            rows.append([float(w[0]), 0, 0, 1, 0, 0, 0, 0, 0])
        elif reading and rows:                              # some files have a few other lines first
            break
    r = np.array(rows)
    at = sum(r[:, 3 + k, None] * body[r[:, k].astype(int)] for k in range(3))
    at += np.stack([r[:, 6] * scale["x"], -r[:, 8] * scale["z"], r[:, 7] * scale["y"]], 1)
    uvs, faces = [], []
    for line in open(os.path.join(d, obj), encoding="utf-8", errors="replace"):
        w = line.split()
        if w and w[0] == "vt":
            uvs.append((float(w[1]), 1 - float(w[2])))
        elif w and w[0] == "f":
            c = [tuple(int(x) - 1 for x in v.split("/")[:2]) for v in w[1:]]
            faces += [(c[0], c[k], c[k + 1]) for k in range(1, len(c) - 1)]
    return np.stack([-at[:, 0], at[:, 2], at[:, 1]], 1), faces, np.array(uvs)


def bind(at, p):
    """The nearest place on the triangles p for each point: which triangle, the shares of its corners, and the way there."""
    from scipy.spatial import cKDTree
    steps = [(i / 6, j / 6) for i in range(7) for j in range(7 - i)]
    shares = np.array([(u, v, 1 - u - v) for u, v in steps])
    grid = np.einsum("sk,tkx->tsx", shares, p).reshape(-1, 3)
    _, k = cKDTree(grid).query(at)
    return k // len(shares), shares[k % len(shares)], at - grid[k]


def spread(at, some, count):
    """count of these places, the farthest apart."""
    some = np.asarray(some)
    kept, far = [int(some[0])], np.full(len(some), np.inf)
    for _ in range(min(count, len(some)) - 1):
        far = np.minimum(far, ((at[some] - at[kept[-1]]) ** 2).sum(1))
        kept.append(int(some[int(far.argmax())]))
    return kept


def plant(folder, areas, path, clothes, body, cards=CARDS, meshes=MESHES, places_=ATLAS, under=UNDER, names=None, licence="CC0"):
    """Plants the strips of hair (ClientPlugin/BeardCards.cs reads them) on the kit's template: roots spread evenly over each
    style's area, longest at the chin, short on the cheeks, the moustache combed out to the sides."""
    pos, uv, parts = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())[:3]
    with gzip.open(os.path.join(folder, "Shapes.ccs"), "rb") as fh:
        source = np.frombuffer(fh.read(16 + 4 * len(pos))[16:], "<i4")
    tris = np.concatenate([np.asarray(i).reshape(-1, 3) for n, i in parts if n == "CC_Head_Skin"])
    p, q = pos[tris], uv[tris]
    size = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) / 2
    find = lambda x, y: p.reshape(-1, 3)[np.argmin(((q.reshape(-1, 2) * SIZE - (x, y)) ** 2).sum(1))]
    eye, chin = find(1717, 1136), find(2020, 1060)
    h = eye[1] - chin[1]
    rng = np.random.default_rng(5)
    centre = np.array([0, chin[1] + 0.5 * h, eye[2] + 0.75 * h])
    out = bytearray(b"CCBD" + struct.pack("<i3f4fi", 2, *centre, *places_["strips"], len(cards)))
    names = names or {i: name for i, name, _ in BEARDS}
    for style, count in cards.items():
        area = areas[under.get(style, names[style])]
        n = 60000                                           # many places, thinned to the count, the farthest apart kept
        t = rng.choice(len(tris), n, p=size / size.sum())
        a, b = np.sqrt(rng.random(n)), rng.random(n)
        bary = np.stack([1 - a, a * (1 - b), a * b], 1)
        at, tex = (bary[:, :, None] * p[t]).sum(1), (bary[:, :, None] * q[t]).sum(1) * SIZE
        inside = np.nonzero(area[np.clip(tex[:, 1].astype(int), 0, SIZE - 1), np.clip(tex[:, 0].astype(int), 0, SIZE - 1)] > 0.55)[0]
        ear = ((at[inside, 1] - chin[1]) / h > 0.60) & ((eye[2] - at[inside, 2]) / h < -0.60)
        inside = inside[~ear]
        if len(inside) < count:
            raise SystemExit("error: %s has room for only %d strips" % (names[style], len(inside)))
        kept, far = [inside[0]], np.full(len(inside), np.inf)
        for _ in range(count - 1):
            far = np.minimum(far, ((at[inside] - at[kept[-1]]) ** 2).sum(1))
            kept.append(inside[int(far.argmax())])
        # beneath them, short ones flat on the skin, so none of it shows
        under_ = [int(k) for k in rng.permutation(inside)[:4 * count]]
        under_ = spread(at, under_, int(1.7 * count))
        out += struct.pack("<ii", style, count + len(under_))
        for n_, k in enumerate(kept + under_):
            flat = n_ >= count
            side, up, front = at[k, 0] / h, (at[k, 1] - chin[1]) / h, (eye[2] - at[k, 2]) / h
            wide = abs(side)
            middle = np.clip((0.34 - wide) / 0.16, 0, 1)      # 1 on the chin, 0 on the jaw's sides
            if style != 5 and front > -0.25 and wide < 0.36 and up > 0.40 - 0.35 * wide:          # the moustache
                length, stand = 0.014 + 0.018 * min(wide / 0.28, 1), 0.22
                hang = (np.sign(side) * (0.25 + 1.3 * wide), -0.9, 0.9 * wide)
            else:
                low = np.clip((0.34 - up) / 0.30, 0, 1)
                length = 0.012 + (0.030 + 0.050 * middle - 0.012) * low ** 1.5
                stand = 0.30 + 0.25 * low
                hang = (0.10 * np.sign(side) * (1 - middle), -1.0, 0.12 * (1 - low) - (0.12 + 0.22 * middle) * low)
            if style in meshes:                             # only fills the skin beneath the mesh
                length = min(length, 0.016)
            if flat:
                length, stand = 0.010, 0.10
                hang = (0.25 * side, -1.0, 0.0)
            out += struct.pack("<iiii", *source[tris[t[k]]], int(rng.integers(4)))
            out += struct.pack("<ff", bary[k, 0], bary[k, 1])
            out += struct.pack("<ffff", length * rng.uniform(0.75, 1.1), rng.uniform(0.006, 0.0095), stand * rng.uniform(0.7, 1.4), rng.normal(0, 0.12 if flat else 0.45))
            out += struct.pack("<fffi", *(np.array(hang) + rng.normal(0, 0.10, 3)), flat)
    out += struct.pack("<i", len(meshes))
    for style, items in meshes.items():
        rows, faces, seen = [], [], {}
        for name in items:
            at, tri, tex = fitted(clothes, name, body, licence)
            left, top, wide, high = places_[name]
            t, share, away = bind(at, p)
            for f in tri:
                for v, u in f:
                    key = (name, v, u)
                    if key not in seen:
                        seen[key] = len(rows)
                        n = (at[v] - centre) / np.linalg.norm(at[v] - centre)
                        x, y = np.clip(tex[u], 0.002, 0.998)
                        rows.append((*source[tris[t[v]]], *share[v][:2], *away[v], *n, left + wide * x, top + high * y))
                    faces.append(seen[key])
        print("  %s: %d vertices, %d triangles, at most %.0f mm off the skin" % (names[style], len(rows), len(faces) // 3, 1000 * max(np.linalg.norm(r[5:8]) for r in rows)))
        out += struct.pack("<iii", style, len(rows), len(faces))
        for r in rows:
            out += struct.pack("<iii10f", *(int(x) for x in r[:3]), *r[3:])
        out += np.array(faces, "<i4").tobytes()
    with open(path, "wb") as fh:
        fh.write(out)


def brow_masks(model, at):
    """The brows' meshes drawn on the skin beneath them: id to a picture of how much of each pixel is hair."""
    from scipy.spatial import cKDTree
    pos, uv, parts = kit.read_model(model, tempfile.mkdtemp())[:3]
    out = {}
    area = np.isfinite(at[..., 0]) & (np.abs(np.arange(SIZE)[None, :] - (EYE[0] - 60)) < 110) & (np.abs(np.arange(SIZE)[:, None] - MIDDLE) < 260)
    y, x = np.nonzero(area)
    skin = at[area]
    tree = cKDTree(skin)
    steps = np.array([(i / 40, j / 40) for i in range(41) for j in range(41 - i)])
    shares = np.column_stack([steps, 1 - steps.sum(1)])
    for i, name, _ in BROWS:
        tri = np.concatenate([np.asarray(t).reshape(-1, 3) for n, t in parts if n == "CC_Brows_" + camel(name)])
        alpha = np.asarray(Image.open(picture_of(BROW_ASSETS[0], name)).convert("RGBA"), np.float32)[..., 3] / 255
        alpha = gaussian_filter(alpha, 1.5)
        spots = np.einsum("sk,tkx->tsx", shares, pos[tri]).reshape(-1, 3)
        tex = np.einsum("sk,tkx->tsx", shares, uv[tri]).reshape(-1, 2) % 1
        value = alpha[(tex[:, 1] * (alpha.shape[0] - 1)).astype(int), (tex[:, 0] * (alpha.shape[1] - 1)).astype(int)]
        _, near = tree.query(spots)                         # each place of the brow falls on the skin right beneath it
        n = np.bincount(near, minlength=len(skin)).astype(np.float32)
        im, seen = np.zeros((2, SIZE, SIZE), np.float32)
        im[y, x], seen[y, x] = np.bincount(near, value, len(skin)), n
        im = gaussian_filter(im, 1.3) / np.maximum(gaussian_filter(seen, 1.3), 0.3 * np.median(n[n > 0]))
        out[i] = np.clip((im / max(np.percentile(im[im > 0.08], 97), 0.05) - 0.22) / 0.4, 0, 1)      # without the haze round it
    return out


def brow_places(tris, p, q, brows, rng, n=60000):
    """Many places on the skin round the brows: triangle, corner shares, place, pixel."""
    some = np.nonzero((np.abs(q[:, :, 0].mean(1) * SIZE - (EYE[0] - 60)) < 130) & (np.abs(q[:, :, 1].mean(1) * SIZE - MIDDLE) < 280))[0]
    size = np.linalg.norm(np.cross(p[some, 1] - p[some, 0], p[some, 2] - p[some, 0]), axis=1)
    t = some[rng.choice(len(some), n, p=size / size.sum())]
    a, b = np.sqrt(rng.random(n)), rng.random(n)
    bary = np.stack([1 - a, a * (1 - b), a * b], 1)
    return t, bary, (bary[:, :, None] * p[t]).sum(1), (bary[:, :, None] * q[t]).sum(1) * SIZE


def undercoat(folder, region, at, path, brows):
    """Plants the short hair on the scalp (ClientPlugin/BeardCards.cs reads it): combed back from the forehead and down at the
    back, close to the skin; towards the hairline shorter, finer and sparser. region is the hair's area on the skin's picture, at
    where its pixels are, the neck's included. brows are the pairs of brows on it: id to picture (see brow_masks)."""
    from scipy.spatial import cKDTree
    pos, uv, parts = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())[:3]
    with gzip.open(os.path.join(folder, "Shapes.ccs"), "rb") as fh:
        source = np.frombuffer(fh.read(16 + 4 * len(pos))[16:], "<i4")
    tris = np.concatenate([np.asarray(i).reshape(-1, 3) for n, i in parts if n in ("CC_Head_Skin", "CC_Body_Neck")])
    p, q = pos[tris], uv[tris]
    size = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) / 2
    known = np.isfinite(at[..., 0])
    scalp_ = at[known & (region > 0.5)]
    haired = cKDTree(scalp_[::5])

    def nape(places_):                                      # how full the hair is below the picture's, down to a point on the neck
        reach = 0.024 * np.clip(1 - (places_[:, 0] / 0.045) ** 2, 1e-6, 1)
        behind = places_[:, 2] > (scalp_[:, 2].min() + 2 * scalp_[:, 2].max()) / 3
        low_ = places_[:, 1] < np.percentile(scalp_[:, 1], 12)
        return np.where(behind & low_, np.clip(1 - haired.query(places_)[0] / reach, 0, 1), 0)

    skin = at[known & (region < 0.3)][::7]                  # skin without hair; the picture's seams don't count as a hairline
    bare = cKDTree(skin[nape(skin) <= 0])
    is_ear = lambda x, y: (np.abs(x - 1746) < 68) & (np.abs(np.abs(y - MIDDLE) - 308) < 58)
    y, x = np.nonzero(known)
    ears = at[known][is_ear(x, y)][::5]
    lobe = ears[:, 1].min(), ears[:, 1].max()
    low, high = scalp_.min(0), scalp_.max(0)
    centre = (low + high) / 2
    rng = np.random.default_rng(9)
    n = 90000                                               # many places, thinned to the count, the farthest apart kept
    t = rng.choice(len(tris), n, p=size / size.sum())
    a, b = np.sqrt(rng.random(n)), rng.random(n)
    bary = np.stack([1 - a, a * (1 - b), a * b], 1)
    spot, tex = (bary[:, :, None] * p[t]).sum(1), (bary[:, :, None] * q[t]).sum(1) * SIZE
    t_all, bary_all, spot_all, tex_all = brow_places(tris, p, q, brows, rng)
    inside = region[np.clip(tex[:, 1].astype(int), 0, SIZE - 1), np.clip(tex[:, 0].astype(int), 0, SIZE - 1)] > 0.5
    below = nape(spot)
    inside |= below > 0
    beyond = np.where(inside, 0, haired.query(spot)[0])     # fine hairs past the hairline: those at a style's edge show (HairCover.cs)
    aside = cKDTree(ears).query(spot)[0]
    ear = is_ear(tex[:, 0], tex[:, 1]) | ((beyond > 0) & ((aside < 0.018) | (spot[:, 1] < lobe[0]))) | ((aside < 0.014) & (spot[:, 1] < lobe[0] + 0.55 * (lobe[1] - lobe[0])))
    good = (inside | (beyond < STRAY)) & ~ear
    t, bary, spot, beyond = t[good], bary[good], spot[good], beyond[good]
    edge = np.where(beyond > 0, 0, np.clip(bare.query(spot)[0] / HAIRLINE, 0, 1))     # 0 at the hairline, 1 where the hair is full
    kept, far = [0], np.full(len(spot), np.inf)
    for _ in range(UNDERCOAT - 1):
        far = np.minimum(far, ((spot - spot[kept[-1]]) ** 2).sum(1))
        kept.append(int((far * np.where(beyond > 0, 2.6, 1.6 - 0.6 * edge)).argmax()))
    out = bytearray(b"CCBD" + struct.pack("<i3f4fi", 2, *centre, 0, 0, 1, 1, 1 + len(brows)) + struct.pack("<ii", 1, len(kept)))
    for k in kept:
        full = edge[k]
        back = (spot[k, 2] - low[2]) / (high[2] - low[2])   # 0 at the forehead, 1 at the back of the head
        down = (high[1] - spot[k, 1]) / (high[1] - low[1])
        fall = np.clip(1.5 * back - 0.45 + 0.5 * down, 0.05, 1)
        hang = np.array([0.0, -fall, 1.05 - fall]) + rng.normal(0, 0.09, 3)
        tile = 3 if beyond[k] > 0 else (2 if rng.random() > 1.5 * full else int(rng.integers(2)))
        out += struct.pack("<iiii", *source[tris[t[k]]], tile) + struct.pack("<ff", bary[k, 0], bary[k, 1])
        out += struct.pack("<ffff", (0.010 if beyond[k] > 0 else 0.009 + 0.009 * full) * rng.uniform(0.8, 1.2), (0.006 if beyond[k] > 0 else 0.008 + 0.003 * full) * rng.uniform(0.85, 1.15),
                           0.08 * rng.uniform(0.6, 1.4), rng.normal(0, 0.12))
        out += struct.pack("<fffi", *hang, 1)
    for i, mask in brows.items():
        px = mask[np.clip(tex_all[:, 1].astype(int), 0, SIZE - 1), np.clip(tex_all[:, 0].astype(int), 0, SIZE - 1)]
        near = np.nonzero(px > 0.6)[0]
        rows = spread(spot_all, near, int(np.clip(BROW_HAIRS * len(near) / 4000, 160, BROW_HAIRS)))
        print("  brows %d: %d places, %d strips" % (i, len(near), len(rows)))
        ends = np.abs(spot_all[near][:, 0])
        inner, outer = ends.min(), ends.max()
        out += struct.pack("<ii", 100 + i, len(rows))
        for k in rows:
            x = spot_all[k, 0]
            along = (abs(x) - inner) / max(outer - inner, 1e-6)              # 0 at the nose, 1 at the temple
            hang = np.array([np.sign(x) * (0.45 + 0.9 * along), 0.75 - 1.15 * along, 0.55 * along]) + rng.normal(0, 0.10, 3)
            out += struct.pack("<iiii", *source[tris[t_all[k]]], 2 + int(rng.integers(2))) + struct.pack("<ff", bary_all[k, 0], bary_all[k, 1])
            out += struct.pack("<ffff", rng.uniform(0.0, 0.002), rng.uniform(0.0013, 0.0019), 0.10, rng.normal(0, 0.10)) + struct.pack("<fffi", *hang, 1)
    out += struct.pack("<i", 0)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(out)
    print("  undercoat: %d strips" % len(kept))


def atlas(clothes, places_=ATLAS, width=2048):
    """One picture for all facial hair with volume, and which pixels are hair: places_ says where each is."""
    height = width // 2
    light, mask = Image.new("L", (width, height), 128), Image.new("L", (width, height), 0)
    for name, (left, top, wide, high) in places_.items():
        size, at = (int(width * wide), int(height * high)), (int(width * left), int(height * top))
        if name == "strips":
            a, b = strips((95, 95, 80, 80))
        else:
            path = picture_of(clothes, name)
            a = detail(path, size[0], 0.36)
            b = Image.open(path).convert("RGBA").resize(size, Image.LANCZOS).split()[3]
        light.paste(a.resize(size, Image.LANCZOS), at)
        mask.paste(b.resize(size, Image.LANCZOS), at)
    return light, mask


def strips(hairs=(75, 75, 75, 75), thick=(1, 1, 1, 1), late=(0, 0, 0, 0)):
    """The strips' picture: four tufts side by side, roots at the top; its light and dark, and which pixels are hair. hairs is
    how many each tuft has, late how far down it those at its sides start, finely, which
    makes it a pointed wisp."""
    rng = np.random.default_rng(3)
    big, tile = 2, 256 * 2
    light, mask = Image.new("L", (4 * tile, 512 * big), 128), Image.new("L", (4 * tile, 512 * big), 0)
    draw, cut = ImageDraw.Draw(light), ImageDraw.Draw(mask)
    for i in range(4):
        for _ in range(hairs[i]):
            x, bend, curl = rng.uniform(0.10, 0.90), rng.normal(0, 0.10), rng.uniform(0, 6.3)
            end, shade = rng.uniform(0.55, 0.99), int(np.clip(rng.normal(128, 34), 50, 215))
            last, start = None, late[i] * min(1, abs(x - 0.5) * 2.2) * rng.uniform(0.6, 1.1) if late[i] else 0
            for t in np.linspace(start, max(end, start + 0.2), 28):
                c = np.clip(x + (0.5 - x) * 0.25 * t + bend * t * t + 0.012 * np.sin(curl + 9 * t), 0.03, 0.97)
                here = ((i + c) * tile, t * 512 * big)
                if last:
                    full = min(1, 0.35 + (t - start) * 3) if late[i] else 1
                    w = max(3, int(round(big * thick[i] * full * (6.5 - 3.6 * t / end))))
                    draw.line([last, here], fill=shade, width=w)
                    cut.line([last, here], fill=255, width=w)
                last = here
    return light, mask


def camel(name):
    return "".join(p[:1].upper() + p[1:] for p in name.split("_"))


def picture_of(folder, name):
    """The colour picture an asset's material names (or its only picture)."""
    d = os.path.join(folder, name)
    for f in sorted(os.listdir(d)):
        if f.endswith(".mhmat"):
            for line in open(os.path.join(d, f), encoding="utf-8", errors="replace"):
                w = line.split(None, 1)
                if len(w) == 2 and w[0] == "diffuseTexture" and os.path.exists(os.path.join(d, w[1].strip())):
                    return os.path.join(d, w[1].strip())
    pics = [f for f in os.listdir(d) if f.endswith(".png")]
    if len(pics) != 1:
        raise SystemExit("error: can't tell which picture %s uses" % d)
    return os.path.join(d, pics[0])


def cover(path):
    """Which pixels of a hairstyle's picture are hair, small: for how it lies over the scalp (ClientPlugin/HairCover.cs)."""
    return Image.open(path).convert("RGBA").split()[3].resize((512, 512), Image.LANCZOS)


def detail(path, size, strength, used=None):
    im = Image.open(path).convert("RGBA")
    px = np.asarray(im.resize((size, size), Image.LANCZOS), dtype=np.float32) / 255
    light, alpha = px[..., :3] @ (0.3, 0.59, 0.11), px[..., 3]
    solid = alpha > 0.35
    if used is not None and (solid & used).any():           # what else is in the picture says nothing about the hair
        solid &= used
    if solid.any():
        near = distance_transform_edt(~solid, return_distances=False, return_indices=True)
        light = light[tuple(near)]                          # no dark rim where the picture fades out
    mean = max(light[solid].mean() if solid.any() else light.mean(), 1e-3)
    spread = np.log(np.maximum(light / mean, 0.02))
    spread *= strength / max(spread[solid].std(), 1e-3) if solid.any() else 1  # dark and light hair alike
    grey = np.exp(np.clip(spread, -2.5, 0.69))
    grey /= grey[solid].mean() if solid.any() else grey.mean()
    return Image.fromarray(np.round(np.clip(grey / 2, 0, 1) * 255).astype(np.uint8), "L")


def scalp_region(skin):
    """Where the skins have hair stubble, soft at the edge: the large dark area of a skin whose stubble is black."""
    light = np.asarray(skin, np.float32) @ (0.3, 0.59, 0.11)
    dark = gaussian_filter(light, 6) < 0.62 * np.median(light[FOREHEAD])
    dark[:, :1250] = False                                  # the head only
    parts, _ = label(binary_closing(dark, iterations=6))
    sizes = np.bincount(parts.ravel())
    sizes[0] = 0
    return gaussian_filter(binary_dilation(parts == sizes.argmax(), iterations=16).astype(np.float32), 8)


def scalp(skin, region):
    """How much of each pixel is stubble: how far it is from the bare forehead towards black."""
    light = gaussian_filter(np.asarray(skin, np.float32) @ (0.3, 0.59, 0.11), 0.7)
    bare = np.median(light[FOREHEAD])
    amount = np.clip((1 - light / bare - 0.05) / 0.95, 0, 1) * region
    return Image.fromarray(np.round(amount * 255).astype(np.uint8), "L")


def masks(mpfb):
    y, x = np.mgrid[0:SIZE, 0:SIZE].astype(np.float32)
    up, side = EYE[0] - x, np.abs(y - MIDDLE)               # up: above the lid gap; side: from the face's middle
    out_ = side - EYE[1]                                    # beyond the eye's middle, towards the temple
    base = lambda n: np.asarray(Image.open(os.path.join(mpfb, "mpfb_%s.jpg" % n)).convert("L").resize((SIZE, SIZE)), np.float32) / 255
    face = (x > 1500) & (side < 330)
    made = {"lips": base("lips") * face, "nails": np.maximum(base("fingernails"), base("toenails"))}
    lid = np.exp(-(((up - 14 - 0.12 * out_) / 17) ** 2 + ((out_ - 5) / 34) ** 2) ** 1.4)
    made["shadow"] = lid * face * np.clip((up + 6) / 8, 0, 1)
    curve = 9 - 0.011 * (out_ + 2) ** 2                     # the lids' edge: an arc over the gap
    line = np.exp(-((up - np.maximum(curve, 0)) / 3.2) ** 2) + 0.6 * np.exp(-((up + np.maximum(0.7 * curve, 0)) / 2.4) ** 2)
    made["liner"] = np.clip(line * np.clip((36 - np.abs(out_ - 2)) / 8, 0, 1), 0, 1) * face
    cheek = np.exp(-(((up + 82 - 0.35 * (side - 125)) / 30) ** 2 + ((side - 128) / 48) ** 2))
    made["blush"] = cheek * face
    rng = np.random.default_rng(7)
    spots = np.zeros((SIZE, SIZE), np.float32)
    n = 1500
    px, py = rng.normal(EYE[0] + 62, 38, n), MIDDLE + rng.normal(0, 92, n)
    for cx, cy, r, a in zip(px, py, rng.uniform(1.2, 2.8, n), rng.uniform(0.12, 0.6, n)):
        i, j = int(cy), int(cx)
        s = np.s_[max(i - 6, 0):i + 7, max(j - 6, 0):j + 7]
        spots[s] = np.maximum(spots[s], a * np.exp(-(((x[s] - cx) ** 2 + (y[s] - cy) ** 2) / r ** 2)))
    lips = gaussian_filter(made["lips"], 5) > 0.02
    gap = (np.abs(up) < 22) & (np.abs(out_) < 38)
    made["freckles"] = spots * face * ~lips * ~gap
    return {k: Image.fromarray(np.round(np.clip(v, 0, 1) * 255).astype(np.uint8), "L") for k, v in made.items()}


def main(base, assets, mpfb, out, clothes=None):
    with open(os.path.join(base, "layers.json"), encoding="utf-8") as fh:
        materials = set(json.load(fh)["materials"])
    sex = "male" if any(f.endswith("_male.png") for f in os.listdir(os.path.join(base, "skins"))) else "female"
    lines = ['<?xml version="1.0" encoding="utf-8"?>', "<Look Base=\"%s\">" % sex.capitalize()]

    def save(im, *path):
        rel = os.path.join(*path)
        os.makedirs(os.path.dirname(os.path.join(out, rel)), exist_ok=True)
        im.save(os.path.join(out, rel), optimize=True)
        return rel

    def add(tag, **a):
        lines.append("\t<%s %s />" % (tag, " ".join("%s=%s" % (k, quoteattr(str(v))) for k, v in a.items())))

    for control, table, prefix, folder, size, strength in (("hair", HAIR, "CC_Hair_", "hair", 2048, 0.36),
                                                          ("brows", BROWS, "CC_Brows_", "eyebrows", 512, 0.25),
                                                          ("lashes", LASHES, "CC_Lashes_", "eyelashes", 0, 0)):
        for i, name, label in table:
            material = prefix + camel(name)
            if material not in materials:
                raise SystemExit("error: the model has no material " + material)
            a = {"Control": control, "Id": i, "Label": label, "Material": material}
            if size:
                a["Picture"] = save(detail(picture_of(os.path.join(assets, folder), name), size, strength), folder.capitalize(), name + ".png")
            if name in ROUND:
                a["Round"] = 1
            if control == "hair":
                a["Cover"] = save(cover(picture_of(os.path.join(assets, folder), name)), "Hair", name + "_cover.png")
            if control == "hair" and i in RETIRED.get(sex, ()):
                a["Retired"] = 1
            if control == "hair" and i in COVERED:
                a["Undercoat"] = 1
            add("Choice", **a)
    for i, hang in HANGS.items():
        add("Hang", Hair=i, **(dict(zip(("Strands", "Links", "Top", "Loose"), hang)) if hang else {"Strands": 0}))
    for i, name, label in EYES:
        im = Image.open(os.path.join(assets, "eyes", "materials", name + "_eye.png")).convert("RGB")
        add("Choice", Control="eyes", Id=i, Label=label, Material="CC_Head_Eyes", Picture=save(im, "Eyes", name + ".png"))
    for m in sorted(materials):
        if m.startswith("CC_Body_") or m == "CC_Head_Skin":
            add("SkinMaterial", Name=m)
    region = scalp_region(Image.open(os.path.join(base, "skins", "young_african_%s.png" % sex)).convert("RGB"))
    for f in sorted(os.listdir(os.path.join(base, "skins"))):
        age, ancestry, _ = f.split("_")
        im = Image.open(os.path.join(base, "skins", f)).convert("RGB")
        if im.size != (SIZE, SIZE):
            raise SystemExit("error: %s is %d x %d" % ((f,) + im.size))
        add("Skin", Ancestry=ancestry, Age=AGES[age], Picture=save(im, "Skins", f), Scalp=save(scalp(im, region), "Scalps", f),
            Bare="%02X%02X%02X" % tuple(np.median(np.asarray(im)[FOREHEAD].reshape(-1, 3), axis=0).astype(int)))
    if not os.path.exists(os.path.join(out, "Shapes.ccs")):
        raise SystemExit("error: run tools/kit.py into %s first: hair grows on its template" % out)
    BROW_ASSETS[0] = os.path.join(assets, "eyebrows")
    pairs = brow_masks(os.path.join(base, "model.mwm"), places(os.path.join(base, "model.mwm")))
    for i, mask in pairs.items():
        file = save(Image.fromarray(np.round(mask * 235).astype(np.uint8), "L"), "Eyebrows", "skin%02d.png" % i)
        k = next(k for k, x in enumerate(lines) if 'Control="brows" Id="%d"' % i in x)
        lines[k] = lines[k].replace(" />", " OnSkin=%s />" % quoteattr(file))
    undercoat(out, region, places(os.path.join(base, "model.mwm"), ("CC_Head_Skin", "CC_Body_Neck")), os.path.join(out, "Undercoat", "cards.bin"), pairs)
    light, mask = strips((95, 95, 60, 38), (0.8, 0.8, 0.9, 1.1), (0, 0, 0.4, 0.65))
    add("Undercoat", File=os.path.join("Undercoat", "cards.bin"), Picture=save(light, "Undercoat", "strips.png"), Mask=save(mask, "Undercoat", "strips_mask.png"))
    made = masks(mpfb)
    for name, im in made.items():
        add("Mask", Name=name, Picture=save(im, "Masks", name + ".png"))
    if sex == "male":
        drawn, areas = beards(places(os.path.join(base, "model.mwm")), np.asarray(made["lips"], np.float32) / 255)
        for i, name, label in BEARDS:
            add("Choice", Control="beard", Id=i, Label=label, Picture=save(drawn[UNDER.get(i, name)], "Beards", UNDER.get(i, name) + ".png"))
        plant(out, areas, os.path.join(out, "Beards", "cards.bin"), clothes, np.load(os.path.join(base, "body.npz"))["co"])
        light, mask = atlas(clothes)
        add("BeardCards", File=os.path.join("Beards", "cards.bin"), Picture=save(light, "Beards", "strips.png"), Mask=save(mask, "Beards", "strips_mask.png"))
    lines.append("</Look>")
    with open(os.path.join(out, "Look.xml"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    print("wrote %s: %d entries, %.0f MB" % (out, len(lines) - 3, sum(
        os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(out) for f in fs) / 1e6))


if __name__ == "__main__":
    if len(sys.argv) not in (5, 6):
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

r"""Makes clothes from MakeHuman community items for a mod: a file per piece and kit, and their textures.

usage: python -I tools/clothes.py KITS MOD CLOTHES[;CLOTHES...] Female=BASE_SAMPLE Male=BASE_SAMPLE [--extras] [--only ID,...] [--no-textures]
       [--fabrics FOLDER]

KITS holds the kits (tools/kit.py, and tools/cage.py's Cage.ccs in each), CLOTHES the folders with one per item, each BASE_SAMPLE a kit's
base sample (scene.npz, helpers.npy). Into MOD go CharacterCreator\Clothes\Clothes.xml with KIT\ID.ccw beside it, and
Textures\CharacterCreator\Clothes. The items are those of tools/clothes_items.py; each must say in its own file that it is CC0,
or say nothing there and have its page named in the list (page). With --extras they are the CC BY ones of tools/extras_clothes.py, for
the Extras mod (built first by tools/extras.py), whose CREDITS.txt gets a line for each.

FOLDER holds photographs of cloth (tools/clothes_weave.py); without it the threads are made from numbers.

The plugin colours pieces from what is in CharacterCreator\Clothes\Colours: a picture of each texture (NAME.jpg) and of its zones (NAME.png, a zone a
channel: how much of each place takes that zone's colour; see tools/clothes_zones.py). Clothes.xml names the zones each piece shows, with their
channel and their colour in the picture.

An item's own ties (.mhclo) say which points of the body, or of the cage round it, each of its points follows, so it goes along with every
slider; its bone weights come from the skin nearest to it. ClientPlugin/Cloth.cs reads a piece:
  "CCWR", int32 version, int32 points, ties, corners, indices, bones; bones x string; per point: 3 float32 place on the base body, ties x uint16
  (MakeHuman's number), ties x float32 share, 4 x byte bone, 4 x float32 weight; per corner: int32 point, 3 float32 normal,
  3 float32 tangent, 3 float32 binormal, 2 float32 uv; indices x int32 (corners, wound as the game's)
"""
import argparse
import gzip
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from xml.etree import ElementTree

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import binary_dilation, gaussian_filter
from scipy.sparse import coo_matrix, diags
from scipy.sparse.csgraph import connected_components
from scipy.spatial import cKDTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cage  # noqa: E402
import extras  # noqa: E402
import extras_clothes  # noqa: E402
import kit  # noqa: E402
import look  # noqa: E402
import textures  # noqa: E402
import clothes_cut  # noqa: E402
import clothes_weave  # noqa: E402
from clothes_items import CLOTHES  # noqa: E402
from clothes_zones import ALL, MARKS, METAL, ZONES  # noqa: E402

VERSION = 1
MAX_FACES = 14000          # triangles; a heavier piece is thinned to this
COARSE = 0.030             # m: longer sides are halved, so a piece can bend round a body
NEAR = 16                  # places on the skin a point takes its bones from
EVENED = 60                # rounds of evening out the bones of loose cloth
LOW = 0.045                # m: trousers whose legs part further than this under the groin are raised there ...
EVEN = 18                  # rounds of evening out what that draws together
SEAM = 0.03                # ... to this far under it
INNER = 0.085              # m from the middle: as far out as that reaches
HANGS = 0.35               # m: ... and down the legs
UPPER = 0.04               # m over the ground: how far up a shoe its sole's levelling reaches
CAP = 0.008                # m between the toes and the tip of a shoe
THIN = 0.006               # m: the least sole
SHINY = 0.6                # how smooth metal parts are
LEAST = 0.002              # of what a piece shows: a zone smaller than this isn't offered for it
SOCK = 0.012               # m under a shoe's opening that its sock ends
LARGEST = 1024             # px; see tools/textures.py
FIELDS = {"normal": "normalmapTexture", "ao": "aomapTexture"}


def folder_of(clothes, name):
    for d in clothes:
        if os.path.exists(os.path.join(d, name, name + ".mhclo")):
            return d
    raise SystemExit("error: no item %s in %s" % (name, ", ".join(clothes)))


def material(folder, name):
    """What the item's material file says: {word: rest of the line}."""
    d = os.path.join(folder, name)
    text = open(os.path.join(d, name + ".mhclo"), encoding="utf-8", errors="replace").read()
    m = re.search(r"^material\s+(\S+)", text, re.M)
    path = os.path.join(d, m[1]) if m else None
    if not path or not os.path.exists(path):
        found = [f for f in os.listdir(d) if f.endswith(".mhmat")]
        if len(found) != 1:
            raise SystemExit("error: can't tell which material %s uses" % name)
        path = os.path.join(d, found[0])
    out = {}
    for line in open(path, encoding="utf-8", errors="replace"):
        w = line.split(None, 1)
        if len(w) == 2 and not w[0].startswith("#"):
            out[w[0]] = w[1].strip()
    return out


class Ground:
    """A kit's base body: all of MakeHuman's points, and the bones its skin goes with."""

    def __init__(self, folder, sample):
        self.folder = folder
        self.points = cage.points(sample)                   # game space
        self.blender = np.c_[-self.points[:, 0], self.points[:, 2], self.points[:, 1]]
        pos, _, parts, _, order, _ = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())
        weights = kit.read_model.weights
        source, _ = cage.skin_used(folder)
        skin = self.points[:cage.BODY]
        middle = skin[(np.abs(skin[:, 0]) < 0.004) & (skin[:, 1] > 0.5)]
        self.groin = middle[:, 1].min()
        self.body = cKDTree(skin)
        self.order = extras.fnv(" ".join(map(str, source)))
        own = np.unique(np.concatenate([np.asarray(i) for n, i in parts if n.startswith("CC_Body_") or n == "CC_Head_Skin"]))
        s, first = np.unique(source[own], return_index=True)
        self.skin = self.points[s]
        self.weights = np.zeros((len(s), len(order)))
        for k in range(4):
            np.add.at(self.weights, (np.arange(len(s)), weights["bone"][own[first]][:, k]), weights["share"][own[first]][:, k])
        self.weights /= self.weights.sum(1)[:, None]
        self.bones = order
        self.tree = cKDTree(self.skin)

    def carried(self, at, faces=None):
        """The bones a place goes with: those of the skin near it, from a wider patch the further off it is. With the faces of a piece that
        hangs round the legs, they are also evened out over its cloth, the more the further it is from the skin."""
        d, near = self.tree.query(at, NEAR)
        reach = 0.5 * d[:, :1] + 0.01
        if (d[:, 0] > 0.03).any():                          # far from the skin, more places are needed for a smooth mix
            d, near = self.tree.query(at, 40 * NEAR)
        share = np.exp(-(d ** 2 - d[:, :1] ** 2) / (2 * reach ** 2))
        share /= share.sum(1)[:, None]
        w = np.zeros((len(at), self.weights.shape[1]))
        for a in range(0, len(at), 1000):
            w[a:a + 1000] = np.einsum("pk,pkb->pb", share[a:a + 1000], self.weights[near[a:a + 1000]])
        if faces is not None:
            e = np.concatenate([faces[:, :2], faces[:, 1:], faces[:, [2, 0]]])
            e = np.unique(np.concatenate([e, e[:, ::-1]]), axis=0)
            links = coo_matrix((np.ones(len(e)), (e[:, 0], e[:, 1])), shape=(len(at), len(at))).tocsr()
            links = diags(1 / np.maximum(np.asarray(links.sum(1)).ravel(), 1)) @ links
            much = 0.5 * np.clip((d[:, 0] - 0.03) / 0.05, 0, 1)[:, None]
            for _ in range(EVENED):
                w = (1 - much) * w + much * (links @ w)
        four = np.argsort(-w, axis=1)[:, :4]
        much = np.take_along_axis(w, four, 1)
        much[much < 0.01] = 0
        return four, much / much.sum(1)[:, None]


def ties_of(clothes, name):
    """Which points an item's points are tied to, and how much, by its .mhclo."""
    rows, reading = [], False
    for line in open(os.path.join(clothes, name, name + ".mhclo"), encoding="utf-8", errors="replace"):
        w = line.split()
        if w and w[0] == "verts":
            reading = True
        elif reading and len(w) == 9:
            rows.append([float(x) for x in w[:6]])
        elif reading and len(w) == 1 and w[0].isdigit():
            rows.append([float(w[0]), 0, 0, 1, 0, 0])
        elif reading and rows and w and not w[0].startswith("#"):
            break
    r = np.array(rows)
    return r[:, :3].astype(int), r[:, 3:]


def piece(item, clothes, ground):
    """The item on the base body: points, their ties, triangles of (point, uv), uvs."""
    own = item["item"] in clothes_cut.CUTS
    if own:
        at, tie, share, faces, uvs = clothes_cut.piece(item["item"], ground.folder, ground)
    else:
        folder = folder_of(clothes, item["item"])
        at, faces, uvs = look.fitted(folder, item["item"], ground.blender, None if item.get("page") else item.get("states", item.get("licence", "CC0")))
        faces = np.array(faces)
    if item.get("part"):
        joined = extras.pieces(faces, len(at))[faces[:, 0, 0]]
        low = joined[np.argmin(at[faces[:, :, 0]][:, :, 1].min(1))]
        faces = faces[(joined == low) == (item["part"] == "bottom")]
    if not own:
        tie, share = ties_of(folder, item["item"])
    if len(tie) < len(at):
        raise SystemExit("error: %s has points tied to nothing" % item["item"])
    before, most = len(faces), item.get("faces", MAX_FACES)
    if before > most * 1.02:
        thin, thin_faces, thin_uvs = extras.thinned(at, faces, uvs, most)
        tri = faces[:, :, 0]
        k, w, _ = look.bind(thin, at[tri])                  # a kept point hangs on what the triangle it lies on hangs on
        tie = tie[tri[k]].reshape(len(thin), 9)
        share = (share[tri[k]] * w[:, :, None]).reshape(len(thin), 9)
        at, faces, uvs = thin, thin_faces, thin_uvs
    slots = item["slots"].split()
    if "Bottoms" in slots and "Boots" not in slots and not item.get("loose"):
        at, tie, share = raised(item, at, tie, share, faces[:, :, 0], ground)
    for _ in range(3):
        at, tie, share, faces, uvs = finer(at, tie, share, faces, uvs)
    places, first, same = np.unique(np.round(at, 5), axis=0, return_index=True, return_inverse=True)     # points at one place are one
    faces = np.stack([same.reshape(-1)[faces[:, :, 0]], faces[:, :, 1]], 2)
    f = faces[:, :, 0]
    faces = faces[(f[:, 0] != f[:, 1]) & (f[:, 1] != f[:, 2]) & (f[:, 0] != f[:, 2])]
    faces = one_way(at[first], faces)
    if "Boots" in slots:
        at[first], faces = short_socks(at[first], faces)
    kept, again = np.unique(faces[:, :, 0], return_inverse=True)
    faces = np.stack([again.reshape(-1, 3), faces[:, :, 1]], 2)
    if "Boots" in slots:
        shoe = at[first[kept]]
        at[first[kept]] = level(capped(shoe, ground))
    return at[first][kept], tie[first][kept], share[first][kept], faces, uvs, before


def raised(item, at, tie, share, tri, ground):
    """Trousers with their crotch far under the groin, as made for another body, get it raised: the cloth between the legs is drawn up, and
    what moved is tied to the skin it has come to."""
    e = np.concatenate([tri[:, :2], tri[:, 1:], tri[:, [2, 0]]])
    a, b = at[e[:, 0]], at[e[:, 1]]
    joins = a[:, 0] * b[:, 0] <= 0
    seam = np.minimum(a[joins, 1], b[joins, 1]).min()
    if ground.groin - seam < LOW:
        return at, tie, share
    goal, top = ground.groin - SEAM, ground.groin + 0.06
    y = at[:, 1]
    lift = np.where(y < seam, (goal - seam) * np.clip((y - seam + HANGS) / HANGS, 0, 1) ** 2, (goal - seam) * np.clip((top - y) / (top - seam), 0, 1))
    side = np.clip((INNER - np.abs(at[:, 0])) / (INNER - 0.01), 0, 1)
    lift = lift * side * side * (3 - 2 * side)
    at = at.copy()
    at[:, 1] += lift
    _, one, same = np.unique(np.round(at - np.c_[0 * lift, lift, 0 * lift], 5), axis=0, return_index=True, return_inverse=True)
    same = same.reshape(-1)
    pairs = np.unique(np.concatenate([same[e], same[e[:, ::-1]]]), axis=0)      # what was drawn together is evened out, or it would fold
    links = coo_matrix((np.ones(len(pairs)), (pairs[:, 0], pairs[:, 1])), shape=(len(one), len(one))).tocsr()
    links = diags(1 / np.maximum(np.asarray(links.sum(1)).ravel(), 1)) @ links
    p = at[one]
    even = 0.6 * (np.clip(lift[one] / 0.02, 0, 1) * np.clip((0.22 - np.abs(p[:, 1] - goal)) / 0.19, 0, 1) ** 2)[:, None]
    for _ in range(EVEN):
        p = p + even * (links @ p - p)
    at = p[same]
    much = np.clip(lift / 0.03, 0, 1)[:, None]
    d, near = ground.body.query(at, 4)
    w = np.exp(-(d ** 2 - d[:, :1] ** 2) / (2 * (0.5 * d[:, :1] + 0.005) ** 2))
    w /= w.sum(1)[:, None]
    print("  %-22s crotch raised %.0f mm" % (item["id"], 1000 * (goal - seam)), flush=True)
    return at, np.concatenate([tie, near], 1), np.concatenate([share * (1 - much), w * much], 1)


def capped(at, ground):
    """Shoes shorter than the foot, as made for one on a high heel, are drawn out in front to go round the toes."""
    at = at.copy()
    body = ground.points[:cage.BODY]
    for sign in (1, -1):
        foot = body[(body[:, 0] * sign > 0) & (body[:, 1] < 0.12), 2]
        mine = (at[:, 0] * sign > 0) & (at[:, 1] < 0.12)
        start = foot.max() - 0.45 * np.ptp(foot)            # the toes point to -z
        front = at[mine, 2].min()
        grow = (start - foot.min() + CAP) / (start - front)
        if grow > 1:
            at[mine, 2] = np.where(at[mine, 2] < start, start - (start - at[mine, 2]) * grow, at[mine, 2])
    return at


def level(at):
    """Shoes with their soles flat on the ground: the heel's underside is brought to the height of the ball's, or both under the foot."""
    at = at.copy()
    for foot in (at[:, 0] > 0, at[:, 0] < 0):
        low = foot & (at[:, 1] < UPPER)
        z = at[low, 2]
        back, long_ = z.max(), z.max() - z.min()            # the toes point to -z
        along = (back - at[:, 2]) / long_
        parts = np.array([[-0.01, 0.05], [0.05, 0.1], [0.1, 0.15], [0.15, 0.22], [0.55, 0.8]])      # across the heel, and the ball
        parts_y = [at[low & (along >= p) & (along < q), 1] for p, q in parts]
        ground = min([np.percentile(y, 3) for y in parts_y] + [-THIN])
        under = np.array([max(y.min(), ground) for y in parts_y])
        bottom = np.interp(along, parts.mean(1), under)     # all of the way there, less of it higher up; always under UPPER
        tilt = np.interp(along, parts.mean(1), ground - under)
        at[low, 1] += (tilt * np.clip((UPPER - at[:, 1]) / np.maximum(UPPER - bottom, 1e-9), 0, 1))[low]
        at[low, 1] = np.maximum(at[low, 1], ground)
    return at


def short_socks(at, faces):
    """Socks that end just under the opening of their shoe: it is stiff and can't give way to them, and nobody sees the rest. Gives back
    the points and the faces that are left."""
    at = at.copy()
    joined = extras.pieces(faces, len(at))
    keep = np.ones(len(faces), bool)
    tri = faces[:, :, 0]
    for side in (1, -1):
        mine = at[tri].mean(1)[:, 0] * side > 0
        parts = np.unique(joined[tri[mine, 0]])
        low = {p: at[tri[mine & (joined[tri[:, 0]] == p)]][:, :, 1].min() for p in parts}
        shoe = min(low, key=low.get)
        of_shoe = mine & (joined[tri[:, 0]] == shoe)
        t = tri[of_shoe]
        e, times = np.unique(np.sort(np.concatenate([t[:, :2], t[:, 1:], t[:, [2, 0]]]), 1), axis=0, return_counts=True)
        rim = at[np.unique(e[times == 1])]
        if len(rim) < 3:
            continue
        middle = rim.mean(0)
        way = np.arctan2(rim[:, 0] - middle[0], rim[:, 2] - middle[2])
        order = np.argsort(way)
        others = mine & np.isin(joined[tri[:, 0]], [q for q in parts if at[joined == q, 1].max() > rim[:, 1].max() + 0.03])      # not laces or buckles
        if not others.any() or (others & of_shoe).any():
            continue
        sock = np.unique(tri[others])
        end = np.interp(np.arctan2(at[sock, 0] - middle[0], at[sock, 2] - middle[2]), way[order], rim[order, 1], period=2 * np.pi) - SOCK
        deep = np.zeros(len(at))
        deep[sock] = end - at[sock, 1]
        keep[others] = (deep[tri[others]] < 0).any(1)
        t = tri[others & keep]
        to, much = np.zeros((len(at), 3)), np.zeros(len(at))
        for a, b in ((0, 1), (1, 2), (2, 0), (1, 0), (2, 1), (0, 2)):       # up along the edges that cross the end
            i, j = t[:, a], t[:, b]
            cross = (deep[i] > 0) & (deep[j] < 0)
            i, j = i[cross], j[cross]
            np.add.at(to, i, at[i] + (deep[i] / (deep[i] - deep[j]))[:, None] * (at[j] - at[i]))
            np.add.at(much, i, 1)
        at[much > 0] = to[much > 0] / much[much > 0][:, None]
    return at, faces[keep]


def one_way(at, faces):
    """Turns the faces that wind against the rest of the part they are joined to: they would be lit from the wrong side."""
    t = faces[:, :, 0]
    n = len(t)
    a, b = t.reshape(-1), np.roll(t, -1, 1).reshape(-1)
    order = np.lexsort((np.maximum(a, b), np.minimum(a, b)))
    low, high, own, up = np.minimum(a, b)[order], np.maximum(a, b)[order], order // 3, (a < b)[order]
    start = np.flatnonzero(np.r_[True, (low[1:] != low[:-1]) | (high[1:] != high[:-1])])
    two = start[np.diff(np.r_[start, len(low)]) == 2]       # sides of exactly two faces
    i, j, same = own[two], own[two + 1], up[two] != up[two + 1]
    # each face twice, as it is and turned: sides join the ones that go together
    p = np.concatenate([i, i + n])
    q = np.concatenate([np.where(same, j, j + n), np.where(same, j + n, j)])
    _, part = connected_components(coo_matrix((np.ones(len(p)), (p, q)), shape=(2 * n, 2 * n)), directed=False)
    size = np.linalg.norm(np.cross(at[t[:, 1]] - at[t[:, 0]], at[t[:, 2]] - at[t[:, 0]]), axis=1)
    much = np.bincount(part[:n], size, part.max() + 1)
    turn = much[part[:n]] < much[part[n:]]                  # the greater share keeps its way
    faces = faces.copy()
    faces[turn] = faces[turn][:, ::-1]
    return faces


def finer(at, tie, share, faces, uvs):
    """Halves the sides that are longer than COARSE, and with them the triangles on both sides of each."""
    t = faces[:, :, 0]
    long_ = np.linalg.norm(at[t] - at[np.roll(t, -1, 1)], axis=2) > COARSE
    if not long_.any() or len(faces) > MAX_FACES / 2:
        return at, tie, share, faces, uvs
    middle, at, tie, share, uvs = {}, list(at), list(tie), list(share), list(uvs)

    def half(a, b):
        key = (min(a, b), max(a, b))
        if key not in middle:
            (p, u), (q, v) = key
            both = {}
            for i, w in zip(np.r_[tie[p], tie[q]], np.r_[share[p], share[q]]):
                both[int(i)] = both.get(int(i), 0) + w / 2
            middle[key] = (len(at), len(uvs))
            at.append((at[p] + at[q]) / 2)
            tie.append(np.array(list(both)))
            share.append(np.array(list(both.values())))
            uvs.append((uvs[u] + uvs[v]) / 2)
        return middle[key]

    out = []
    for face, cut in zip(faces, long_):
        c = [tuple(int(x) for x in v) for v in face]
        m = [half(c[k], c[(k + 1) % 3]) if cut[k] else None for k in range(3)]
        n = sum(cut)
        if n == 0:
            out.append(c)
        elif n == 3:
            out += [(c[0], m[0], m[2]), (m[0], c[1], m[1]), (m[2], m[1], c[2]), (m[0], m[1], m[2])]
        elif n == 1:
            k = int(np.argmax(cut))
            out += [(c[k], m[k], c[(k + 2) % 3]), (m[k], c[(k + 1) % 3], c[(k + 2) % 3])]
        else:
            k = int(np.argmin(cut))                         # the side that stays whole, from c[k] to the next
            a, b, d, e, f = c[k], c[(k + 1) % 3], c[(k + 2) % 3], m[(k + 1) % 3], m[(k + 2) % 3]
            out += [(a, b, e), (a, e, f), (f, e, d)]
    width = max(len(i) for i in tie)
    pad = lambda rows, kind: np.array([np.r_[r, np.zeros(width - len(r))] for r in rows]).astype(kind)
    return np.array(at), pad(tie, int), pad(share, float), np.array(out), np.array(uvs)


def frames(at, faces, uvs):
    """A normal per point, and a tangent and binormal per corner along its picture's sides."""
    t = at[faces[:, :, 0]]
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0])
    normal = np.zeros_like(at)
    for k in range(3):
        np.add.at(normal, faces[:, k, 0], n)
    normal /= np.maximum(np.linalg.norm(normal, axis=1), 1e-12)[:, None]
    corner, index = np.unique(faces.reshape(-1, 2), axis=0, return_inverse=True)
    index = index.reshape(-1, 3)
    u = uvs[faces[:, :, 1]]
    a, b, du, dv = t[:, 1] - t[:, 0], t[:, 2] - t[:, 0], u[:, 1] - u[:, 0], u[:, 2] - u[:, 0]
    det = du[:, 0] * dv[:, 1] - dv[:, 0] * du[:, 1]
    sign = np.where(det < 0, -1, 1)[:, None]
    along = (a * dv[:, 1:] - b * du[:, 1:]) * sign
    along /= np.maximum(np.linalg.norm(along, axis=1), 1e-12)[:, None]
    down = (b * du[:, :1] - a * dv[:, :1]) * sign
    down /= np.maximum(np.linalg.norm(down, axis=1), 1e-12)[:, None]
    tangent, binormal = np.zeros((len(corner), 3)), np.zeros((len(corner), 3))
    for k in range(3):
        np.add.at(tangent, index[:, k], along)
        np.add.at(binormal, index[:, k], down)
    nc = normal[corner[:, 0]]
    side = np.cross(nc, np.where(np.abs(nc[:, 1:2]) < 0.9, [[0, 1, 0]], [[1, 0, 0]]))
    tangent -= nc * (tangent * nc).sum(1)[:, None]
    lost = np.linalg.norm(tangent, axis=1) < 1e-6
    tangent[lost] = side[lost]
    tangent /= np.maximum(np.linalg.norm(tangent, axis=1), 1e-12)[:, None]
    hand = np.sign((np.cross(nc, tangent) * binormal).sum(1))
    binormal = np.cross(nc, tangent) * np.where(hand == 0, 1, hand)[:, None]
    return corner, index, nc, tangent, binormal


def write(path, item, clothes, ground):
    at, tie, share, faces, uvs, before = piece(item, clothes, ground)
    uvs, same = np.unique(np.round(uvs, 5), axis=0, return_inverse=True)
    faces = np.stack([faces[:, :, 0], same.reshape(-1)[faces[:, :, 1]]], 2)
    corner, index, normal, tangent, binormal = frames(at, faces, uvs)
    bone, much = ground.carried(at, faces[:, :, 0] if item.get("loose") else None)
    used, own = np.unique(bone[much > 0], return_inverse=True)
    small = np.zeros_like(bone)
    small[much > 0] = own
    index = index[:, [0, 2, 1]]                             # the game's faces wind the other way
    blob = bytearray(b"CCWR" + struct.pack("<iiiiii", VERSION, len(at), tie.shape[1], len(corner), index.size, len(used)))
    blob += b"".join(kit.wstr(ground.bones[i]) for i in used)
    rows = np.zeros(len(at), [("at", "<f4", 3), ("tie", "<u2", tie.shape[1]), ("share", "<f4", tie.shape[1]), ("bone", "u1", 4), ("much", "<f4", 4)])
    rows["at"], rows["tie"], rows["share"], rows["bone"], rows["much"] = at, tie, share, small, much
    blob += rows.tobytes()
    rows = np.zeros(len(corner), [("p", "<i4"), ("f", "<f4", 11)])
    rows["p"], rows["f"] = corner[:, 0], np.concatenate([normal, tangent, binormal, uvs[corner[:, 1]]], 1)
    blob += rows.tobytes() + index.reshape(-1).astype("<i4").tobytes()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with gzip.GzipFile(path, "wb", mtime=0) as fh:
        fh.write(bytes(blob))
    print("  %-22s %6d -> %5d triangles, %5d corners, %d bones, y %.3f..%.3f" % (item["id"], before, len(index), len(corner), len(used), at[:, 1].min(), at[:, 1].max()), flush=True)
    sole = max(0.0, -at[:, 1].min()) if "Boots" in item["slots"].split() else 0.0
    p, t = at[faces[:, :, 0]], uvs[faces[:, :, 1]]
    area = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1)
    e, f = t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]
    flat = np.abs(e[:, 0] * f[:, 1] - e[:, 1] * f[:, 0])
    item["across"] = 1000 * float(np.sqrt(np.median(area[flat > 1e-9] / flat[flat > 1e-9])))        # mm the whole picture is wide on the body
    return sole, faces, uvs


def convert(px, dst, srgb):
    """A DDS with all smaller sizes, in the form the game's own have."""
    with tempfile.TemporaryDirectory() as tmp:
        png = os.path.join(tmp, os.path.splitext(os.path.basename(dst))[0] + ".png")
        Image.fromarray(px, "RGBA").save(png)
        fmt = "BC7_UNORM_SRGB" if srgb else "BC7_UNORM"
        upper = os.path.splitext(dst)[0] + ".DDS"               # as texconv names it
        r = subprocess.run([textures.TEXCONV, "-nologo", "-y", "-m", "0", "-sepalpha", "-if", "FANT", "-f", fmt] + (["-srgb"] if srgb else [])
                           + ["-o", os.path.dirname(dst), png], capture_output=True, text=True)
        if r.returncode or not os.path.exists(dst):
            raise SystemExit("error: texconv on %s: %s" % (dst, (r.stdout + r.stderr).strip()))
        os.replace(upper, dst)


def picture(path, size):
    with Image.open(path) as im:
        im = im.convert("RGBA")
        return np.array(Image.merge("RGBA", [c.resize((size, size), Image.LANCZOS) for c in im.split()])) if im.size != (size, size) else np.array(im)


def upside_down(normals):
    """Whether a normal map's green points down the picture; the game's points up. Makers use both, and only the picture tells: the
    slopes of a real surface agree across both directions one way round. Blurred a little, so folds count and not the weave."""
    across, along = (gaussian_filter(normals[..., k].astype(np.float32), 2) for k in (0, 1))
    return (np.gradient(across, axis=0) * np.gradient(along, axis=1)).mean() > 0


def mended(px, mends):
    """Covers lines in a picture with the cloth some way above or below them: (how far down, line's width, its points), all 0..1."""
    size = len(px)
    for down, width, line in mends:
        im = Image.new("L", (size, size))
        ImageDraw.Draw(im).line([(x * size, y * size) for x, y in line], fill=255, width=round(width * size), joint="curve")
        much = gaussian_filter(np.asarray(im, np.float32) / 255, size / 1024)[..., None]
        px = np.round(px * (1 - much) + np.roll(px, -round(down * size), 0) * much).astype(np.uint8)
    return px


def shown(faces, uvs, size):
    im = Image.new("L", (size, size))
    draw = ImageDraw.Draw(im)
    for t in (uvs[faces[:, :, 1]] % 1.0001) * size:
        draw.polygon([tuple(p) for p in t], fill=1)
    return np.asarray(im) > 0


def region(box, size):
    """How much of each pixel is in a region of tools/clothes_zones.py."""
    if box == ALL:
        return np.ones((size, size), np.float32)
    points = box if isinstance(box[0], tuple) else ((box[0], box[1]), (box[2], box[1]), (box[2], box[3]), (box[0], box[3]))
    im = Image.new("L", (size, size))
    ImageDraw.Draw(im).polygon([(x * size, y * size) for x, y in points], fill=255)
    return np.asarray(im, np.float32) / 255


def zones_of(name, px):
    """How much of each pixel belongs to each of a picture's zones, in the order of the table."""
    names, rules = ZONES[name]
    much = {z: np.zeros(px.shape[:2], np.float32) for z in names}
    for box, what in rules:
        inside = region(box, len(px))
        if not isinstance(what, list):
            what = [(what, (0, 0, 0))]
        near = np.stack([1 / (((px[..., :3].astype(np.float32) - c) ** 2).sum(-1) + 4) ** 2 for _, c in what])
        near /= near.sum(0)
        for z, m in much.items():
            m *= 1 - inside
            for k, (own, _) in enumerate(what):
                if own == z:
                    m += inside * near[k]
    return much


def unmarked(px, name):
    """Covers the marks tools/clothes_zones.py names with what is round them."""
    size = len(px)
    for (x0, y0, x1, y1), colour in MARKS.get(name, ()):
        box = region((x0, y0, x1, y1), size) > 0
        if colour:
            seen = px[..., :3].astype(np.float32)
            others = np.median(seen[box], axis=0)           # nearer the mark's colour than most of the box is
            box &= ((seen - colour) ** 2).sum(-1) < ((seen - others) ** 2).sum(-1)
            box = binary_dilation(box, iterations=max(2, size // 256))
        keep = gaussian_filter((~box).astype(np.float32), size / 100)[..., None]
        px[box] = np.clip(np.stack([gaussian_filter(px[..., k] * (~box).astype(np.float32), size / 100) for k in range(4)], -1) / np.maximum(keep, 1e-4), 0, 255).astype(np.uint8)[box] \
            if colour else np.median(px[box], axis=0)
    return px


def coloured(name, px, much, seen, folder):
    """Writes what the plugin paints a piece's colours from; returns each zone's colour in the picture."""
    os.makedirs(folder, exist_ok=True)
    Image.fromarray(px[..., :3]).save(os.path.join(folder, name + ".jpg"), quality=93, subsampling=0)
    channels = np.zeros((*seen.shape, 4), np.uint8)
    base = {}
    for k, (z, m) in enumerate(much.items()):
        m = np.round(m * 15) / 15
        channels[..., k] = np.round(m * 255)
        w = (m * seen)[..., None]
        base[z] = (px[..., :3] * w).sum((0, 1)) / w.sum() if w.sum() > 0 else np.zeros(3)
    Image.fromarray(channels, "RGBA").save(os.path.join(folder, name + ".png"), optimize=True)
    return base


def painted_as(item):
    """The name of the piece's textures: those cut from one outfit, with the same finish, share them."""
    name = re.sub(r"[^a-z0-9]+", "_", item["item"].lower())
    return name + "".join("_%s%g" % (k, item[k]) for k in ("gloss", "metal") if k in item) + ("_plain" if "colour" in item else "") + ("_" + item["picture"][0] if "picture" in item else "")


def paint(item, clothes, out, faces, uvs, colours):
    """The piece's textures; returns whether parts of it are see-through, how much of each pixel is of which zone, and the zones' colours."""
    own = item["item"] in clothes_cut.CUTS
    folder = None if own else folder_of(clothes, item["item"])
    d, mat = ("", {}) if own else (os.path.join(folder, item["item"]), material(folder, item["item"]))

    def named(word):
        p = os.path.join(d, mat.get(word, "?"))
        return p if os.path.isfile(p) else None

    src = named("diffuseTexture")
    if item.get("picture"):                                 # another item's, made for the same places
        src = os.path.join(folder_of(clothes, item["picture"][0]), *item["picture"])
    size = 64
    if own:
        px = clothes_cut.picture()
        size = len(px)
    elif src:
        with Image.open(src) as im:
            size = min(LARGEST, 1 << (max(im.size).bit_length() - 1))
        px = mended(picture(src, size), item.get("mend", ()))
    else:
        px = np.full((size, size, 4), 255, np.uint8)
        px[..., :3] = [round(255 * float(x)) for x in mat.get("diffuseColor", "0.5 0.5 0.5").split()[:3]]
    if item.get("colour"):
        px[..., :3] = item["colour"]
    seen = shown(faces, uvs, size)
    clear = bool((px[..., 3][seen] < 100).mean() > 0.002)
    px[~binary_dilation(seen, iterations=max(2, size // 64)), :3] = np.median(px[seen][:, :3], axis=0)      # other pieces' parts, logos among them
    known = painted_as(item)
    if known not in ZONES:
        raise SystemExit("error: tools/clothes_zones.py says nothing of %s" % known)
    px = unmarked(px, known)
    much = zones_of(known, px)
    parts, mm = clothes_weave.of(known, much), item["across"] / size
    px = clothes_weave.uneven(px, parts, mm)
    base = coloured(known, px, much, seen, colours)
    metal = sum((much[z] for z, (_, kind) in ZONES[known][0].items() if kind == METAL), np.zeros(seen.shape, np.float32))
    name = os.path.join(out, known)
    if clear:
        mask = np.repeat(px[..., 3:], 4, 2)
        mask[..., 3] = 255
        convert(mask, name + "_alphamask.dds", False)
    elif os.path.exists(name + "_alphamask.dds"):           # from when it was
        os.remove(name + "_alphamask.dds")
    px[..., 3] = np.round(255 * np.maximum(item.get("metal", 0), metal))
    convert(px, name + "_cm.dds", True)
    side = size if metal.any() else 64
    ng = np.full((side, side, 4), (128, 128, 255, 0), np.uint8)
    if named("normalmapTexture"):
        side = size
        ng = mended(picture(named("normalmapTexture"), size), item.get("mend", ()))
        if upside_down(ng):
            ng[..., 1] = 255 - ng[..., 1]
    gloss = item.get("gloss", 0.25)
    ng[..., 3] = np.round(255 * (gloss + (max(gloss, SHINY) - gloss) * metal)) if metal.any() else round(255 * gloss)
    if parts:
        ng = clothes_weave.relief(ng, px, parts, mm, bool(named("normalmapTexture")))
    convert(ng, name + "_ng.dds", False)
    add = np.full((64, 64, 4), (255, 0, 0, 0), np.uint8)
    if named("aomapTexture"):
        ao = picture(named("aomapTexture"), size)
        add = np.zeros((size, size, 4), np.uint8)
        add[..., 0] = ao[..., 0]
    convert(add, name + "_add.dds", True)
    return clear, much, base


def credit(path, items, credits):
    """Adds the clothes to the Extras mod's list of credits, in place of any it has."""
    head = "Clothes"
    with open(path, encoding="utf-8") as fh:
        text = fh.read().split("\n" + head + "\n")[0].rstrip("\n")
    lines = ["", "", head, "", "Fitted to this mod's characters, some thinned, with finer or fewer triangles, low crotches raised and soles made level, their pictures made smaller and cut to what shows; the coveralls are in a plain colour, and the curved seams on the jeans' back pockets and makers' names are taken out.", ""]
    for i in items:
        title, author, page, licence, pack = credits[i["item"]]
        lines += ["%s: \"%s\" by %s, %s" % (i["label"], title, author, licence), "    %s" % page,
                  "    from https://static.makehumancommunity.org/assets/assetpacks/%s.html" % pack]
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text + "\n".join(lines) + "\n")


def earlier(path):
    """What a list of clothes says: the kits' orders, and its pieces by id."""
    if not os.path.exists(path):
        return {}, {}
    old = ElementTree.parse(path).getroot()
    return {k.get("Name"): k.get("Order") for k in old.iter("Kit")}, {p.get("Id"): p for p in old.iter("Piece")}


def main(kits, mod, clothes, bases, only, with_textures, more):
    clothes = clothes.split(";")
    items = CLOTHES
    if more:
        items = [dict(i, licence="CC BY") for i in extras_clothes.CLOTHES]
        missing = [i["item"] for i in items if i["item"] not in extras_clothes.CREDITS]
        if missing:
            raise SystemExit("error: no credit for " + ", ".join(missing))
        credit(os.path.join(mod, "CharacterCreator", "Extras", "CREDITS.txt"), items, extras_clothes.CREDITS)
    if only:                                                # those that share a picture go together: it is cut to what they show
        same = {painted_as(i) for i in items if i["id"] in only} if with_textures else set()
        items = [i for i in items if i["id"] in only or painted_as(i) in same]
    root = os.path.join(mod, "CharacterCreator", "Clothes")
    tex = os.path.join(mod, "Textures", "CharacterCreator", "Clothes")
    os.makedirs(tex, exist_ok=True)
    got, orders = {}, {}
    old = earlier(os.path.join(root, "Clothes.xml"))
    old_zones = {piece: p.findall("Zone") for piece, p in old[1].items()}
    before = old if only else None
    for pair in bases:
        name, sample = pair.split("=", 1)
        ground = Ground(os.path.join(kits, name), sample)
        orders[name] = ground.order
        if before is None:
            shutil.rmtree(os.path.join(root, name), ignore_errors=True)
        elif before[0].get(name, ground.order) != ground.order:
            raise SystemExit("error: the kit %s has changed since the other pieces were made: build them all" % name)
        mine = [i for i in items if name in i["kits"]]
        print(name)
        with ThreadPoolExecutor(4) as pool:
            for item, r in zip(mine, pool.map(lambda i: write(os.path.join(root, name, i["id"] + ".ccw"), i, clothes, ground), mine)):
                got[item["id"], name] = r
    some = {i: next(got[i["id"], k] for k in i["kits"] if (i["id"], k) in got) for i in map(Item, items) if any((i["id"], k) in got for k in i["kits"])}
    clear, zones = {}, {}
    if with_textures:
        colours = os.path.join(root, "Colours")
        own = dict(some)
        with ThreadPoolExecutor(4) as pool:
            sets = {painted_as(i): i for i in some}
            for i in some:                                  # what any piece shows of the picture counts for all that share it
                if sets[painted_as(i)] is not i:
                    first = some[sets[painted_as(i)]]
                    some[sets[painted_as(i)]] = (first[0], np.concatenate([first[1], some[i][1] + [0, len(first[2])]]), np.concatenate([first[2], some[i][2]]))
            for f in () if only else os.listdir(tex):
                if not any(f.startswith(s + "_") and "_" not in f[len(s) + 1:] for s in sets):
                    os.remove(os.path.join(tex, f))         # of a piece that is gone, or a preview's
            for f in () if only or not os.path.isdir(colours) else os.listdir(colours):
                if os.path.splitext(f)[0] not in sets:
                    os.remove(os.path.join(colours, f))
            painted = dict(zip(sets, pool.map(lambda i: paint(i, clothes, tex, *some[i][1:], colours), sets.values())))
        clear = {name: p[0] for name, p in painted.items()}
        total = {(n, z): m[shown(*some[sets[n]][1:], len(m))].sum() for n, p in painted.items() for z, m in p[1].items()}
        for i in some:                                      # the zones this piece shows, and not just the edge of another piece's
            _, much, base = painted[painted_as(i)]
            at = shown(*own[i][1:], len(next(iter(much.values()))))
            zones[i["id"]] = [ElementTree.Element("Zone", Id=z, Label=label, Kind=kind, At=str(k), Colour=" ".join(str(round(v)) for v in base[z]))
                              for k, (z, (label, kind)) in enumerate(ZONES[painted_as(i)][0].items()) if much[z][at].mean() > LEAST and much[z][at].sum() > 0.05 * total[painted_as(i), z]]
    pieces = {}
    for i in some:
        see = clear.get(painted_as(i), os.path.exists(os.path.join(tex, painted_as(i) + "_alphamask.dds")))
        p = pieces[i["id"]] = ElementTree.Element("Piece", Id=i["id"], Label=i["label"], Slots=i["slots"], Layer=str(i["layer"]), Textures=painted_as(i))
        if i.get("loose"):
            p.set("Loose", "1")
        if i.get("hard"):
            p.set("Hard", str(i["hard"]))
        if i.get("sized"):
            p.set("Sized", "1")
        if i.get("default"):
            p.set("Default", "1")
        if i.get("fitted"):
            p.set("Fitted", "1")
        if see:
            p.set("Clear", "1")
        p.extend(zones.get(i["id"], () if with_textures else old_zones.get(i["id"], ())))
        for k in i["kits"]:
            if (i["id"], k) in got:
                sole = got[i["id"], k][0]
                ElementTree.SubElement(p, "On", Kit=k, File="%s\\%s.ccw" % (k, i["id"]), **({"Heel": "%.4f" % sole, "Ball": "%.4f" % sole} if sole else {}))
    if before:                                              # what wasn't built now stays
        orders = {**before[0], **orders}
        for piece, old in before[1].items():
            new = pieces.setdefault(piece, old)
            if new is not old:
                new.extend(on for on in old.findall("On") if (piece, on.get("Kit")) not in got)
    out = ElementTree.Element("Clothes")
    for k, o in orders.items():
        ElementTree.SubElement(out, "Kit", Name=k, Order=o)
    out.extend(pieces.values())
    ElementTree.indent(out, "\t")
    ElementTree.ElementTree(out).write(os.path.join(root, "Clothes.xml"), encoding="utf-8", xml_declaration=True)
    size = sum(os.path.getsize(os.path.join(d, f)) for r in (root, tex) for d, _, fs in os.walk(r) for f in fs)
    print("wrote %d pieces, %.0f MB" % (len(items), size / 1e6))


class Item(dict):
    def __hash__(self):
        return hash(self["id"])


def value(text):
    if not text:
        raise argparse.ArgumentTypeError("is empty")
    return text


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter, allow_abbrev=False)
    for name in ("kits", "mod", "clothes"):
        cli.add_argument(name, type=value)
    cli.add_argument("bases", nargs="+", type=value, metavar="KIT=BASE")
    cli.add_argument("--only", type=value, metavar="ID,ID")
    cli.add_argument("--fabrics", type=value, metavar="FOLDER")
    cli.add_argument("--no-textures", action="store_true")
    cli.add_argument("--extras", action="store_true")
    args = cli.parse_intermixed_args()
    clothes_weave.FABRICS = args.fabrics
    main(args.kits, args.mod, args.clothes, args.bases, set(args.only.split(",")) if args.only else None, not args.no_textures, args.extras)

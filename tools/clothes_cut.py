"""Close-fitting underwear cut from the kit's own body: the skin between a waist and two leg openings, evened out and a little off the skin.

Own work: neither shape nor picture comes from anywhere else. See CUTS for the pieces.
"""
import os
import tempfile

import numpy as np
from scipy.ndimage import gaussian_filter
from scipy.sparse import coo_matrix, diags
from scipy.spatial import cKDTree

import cage
import kit

OFF = 0.0025                # m off the skin
EVENED = 8                  # rounds of evening out: cloth spans what is small
BAND = 0.028                # m the waistband is high
HEM = 0.006
WIDE = 0.8                  # m of cloth a picture is wide: the front in its left half, the back in its right
SIZE = 1024

# waist and leg: m over the groin. rise: how steeply the leg opening goes up in front and behind, m for each m outwards; 0 is a straight leg
CUTS = {
    "own_boxers": {"waist": 0.175, "leg": -0.075, "rise": (0, 0)},
    "own_trunks_short": {"waist": 0.150, "leg": -0.030, "rise": (0, 0)},
    "own_briefs": {"waist": 0.165, "leg": -0.012, "rise": (0.85, 0.35)},
    "own_shorts_high": {"waist": 0.215, "leg": -0.035, "rise": (0, 0)},
}


def openings(p, groin, cut):
    """For each opening, how far inside it each place is."""
    up = p[:, 1] - groin
    out = np.maximum(np.abs(p[:, 0]) - 0.03, 0)
    rise = np.where(p[:, 2] < 0, *cut["rise"])              # the front is at -z
    return cut["waist"] - up, up - cut["leg"] - rise * out


def clipped(at, tri, f):
    """The faces where f isn't negative, cut along its zero: new points as shares of the old, one row each, and the faces."""
    n = len(at)
    made, faces, rows = {}, [], []

    def between(a, b):
        k = (min(a, b), max(a, b))
        if k not in made:
            t = f[k[0]] / (f[k[0]] - f[k[1]])
            made[k] = n + len(rows)
            rows.append((k[0], k[1], t))
        return made[k]

    for t in tri:
        inside = [f[i] >= 0 for i in t]
        if all(inside):
            faces.append(tuple(t))
        elif any(inside):
            poly = []
            for k in range(3):
                a, b = t[k], t[(k + 1) % 3]
                if f[a] >= 0:
                    poly.append(a)
                if (f[a] >= 0) != (f[b] >= 0):
                    poly.append(between(a, b))
            faces += [(poly[0], poly[k], poly[k + 1]) for k in range(1, len(poly) - 1)]
    return rows, np.array(faces)


def piece(name, folder, ground):
    """The cut piece: points, what they are tied to and how much, faces of (point, uv), uvs."""
    cut = CUTS[name]
    pos, _, parts, _, _, _ = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())
    source, _ = cage.skin_used(folder)
    tri = np.concatenate([np.asarray(i) for n, i in parts if n in ("CC_Body_Torso", "CC_Body_Legs")]).reshape(-1, 3)
    kept, tri = np.unique(source[tri], return_inverse=True)
    tri = tri.reshape(-1, 3)
    at = ground.points[kept]
    share = [{int(k): 1.0} for k in kept]
    for which in (0, 1):
        f = openings(at, ground.groin, cut)[which]
        rows, tri = clipped(at, tri, f)
        if rows:
            a, b, t = (np.array(c) for c in zip(*rows))
            at = np.concatenate([at, at[a] + (at[b] - at[a]) * t[:, None]])
            for i, k, s in rows:
                mix = {p: v * (1 - s) for p, v in share[i].items()}
                for p, v in share[k].items():
                    mix[p] = mix.get(p, 0) + v * s
                share.append(mix)
        used, tri = np.unique(tri, return_inverse=True)
        tri = tri.reshape(-1, 3)
        at, share = at[used], [share[i] for i in used]
    tie, much = np.zeros((len(at), 9), int), np.zeros((len(at), 9))
    for i, mix in enumerate(share):
        best = sorted(mix.items(), key=lambda kv: -kv[1])[:9]
        for k, (p, v) in enumerate(best):
            tie[i, k], much[i, k] = p, v
    much /= much.sum(1)[:, None]
    skin, normal = at.copy(), normals(at, tri)
    e = np.concatenate([tri[:, :2], tri[:, 1:], tri[:, [2, 0]]])
    pairs, count = np.unique(np.sort(e, 1), axis=0, return_counts=True)
    edge = np.zeros(len(at), bool)
    edge[pairs[count == 1]] = True
    links = coo_matrix((np.ones(2 * len(pairs)), (np.r_[pairs[:, 0], pairs[:, 1]], np.r_[pairs[:, 1], pairs[:, 0]])), shape=(len(at), len(at))).tocsr()
    links = diags(1 / np.maximum(np.asarray(links.sum(1)).ravel(), 1)) @ links
    fold = np.clip((np.abs(at[:, 0]) - 0.015) / 0.04, 0, 1)  # not where the thighs meet: it would be drawn into them
    soft = 0.5 * np.where(edge, 0, np.where(at[:, 1] < ground.groin + 0.04, fold, 1))[:, None]
    for _ in range(EVENED):
        at = at + soft * (links @ at - at)
    for _ in range(3):                                      # and nowhere nearer to the skin than OFF
        d, near = cKDTree(skin).query(at, 4)
        height = ((at[:, None] - skin[near]) * normal[near]).sum(2)
        lack = np.where(d < d[:, :1] + 0.01, OFF - height, 0).max(1)
        at = at + np.maximum(lack, 0)[:, None] * normal[near[:, 0]]
    # the picture: front and back beside each other, each as wide as the way round
    back = at[tri][:, :, 2].mean(1) > np.median(at[:, 2])
    corner, faces = {}, []
    uvs = []
    r = np.abs(at[:, 0]).max()
    top = ground.groin + cut["waist"]
    for t, b in zip(tri, back):
        row = []
        for i in t:
            k = (int(i), bool(b))
            if k not in corner:
                corner[k] = len(uvs)
                x = np.arcsin(np.clip(at[i, 0] / r, -1, 1)) * r * 0.62
                uvs.append((0.25 + 0.5 * b + x / WIDE, 0.02 + (top - at[i, 1] + (0.5 * max(0, 0.05 - abs(at[i, 2])) if at[i, 1] < ground.groin + 0.02 else 0)) / WIDE))
            row.append((int(i), corner[k]))
        faces.append(row)
    return at, tie, much, np.array(faces)[:, ::-1], np.array(uvs)      # wound as the other items are


def normals(at, tri):
    n = np.cross(at[tri[:, 1]] - at[tri[:, 0]], at[tri[:, 2]] - at[tri[:, 0]])
    out = np.zeros_like(at)
    for k in range(3):
        np.add.at(out, tri[:, k], n)
    out /= np.maximum(np.linalg.norm(out, axis=1), 1e-12)[:, None]
    middle = np.array([0, at[:, 1].mean(), at[:, 2].mean()])
    return out if ((at - middle) * out).sum() > 0 else -out  # the game's models wind the other way


def picture(colour=(186, 188, 192), band=(120, 122, 128)):
    """Plain cloth with a ribbed waistband."""
    y = np.arange(SIZE)[:, None] / SIZE * WIDE - 0.02 * WIDE
    px = np.full((SIZE, SIZE, 4), 255, np.uint8)
    light = np.broadcast_to(np.where((y > BAND) & (y < BAND + 0.002), 0.82, 1.0), (SIZE, SIZE)).copy()
    ribs = 1 + 0.05 * np.sin(np.arange(SIZE) * 2 * np.pi / 4)[None]
    inside = np.broadcast_to(y <= BAND, (SIZE, SIZE))
    light = np.where(inside, light * ribs, gaussian_filter(light, 0.5))
    px[..., :3] = np.clip(np.where(inside[..., None], band, colour) * light[..., None], 0, 255)
    return px

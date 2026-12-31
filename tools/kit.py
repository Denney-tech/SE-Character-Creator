r"""Builds a body kit (the template model and its shape data) for the plugin's bake.

usage: python -I tools/kit.py SAMPLES OUT [--controls NAME,...]

SAMPLES holds one folder per body built by the body pipeline: base/ at every control's base value, and NAME_VALUE/
at one end of one control (cupsize_0, cupsize_1, breast-dist_-1, breast-dist_1, ...), each with
  model.mwm    the exported model
  scene.npz    every exported mesh object's vertices in Blender world space (meta: name, n, mats), from the export
               scene, so every body lists the same source vertices in the same order
plus one folder per corner of each pair of controls that act on each other (cupsize_0+weight_1, ...): what the pair adds
beyond the sum of its two controls. SAMPLES/controls.json lists the controls ([{"name", "low", "base", "high"}, ...]; an
end equal to the base has no sample), the pairs ([[first, second], ...]), and optionally the garments ("garments": [...],
parts of object names). The body pipeline pushes each garment out of each body's skin on its own, which leaves spikes that
pile up when many controls are mixed; a garment object BODY.PART gets its differences cleaned (see Garments), and the bake
keeps it out of the skin.

OUT gets Template.mwm (the base model) and Shapes.ccs, the format ClientPlugin/Shapes.cs reads: each template vertex's
source vertex, and per control and end (and per pair and corner) the source vertices', bones' and dummies' differences from the base, then
per garment its source vertices and the skin triangles round it.
Models are read with the game's own reader (tools/mwmdump.ps1, Windows PowerShell); numpy and scipy are needed.
"""
import gzip
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from scipy import sparse
from scipy.spatial import cKDTree

HERE = os.path.dirname(os.path.abspath(__file__))
FORMAT = 4
MAX_SNAP = 0.0015          # m: a template vertex further than this from every source vertex is an error
DROP = 3e-5                # m: a vertex that moves less than this is left out of a shape
QUANT = 1e-5               # m per stored unit (int16: +-0.327 m); raised if a difference is larger


def rstr(b, o):
    n = s = 0
    while True:
        c = b[o]
        o += 1
        n |= (c & 0x7F) << s
        s += 7
        if c < 128:
            break
    return b[o:o + n].decode("utf-8"), o + n


def wstr(s):
    b = s.encode("utf-8")
    n, out = len(b), bytearray()
    while True:
        c = n & 0x7F
        n >>= 7
        out.append(c | (0x80 if n else 0))
        if not n:
            break
    return bytes(out) + b


def read_model(path, cache):
    """Positions, UVs, parts [(material, indices)], bones {name: (parent, 4x4)}, bone order, dummies {name: 4x4}."""
    out = os.path.join(cache, "%016x.bin" % (hash(os.path.abspath(path)) & 0xFFFFFFFFFFFFFFFF))
    r = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                        os.path.join(HERE, "mwmdump.ps1"), path, out], capture_output=True, text=True)
    if r.returncode:
        raise SystemExit("error: mwmdump failed on %s: %s" % (path, (r.stderr or r.stdout).strip()))
    b = open(out, "rb").read()
    o = 0
    n, = struct.unpack_from("<i", b, o)
    o += 4
    pos = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3).astype(np.float64)
    o += n * 12
    uv = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2).astype(np.float64)
    o += n * 8
    np_, = struct.unpack_from("<i", b, o)
    o += 4
    parts = []
    for _ in range(np_):
        name, o = rstr(b, o)
        c, = struct.unpack_from("<i", b, o)
        o += 4
        parts.append((name, np.frombuffer(b, "<i4", c, o)))
        o += c * 4
    bones = {}
    nb, = struct.unpack_from("<i", b, o)
    o += 4
    order = []
    for _ in range(nb):
        name, o = rstr(b, o)
        par, = struct.unpack_from("<i", b, o)
        o += 4
        bones[name] = (par, np.frombuffer(b, "<f4", 16, o).reshape(4, 4).astype(np.float64))
        order.append(name)
        o += 64
    dummies = {}
    nd, = struct.unpack_from("<i", b, o)
    o += 4
    for _ in range(nd):
        name, o = rstr(b, o)
        dummies[name] = np.frombuffer(b, "<f4", 16, o).reshape(4, 4).astype(np.float64)
        o += 64
    read_model.normals = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3).astype(np.float64)
    o += n * 12
    read_model.weights = np.frombuffer(b, [("bone", "<i4", 4), ("share", "<f4", 4)], n, o)
    return pos, uv, parts, bones, order, dummies


def read_scene(path):
    """Source vertices (in the model's frame: Blender's -x, z, y), objects [(name, first, n, mats)], and each
    source vertex's set of UVs (in the model's convention, v flipped) where the dump has them."""
    d = np.load(path)
    meta = json.loads(str(d["meta"]))
    objects, chunks, uvs, first = [], [], {}, 0
    for m in meta:
        w = d[m["key"]].astype(np.float64)
        chunks.append(np.c_[-w[:, 0], w[:, 2], w[:, 1]])
        objects.append((m["name"], first, m["n"], m["mats"]))
        if "uv_" + m["key"] in d:
            for vi, u, v in d["uv_" + m["key"]]:
                uvs.setdefault(first + int(vi), set()).add((round(float(u), 3), round(1.0 - float(v), 3)))
        first += m["n"]
    return np.concatenate(chunks), objects, uvs


def map_sources(pos, uv, parts, scene, objects, uvs):
    """Each template vertex's source vertex: the nearest one in the object whose material its part uses. Where
    another source vertex lies as near (within the half-float rounding), the one with the template vertex's UV."""
    owner = {}
    for name, first, n, mats in objects:
        for mat in mats:
            if mat in owner:
                raise SystemExit("error: material %s is on two objects" % mat)
            owner[mat] = (first, n)
    source = np.full(len(pos), -1, np.int64)
    worst, close = 0.0, 0
    ambiguous = [0]
    trees = {}
    for mat, idx in parts:
        if mat not in owner:
            raise SystemExit("error: the template's material %s is on no exported object" % mat)
        first, n = owner[mat]
        if first not in trees:
            trees[first] = cKDTree(scene[first:first + n])
        vs = np.unique(idx)
        d, k = trees[first].query(pos[vs], k=4)
        worst = max(worst, d[:, 0].max())
        new = first + k[:, 0]
        for row in np.nonzero(d[:, 1] < d[:, 0] + 0.0006)[0]:        # a near-tie: pick by UV
            close += 1
            want = np.asarray(uv[vs[row]])
            best = None
            for j in range(4):
                if d[row, j] > d[row, 0] + 0.0006:
                    break
                cand = first + k[row, j]
                gap = min((np.abs(np.array(c) - want).max() for c in uvs.get(cand, ())), default=9.0)
                if best is None or gap < best[0]:
                    best = (gap, cand)
            if best[0] < 9.0:
                new[row] = best[1]
                if best[0] > 0.004:
                    ambiguous[0] += 1
        prev = source[vs]
        if ((prev >= 0) & (prev != new)).any():
            raise SystemExit("error: a vertex of %s is shared with another object's part" % mat)
        source[vs] = new
    if (source < 0).any():
        raise SystemExit("error: %d template vertices belong to no part" % int((source < 0).sum()))
    if worst > MAX_SNAP:
        raise SystemExit("error: a template vertex is %.2f mm from its nearest source vertex" % (worst * 1000))
    if ambiguous[0]:
        print("warning: %d near-tied template vertices matched no candidate's UV" % ambiguous[0])
    return source, worst, close


class Garments:
    """Cleans the garments' differences: each vertex moves with the skin under it (its nearest skin vertices at the
    base), plus what is left of the pipeline's own movement after its spikes are taken out (the median over two rings
    of neighbours, then smoothed)."""
    SKIN, NEAR = 12, 0.008     # skin vertices followed, and how fast their weight falls off beyond the nearest (m)
    RINGS, PASSES = 2, 4
    ROUND = 0.08               # skin triangles this near a garment at the base are listed for the bake's push-out (m)

    def __init__(self, names, scene0, objects, parts, source):
        used = np.zeros(len(scene0), bool)
        used[source] = True
        faces = np.concatenate([source[idx] for _, idx in parts]).reshape(-1, 3)
        body = {name: (first, n) for name, first, n, _ in objects}
        self.items, self.skins = [], []
        for name, first, n, _ in objects:
            if not any(g in name for g in names):
                continue
            owner = re.split(r"\.|_(?=[a-z])", name, maxsplit=1)[0]          # BODY.PART, or BODY_part for one cut from the body
            if owner == name or owner not in body:
                raise SystemExit("error: garment %s has no body object %s" % (name, owner))
            v, skin = (np.arange(f, f + c)[used[f:f + c]] for f, c in ((first, n), body[owner]))
            d, k = cKDTree(scene0[skin]).query(scene0[v], k=self.SKIN)
            w = np.exp(-0.5 * ((d - d[:, :1]) / self.NEAR) ** 2)
            local = np.full(len(scene0), -1)
            local[v] = np.arange(len(v))
            e = local[faces]
            e = e[(e >= 0).all(1)]
            a = sparse.coo_matrix((np.ones(3 * len(e)), (e.T.ravel(), np.roll(e, -1, 1).T.ravel())), (len(v),) * 2)
            a = ((a + a.T) > 0).astype(float).tocsr()
            ring = sparse.identity(len(v), format="csr")
            for _ in range(self.RINGS):
                ring = ((ring @ a + ring) > 0).astype(float).tocsr()
            near = [ring.indices[ring.indptr[i]:ring.indptr[i + 1]] for i in range(len(v))]
            self.items.append((v, skin[k], w / w.sum(1, keepdims=True), a, near))
            f0, c0 = body[owner]
            under = faces[((faces >= f0) & (faces < f0 + c0)).all(1)]
            d, _ = cKDTree(scene0[v]).query(scene0[under].mean(1))
            self.skins.append(under[d < self.ROUND])
        missing = [g for g in names if not any(g in o[0] for o in objects)]
        if missing:
            raise SystemExit("error: no exported object matches garment %s" % ", ".join(missing))

    def clean(self, dv):
        out = dv.copy()
        for v, skin, w, a, near in self.items:
            follow = (dv[skin] * w[..., None]).sum(1)
            rest = dv[v] - follow
            rest = np.array([np.median(rest[r], axis=0) for r in near])
            degree = np.maximum(np.asarray(a.sum(1)).ravel(), 1)[:, None]
            for _ in range(self.PASSES):
                rest = 0.5 * rest + 0.5 * (a @ rest) / degree
            out[v] = follow + rest
        return out


def ends_of(c):
    """The control's (value, name of its sample) at the low and the high end; None where that end is the base."""
    return [(v, "%s_%g" % (c["name"], v)) if v != c["base"] else None for v in (c["low"], c["high"])]


def main(samples, out, only=None):
    with open(os.path.join(samples, "controls.json"), encoding="utf-8") as fh:
        ctl = json.load(fh)
    controls = [c for c in ctl["controls"] if not only or c["name"] in only]        # some only: a partial kit, for testing
    index = {c["name"]: i for i, c in enumerate(controls)}
    pairs = [(index[a], index[b]) for a, b in ctl["pairs"] if a in index and b in index]
    jobs = [(c["name"], [e and e[1] for e in ends_of(c)]) for c in controls]
    for i, j in pairs:
        jobs.append(("%s + %s" % (controls[i]["name"], controls[j]["name"]),
                     [x and y and "%s+%s" % (x[1], y[1]) for x in ends_of(controls[i]) for y in ends_of(controls[j])]))
    cache = tempfile.mkdtemp(prefix="cckit_")
    try:
        base_dir = os.path.join(samples, "base")
        pos, uv, parts, bones, bone_order, dummies = read_model(os.path.join(base_dir, "model.mwm"), cache)
        scene0, objects, uvs = read_scene(os.path.join(base_dir, "scene.npz"))
        if not uvs:
            print("warning: the base scene has no UVs (an older dump): near-ties go to the nearest source vertex")
        if len(scene0) > 65535:
            raise SystemExit("error: %d source vertices, the format holds 65535" % len(scene0))
        source, worst, close = map_sources(pos, uv, parts, scene0, objects, uvs)
        used = np.zeros(len(scene0), bool)
        used[source] = True
        print("template: %d vertices on %d source vertices (%d objects), worst snap %.2f mm, %d near-ties settled by UV"
              % (len(pos), len(scene0), len(objects), worst * 1000, close))
        garments = Garments(ctl.get("garments", []), scene0, objects, parts, source)
        print("garments cleaned: %d objects" % len(garments.items))
        dummy_order = sorted(dummies)

        def sample(folder):
            """A sample's differences from the base: source vertices, bones, dummies, and the largest bind turn."""
            path = os.path.join(samples, folder)
            scene, objs, _ = read_scene(os.path.join(path, "scene.npz"))
            if [(o[0], o[2]) for o in objs] != [(o[0], o[2]) for o in objects]:
                raise SystemExit("error: %s lists other objects or vertex counts than the base" % path)
            _, _, _, b, _, dm = read_model(os.path.join(path, "model.mwm"), cache)
            if set(b) != set(bones) or set(dm) != set(dummies):
                raise SystemExit("error: %s has other bones or dummies than the base" % path)
            dv = garments.clean(scene - scene0)
            dv[~used] = 0
            db = np.array([b[n][1][3, :3] - bones[n][1][3, :3] for n in bone_order])
            dd = np.array([dm[n][3, :3] - dummies[n][3, :3] for n in dummy_order]).reshape(-1, 3)
            return dv.astype("f4"), db, dd, max(np.abs(b[n][1][:3, :3] - bones[n][1][:3, :3]).max() for n in bone_order)

        folders = sorted({f for _, fs in jobs for f in fs if f})
        with ThreadPoolExecutor(8) as pool:                     # each waits for its own model reader
            got = dict(zip(folders, pool.map(sample, folders)))
        turn = max([g[3] for g in got.values()], default=0.0)
        targets, biggest = [], 0.0
        for at, (name, corners) in enumerate(jobs):
            entry = []
            for corner, folder in enumerate(corners):
                if not folder:
                    entry.append(None)
                    continue
                t = got[folder][:3]
                if at >= len(controls):                     # beyond the sum of the two controls' own ends
                    i, j = pairs[at - len(controls)]
                    for one in (targets[i][corner // 2], targets[j][corner % 2]):
                        t = tuple(x - y for x, y in zip(t, one))
                biggest = max(biggest, np.abs(t[0]).max())
                entry.append(t)
            targets.append(entry)
            print("  %-34s vertex %s mm, joint %s mm (largest, per end or corner)"
                  % (name, " / ".join("%.1f" % (1000 * np.abs(p[0]).max()) if p else "-" for p in entry),
                     " / ".join("%.1f" % (1000 * np.abs(p[1]).max()) if p else "-" for p in entry)), flush=True)
        quant = max(QUANT, biggest / 32000)
        print("largest difference %.1f mm (stored in %.3f mm steps); bind rotations change by at most %.4f"
              % (biggest * 1000, quant * 1000, turn))
        os.makedirs(out, exist_ok=True)
        blob = bytearray(b"CCSH")
        blob += struct.pack("<iii", FORMAT, len(pos), len(scene0))
        blob += source.astype("<i4").tobytes()
        blob += struct.pack("<f", quant)
        blob += struct.pack("<i", len(controls))
        for c in controls:
            blob += wstr(c["name"]) + struct.pack("<fff", c["low"], c["base"], c["high"])
        blob += struct.pack("<i", len(bone_order)) + b"".join(wstr(n) for n in bone_order)
        blob += struct.pack("<i", len(dummy_order)) + b"".join(wstr(n) for n in dummy_order)
        for at, entry in enumerate(targets):
            if at == len(controls):
                blob += struct.pack("<i", len(pairs))
            if at >= len(controls):
                blob += struct.pack("<ii", *pairs[at - len(controls)])
            for t in entry:                                 # each: a byte, 0 for none; the moved vertices; bones; dummies
                blob += struct.pack("<B", 1 if t else 0)
                if not t:
                    continue
                dv, db, dd = t
                moved = np.nonzero(np.abs(dv).max(1) >= DROP)[0]
                blob += struct.pack("<i", len(moved)) + moved.astype("<u2").tobytes()
                blob += np.round(dv[moved] / quant).astype("<i2").tobytes()
                blob += db.astype("<f4").tobytes()
                blob += dd.astype("<f4").tobytes()
        if not pairs:
            blob += struct.pack("<i", 0)
        blob += struct.pack("<i", len(garments.items))
        for (v, *_), skin in zip(garments.items, garments.skins):
            for part in (v, skin.ravel()):
                blob += struct.pack("<i", len(part)) + part.astype("<i4").tobytes()
        with gzip.open(os.path.join(out, "Shapes.ccs"), "wb", compresslevel=9) as fh:
            fh.write(bytes(blob))
        shutil.copy(os.path.join(base_dir, "model.mwm"), os.path.join(out, "Template.mwm"))
        print("wrote %s: Template.mwm, Shapes.ccs (%.1f MB)" % (out, os.path.getsize(os.path.join(out, "Shapes.ccs")) / 1e6))
    finally:
        shutil.rmtree(cache, ignore_errors=True)


if __name__ == "__main__":
    args = sys.argv[1:]
    only = None
    if "--controls" in args:
        i = args.index("--controls")
        only = set(args[i + 1].split(","))
        del args[i:i + 2]
    if len(args) != 2:
        raise SystemExit(__doc__)
    main(args[0], args[1], only)

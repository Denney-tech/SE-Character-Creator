r"""Builds the Extras mod: more hairstyles and beards for the kits, from community meshes under CC BY.

usage: python -I tools/extras.py KITS CLOTHES OUT Female=BASE_SAMPLE Male=BASE_SAMPLE

KITS holds the main mod's kits (tools/kit.py, tools/look.py), CLOTHES a folder per community item. Each BASE_SAMPLE is a
kit's base sample with body.npz, the base body's vertices, helpers included (co: Blender space, m). OUT is replaced.
Every item must say in its own files that it is under CC BY (not -SA, -NC or -ND), and be in CREDITS, which goes into the mod.

A hairstyle is laid on the base body as its .mhclo says, thinned if it is heavy, and tied to the skin round it
(ClientPlugin/HairMesh.cs reads the files); its picture becomes a grey map, tinted in game. Ids in the tables are saved with
players' bodies: only add, never renumber. This mod's start at 101, the main mod's stay below.
"""
import gzip
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from xml.sax.saxutils import quoteattr

import numpy as np
from PIL import Image, ImageDraw
from scipy.spatial import cKDTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kit  # noqa: E402
import look  # noqa: E402
import textures  # noqa: E402  (tools/textures.py)
from extras_items import BEARDS, CREDITS, HAIR  # noqa: E402

BLENDER = r"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe"
MAX_FACES = 16000          # triangles; a heavier hairstyle is thinned to this
NEAR = 8                   # how many places on the skin a point of hair follows
APART = 0.008              # m between those places
SKIN = {"CC_Head_Skin", "CC_Body_Neck", "CC_Body_Torso", "CC_Body_Arms"}

THIN = r"""
import bpy, sys, numpy as np
src, dst, faces = sys.argv[-3:]
z = np.load(src)
me = bpy.data.meshes.new("h")
f = z["faces"]
me.from_pydata(z["at"].tolist(), [], f[:, :, 0].tolist())
uv = me.uv_layers.new(name="UV")
uv.data.foreach_set("uv", z["uvs"][f[:, :, 1]].reshape(-1).astype("f4"))
ob = bpy.data.objects.new("h", me)
bpy.context.collection.objects.link(ob)
m = ob.modifiers.new("d", "DECIMATE")
m.ratio = float(faces) / len(f)
m.use_collapse_triangulate = True
e = ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
e.calc_loop_triangles()
at = np.empty(len(e.vertices) * 3, "f4"); e.vertices.foreach_get("co", at)
u = np.empty(len(e.loops) * 2, "f4"); e.uv_layers[0].data.foreach_get("uv", u)
tri = np.array([(t.vertices[k], t.loops[k]) for t in e.loop_triangles for k in range(3)]).reshape(-1, 3, 2)
np.savez(dst, at=at.reshape(-1, 3), faces=tri, uvs=u.reshape(-1, 2))
"""


def fnv(text):
    h = 14695981039346656037
    for b in text.encode():
        h = ((h ^ b) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return "%016x" % h


def thinned(at, faces, uvs, most=MAX_FACES):
    with tempfile.TemporaryDirectory() as d:
        a, b, c = (os.path.join(d, n) for n in ("in.npz", "out.npz", "thin.py"))
        np.savez(a, at=at, faces=faces, uvs=uvs)
        with open(c, "w") as fh:
            fh.write(THIN)
        r = subprocess.run([BLENDER, "--background", "--factory-startup", "--python-exit-code", "1", "--python", c, "--", a, b, str(most)],
                           capture_output=True, text=True)
        if r.returncode:
            raise SystemExit("error: thinning failed: " + (r.stderr or r.stdout)[-800:])
        with np.load(b) as z:
            return z["at"].astype(float), z["faces"], z["uvs"].astype(float)


def pieces(faces, count):
    """Which joined piece each point belongs to."""
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components
    f = faces[:, :, 0]
    e = np.concatenate([f[:, :2], f[:, 1:]])
    return connected_components(coo_matrix((np.ones(len(e)), (e[:, 0], e[:, 1])), shape=(count, count)), directed=False)[1]


def fewer_rows(at, faces, uvs, step):
    """Strips two points wide, given back with only every step-th row along them; other pieces stay as they are."""
    part = pieces(faces, len(at))
    out, places = [], np.zeros((len(at), 2))
    places[faces[:, :, 0].reshape(-1)] = uvs[faces[:, :, 1].reshape(-1)]
    corner = np.zeros(len(at), int)
    corner[faces[:, :, 0].reshape(-1)] = faces[:, :, 1].reshape(-1)
    order = np.argsort(part[faces[:, 0, 0]], kind="stable")
    for own in np.split(order, np.nonzero(np.diff(part[faces[order, 0, 0]]))[0] + 1):
        v = np.unique(faces[own][:, :, 0])
        long_ = np.argsort(places[v][:, 1], kind="stable")
        rows = v[long_].reshape(-1, 2) if len(v) % 2 == 0 else None
        if rows is None or len(own) != len(v) - 2 or np.abs(np.diff(places[rows][:, :, 1], axis=1)).max() > 0.004:
            out.append(faces[own])
            continue
        rows = np.where((places[rows][:, :1, 0] > places[rows][:, 1:, 0]), rows[:, ::-1], rows)
        keep = np.unique(np.r_[np.arange(0, len(rows), step), len(rows) - 1])
        a, b = rows[keep[:-1]], rows[keep[1:]]
        t = np.concatenate([np.stack([a[:, 0], a[:, 1], b[:, 0]], 1), np.stack([a[:, 1], b[:, 1], b[:, 0]], 1)])
        out.append(np.stack([t, corner[t]], 2))
    return np.concatenate(out)


def shape(item, clothes, body):
    """An item on the body, without what is left out of it: places, triangles of (point, uv), uvs."""
    at, faces, uvs = look.fitted(clothes, item["item"], body, "CC BY")
    faces = np.array(faces)
    for left, top, right, bottom in item.get("without", ()):
        part = pieces(faces, len(at))
        mine = part[faces[:, 0, 0]]
        n = np.bincount(mine)
        middle = np.stack([np.bincount(mine, uvs[faces[:, :, 1]].mean(1)[:, k]) / np.maximum(n, 1) for k in (0, 1)], 1)
        gone = (n > 0) & (middle[:, 0] > left) & (middle[:, 0] < right) & (middle[:, 1] > top) & (middle[:, 1] < bottom)
        if not gone.any():
            raise SystemExit("error: %s has nothing in the box to leave out" % item["item"])
        faces = faces[~gone[mine]]
    return at, faces, uvs


def used(faces, uvs, size):
    """Which pixels of its picture an item shows."""
    im = Image.new("L", (size, size))
    draw = ImageDraw.Draw(im)
    for t in uvs[faces[:, :, 1]] * size:
        draw.polygon([tuple(p) for p in t], fill=1)
    return np.asarray(im) > 0


def hair(path, item, clothes, body, skin, ids, centre):
    name = item["item"]
    at, faces, uvs = shape(item, clothes, body)
    before = len(faces)
    if item.get("keep"):                                    # single locks taken out evenly, for hair made of very many
        part = pieces(faces, len(at))
        order = np.random.default_rng(1).permutation(part.max() + 1)
        big = np.bincount(part[faces[:, 0, 0]]).argmax()             # what covers the scalp
        order = np.r_[big, order[order != big]]
        faces = faces[np.isin(part[faces[:, 0, 0]], order[:int(item["keep"] * len(order))])]
        faces = fewer_rows(at, faces, uvs, item["rows"])
    elif len(faces) > MAX_FACES * 1.02:
        at, faces, uvs = thinned(at, faces, uvs)
    points, inverse = np.unique(faces[:, :, 0], return_inverse=True)
    uvs, same = np.unique(np.round(uvs, 5), axis=0, return_inverse=True)
    at, faces = at[points], np.stack([inverse.reshape(-1, 3), same.reshape(-1)[faces[:, :, 1]]], 2)
    if len(at) > 40000:
        raise SystemExit("error: %s has %d points" % (name, len(at)))
    corners = tie(path, at, faces, uvs, skin, ids, centre)
    print("  %-28s %6d -> %5d triangles, %5d vertices, y %.2f..%.2f" % (name, before, len(faces), corners, at[:, 1].min(), at[:, 1].max()))


def tie(path, at, faces, uvs, skin, ids, centre):
    """Writes a hairstyle's file: its points (game space) with the places on the skin (source vertices ids) each follows, its
    triangles of (point, uv), lit as round the head. Returns how many vertices it has."""
    out_ = at - centre                                      # out from the head, and from the neck's line below it
    out_[:, 1] = np.maximum(out_[:, 1], 0)
    out_ /= np.maximum(np.linalg.norm(out_, axis=1), 1e-6)[:, None]
    t = at[faces[:, :, 0]]
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0])
    n *= np.where((n * out_[faces[:, 0, 0]]).sum(1) < 0, -1, 1)[:, None]
    normal = np.zeros_like(at)
    for k in range(3):
        np.add.at(normal, faces[:, k, 0], n)
    normal /= np.maximum(np.linalg.norm(normal, axis=1), 1e-12)[:, None]
    normal = 0.5 * normal + out_                            # locks at all angles: lit mostly as the head's shape
    normal /= np.maximum(np.linalg.norm(normal, axis=1), 1e-6)[:, None]
    tangent = np.cross(np.where(np.abs(normal[:, 1:2]) < 0.9, [[0, 1, 0]], [[1, 0, 0]]), normal)
    tangent /= np.linalg.norm(tangent, axis=1)[:, None]
    d, near = cKDTree(skin).query(at, NEAR)
    reach = 0.5 * d[:, :1] + 0.01
    share = np.exp(-(d ** 2 - d[:, :1] ** 2) / (2 * reach ** 2))
    share /= share.sum(1)[:, None]
    corner, index = np.unique(faces.reshape(-1, 2), axis=0, return_inverse=True)
    blob = bytearray(b"CCHM" + struct.pack("<iiiii", 1, len(at), NEAR, len(corner), faces.shape[0] * 3))
    blob += at.astype("<f4").tobytes() + ids[near].astype("<u2").tobytes() + share.astype("<f4").tobytes()
    rows = np.zeros(len(corner), [("p", "<i4"), ("f", "<f4", 8)])
    rows["p"] = corner[:, 0]
    rows["f"] = np.concatenate([normal[corner[:, 0]], tangent[corner[:, 0]], uvs[corner[:, 1]]], 1)
    blob += rows.tobytes() + index.reshape(-1).astype("<i4").tobytes()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with gzip.GzipFile(path, "wb", mtime=0) as fh:
        fh.write(bytes(blob))
    return len(corner)


def ground(folder):
    """The places on a kit's skin that hair follows, evenly spread: where, their source vertices, the head's middle."""
    pos, _, parts = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())[:3]
    with gzip.open(os.path.join(folder, "Shapes.ccs"), "rb") as fh:
        source = np.frombuffer(fh.read(16 + 4 * len(pos))[16:], "<i4")
    v = np.unique(np.concatenate([np.asarray(i) for n, i in parts if n in SKIN]))
    v = v[pos[v][:, 1] > 1.1]
    kept = []
    tree, free = cKDTree(pos[v]), np.ones(len(v), bool)
    for i in range(len(v)):
        if free[i]:
            kept.append(i)
            free[tree.query_ball_point(pos[v][i], APART)] = False
    v = v[kept]
    head = pos[np.unique(np.concatenate([np.asarray(i) for n, i in parts if n == "CC_Head_Skin"]))]
    head = head[head[:, 1] > head[:, 1].max() - 0.2]
    return pos[v], source[v], (head.min(0) + head.max(0)) / 2, source


def credits_(path):
    lines = ["Character Creator - Extras: credits", "",
             "The hairstyles and beards in this mod are the work of the MakeHuman community members below, shared under",
             "Creative Commons Attribution (CC BY). They were changed for this mod: fitted to its characters, some thinned or with",
             "clips and ornaments left out, and their pictures turned into grey maps that take the colour chosen in game.",
             "The authors don't endorse this mod.", "",
             "Licence: https://creativecommons.org/licenses/by/4.0/ (where an author gives no version, it is listed as \"CC BY\")", ""]
    for item in HAIR + BEARDS:
        title, author, page, licence, pack = CREDITS[item["item"]]
        lines += ["%s: \"%s\" by %s, %s" % (item["label"], title, author, licence), "    %s" % page,
                  "    from https://static.makehumancommunity.org/assets/assetpacks/%s.html" % pack]
    with open(path, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")


def main(kits, clothes, out, *bases):
    """Builds beside OUT and takes its place only when all of it is done."""
    out = os.path.normpath(out)
    if os.path.exists(out) and not os.path.isdir(os.path.join(out, "CharacterCreator", "Extras")):
        raise SystemExit("error: %s is there and is not this mod" % out)
    os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
    work = tempfile.mkdtemp(prefix=os.path.basename(out) + "_", dir=os.path.dirname(out) or ".")
    try:
        build(kits, clothes, work, *bases)
        if os.path.exists(out):
            shutil.rmtree(out)
        os.rename(work, out)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print("wrote %s: %.0f MB" % (out, sum(os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(out) for f in fs) / 1e6))


def build(kits, clothes, out, *bases):
    root = os.path.join(out, "CharacterCreator", "Extras")
    pictures = os.path.join(root, "Pictures")
    os.makedirs(pictures)
    for item in HAIR + BEARDS:
        if item["item"] not in CREDITS:
            raise SystemExit("error: no credit for " + item["item"])
    some = np.load(os.path.join(bases[0].split("=", 1)[1], "body.npz"))["co"]
    for item in HAIR:
        src = look.picture_of(clothes, item["item"])
        _, faces, uvs = shape(item, clothes, some)
        size = textures.side(src)
        look.detail(src, size, item.get("strength", 0.36), used(faces, uvs, size)).save(os.path.join(pictures, item["file"] + ".png"), optimize=True)
        im = Image.open(src).convert("RGBA").resize((size, size), Image.LANCZOS)
        im.split()[3].save(os.path.join(pictures, item["file"] + "_mask.png"), optimize=True)
        look.cover(src).save(os.path.join(pictures, item["file"] + "_cover.png"), optimize=True)
    credits_(os.path.join(root, "CREDITS.txt"))
    os.makedirs(os.path.join(out, "Data"))                   # without one the game doesn't take the folder for a mod
    with open(os.path.join(out, "Data", "Extras.sbc"), "w", encoding="utf-8") as fh:
        fh.write('<?xml version="1.0" encoding="utf-8"?>\n<Definitions xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" />\n')
    for pair in bases:
        name, base = pair.split("=", 1)
        folder = os.path.join(kits, name)
        body = np.load(os.path.join(base, "body.npz"))["co"]
        skin, ids, centre, source = ground(folder)
        styles = [item for item in HAIR if name in item.get("sexes", ("Female",))]
        lines = ['<?xml version="1.0" encoding="utf-8"?>', '<Look Base="%s" Order="%s">' % (name, fnv(" ".join(map(str, source))))]

        def add(tag, **a):
            lines.append("\t<%s %s />" % (tag, " ".join("%s=%s" % (k, quoteattr(str(x))) for k, x in a.items())))

        print("%s: %d places on the skin" % (name, len(ids)))
        with ThreadPoolExecutor(4) as pool:
            list(pool.map(lambda item: hair(os.path.join(root, name, "Hair", item["file"] + ".cch"), item, clothes, body, skin, ids, centre), styles))
        for item in styles:
            a = {"Control": "hair", "Id": item["id"], "Label": item["label"], "Material": "CC_Hair_X_" + look.camel(item["file"]),
                 "Mesh": "Hair\\%s.cch" % item["file"], "Picture": "..\\Pictures\\%s.png" % item["file"], "Mask": "..\\Pictures\\%s_mask.png" % item["file"],
                 "Cover": "..\\Pictures\\%s_cover.png" % item["file"],
                 "Groups": item["groups"]}
            if item.get("round"):
                a["Round"] = 1
            if item.get("undercoat", 1):
                a["Undercoat"] = 1
            add("Choice", **a)
        for item in styles:
            hang = item.get("hang")
            add("Hang", Hair=item["id"], **(dict(zip(("Strands", "Links", "Top", "Loose", "Front"), hang)) if hang else {"Strands": 0}))
        if name == "Male":
            beards(add, folder, base, os.path.join(root, name), clothes, body)
        lines.append("</Look>")
        os.makedirs(os.path.join(root, name), exist_ok=True)
        with open(os.path.join(root, name, "Look.xml"), "w", encoding="utf-8") as fh:
            fh.write("\n".join(lines) + "\n")


def beards(add, folder, base, out, clothes, body):
    lips = np.asarray(Image.open(os.path.join(folder, "Masks", "lips.png")), np.float32) / 255
    areas = look.beards(look.places(os.path.join(base, "model.mwm")), lips)[1]
    under = {b["id"]: next(n for i, n, _ in look.BEARDS if i == b["under"]) for b in BEARDS}
    places_ = {"strips": (0.5, 0, 0.5, 0.5)}
    if len(BEARDS) != 1:
        raise SystemExit("error: the beards' picture has room for one")
    places_[BEARDS[0]["item"]] = (0, 0, 0.5, 1)
    for b in BEARDS:
        add("Choice", Control="beard", Id=b["id"], Label=b["label"], Under=b["under"])
    os.makedirs(os.path.join(out, "Beards"), exist_ok=True)
    look.plant(folder, areas, os.path.join(out, "Beards", "cards.bin"), clothes, body, {b["id"]: b["strips"] for b in BEARDS},
               {b["id"]: (b["item"],) for b in BEARDS}, places_, under, {b["id"]: b["label"] for b in BEARDS}, "CC BY")
    light, mask = look.atlas(clothes, places_, 2 * textures.side(look.picture_of(clothes, BEARDS[0]["item"])))
    light.save(os.path.join(out, "Beards", "strips.png"), optimize=True)
    mask.save(os.path.join(out, "Beards", "strips_mask.png"), optimize=True)
    add("BeardCards", File="Beards\\cards.bin", Picture="Beards\\strips.png", Mask="Beards\\strips_mask.png")


if __name__ == "__main__":
    if len(sys.argv) < 5:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

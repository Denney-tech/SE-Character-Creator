r"""Grows hairstyles of our own for a kit: locks of hair planted on the scalp, combed and draped over head and shoulders.

usage: python -I tools/groom.py KIT BASE_SAMPLE

Run after tools/look.py, which writes KIT\Look.xml: this adds the styles to it, with their meshes (the format of
ClientPlugin/HairMesh.cs) and one picture for all. BASE_SAMPLE is the kit's base sample. The men's long styles come from here: rugged,
where the ready ones are neat. Ids are saved with players' bodies: only add, never renumber.
"""
import os
import sys
import tempfile
from xml.sax.saxutils import quoteattr

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import gaussian_filter
from scipy.spatial import cKDTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import extras  # noqa: E402
import kit  # noqa: E402
import look  # noqa: E402

STEP = 0.014               # m between the rows of a lock
TILES = 4
SOLID = {"CC_Head_Skin", "CC_Body_Neck", "CC_Body_Torso", "CC_Body_Arms"}
# length: m at the front, at the back; part: where the hair parts (m to the side), None: combed back; lift: how much it rises at the
# root; wave: m; mess: how far locks stray; fall: how soon it hangs down
# ears: m it stays off them
STYLES = [dict(zip(("id", "file", "label", "locks", "length", "part", "lift", "wave", "mess", "fall", "ears", "hang"), row)) for row in (
    (11, "swept_back", "Long, swept back", 520, (0.32, 0.23), None, 0.26, 0.006, 0.12, 0.26, 0.004, (6, 3, -0.03, 0.06, 1)),
    (12, "shoulder", "Shoulder length, loose", 560, (0.27, 0.23), 0.012, 0.18, 0.008, 0.14, 0.50, 0.024, (6, 2, -0.06, 0.05, 1)),
    (13, "shaggy_short", "Shaggy", 620, (0.10, 0.09), 0.02, 0.30, 0.006, 0.26, 0.34, 0.018, None),
)]


def picture():
    """Four locks side by side, roots at the top: light and dark, and which pixels are hair."""
    rng = np.random.default_rng(21)
    tile, high, big = 256, 1024, 2
    light, mask = Image.new("L", (TILES * tile * big, high * big), 128), Image.new("L", (TILES * tile * big, high * big), 0)
    draw, cut = ImageDraw.Draw(light), ImageDraw.Draw(mask)
    for i in range(TILES):
        tufts = rng.uniform(0.15, 0.85, 7)                  # the ends gather in a few points
        ends = rng.uniform(0.74, 0.99, 7)
        for _ in range(150):
            x = rng.uniform(0.04, 0.96)
            k = int(np.abs(tufts - x + rng.normal(0, 0.08, 7)).argmin())
            end = min(0.995, ends[k] * rng.uniform(0.82, 1.03))
            shade = int(np.clip(rng.normal(124, 44), 30, 235))
            sway, turn = rng.normal(0, 0.018), rng.uniform(0, 6.3)
            last = None
            for t in np.linspace(0, end, 40):
                g = np.clip((t - 0.35) / 0.65, 0, 1) ** 1.5
                c = np.clip(x + (tufts[k] - x) * 0.8 * g + sway * np.sin(turn + 7 * t), 0.02, 0.98)
                here = ((i + c) * tile * big, t * high * big)
                if last:
                    w = max(2, int(round(big * (6.0 - 3.6 * t / end))))
                    draw.line([last, here], fill=int(shade * (0.80 + 0.2 * min(1, t * 5))), width=w)
                    cut.line([last, here], fill=255, width=w)
                last = here
    size = (TILES * tile, high)
    return light.resize(size, Image.LANCZOS), mask.resize(size, Image.LANCZOS)


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


def earless(solid, normals, eye):
    """The body without what stands out at the sides of the head (hair would catch on the ears), and where that was."""
    middle = np.array([0, eye[1] + 0.02, eye[2] + 0.085])
    off = solid - middle
    r = np.linalg.norm(off, axis=1)
    way = off / r[:, None]
    head = np.nonzero((r < 0.15) & (np.abs(way[:, 0]) > 0.6) & (solid[:, 1] > eye[1] - 0.06))[0]
    near = cKDTree(way[head]).query_ball_point(way[head], 0.4)
    usual = np.array([np.percentile(r[head][k], 30) for k in near])
    ear = head[r[head] > usual + 0.007]
    keep = np.ones(len(solid), bool)
    keep[ear] = False
    stand = solid[ear]
    solid, normals = solid[keep], normals[keep]
    tree = cKDTree(solid)
    normals = unit(np.array([normals[k].mean(0) for k in tree.query_ball_point(solid, 0.018)]))     # smooth, so that no lock is thrown off
    return solid, normals, [stand[stand[:, 0] * s > 0].mean(0) for s in (-1, 1)]


def hairline(spot):
    """Places along the middle of the front edge, for narrow locks that close it."""
    found = []
    for x in np.arange(-0.05, 0.0501, 0.0035):
        k = np.nonzero((np.abs(spot[:, 0] - x) < 0.003) & (spot[:, 2] < np.percentile(spot[:, 2], 40)))[0]
        k = k[np.argsort(spot[k][:, 1])]
        found += [k[int(len(k) * q)] for q in (0.01, 0.05)] if len(k) > 20 else []
    return np.array(found)


def grow(style, tris, p, scalp, solid, normals, ears, eye, rng):
    """The locks: rows of places down each, and which way its width goes there."""
    size = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) * scalp
    t = rng.choice(len(p), 30000, p=size / size.sum())
    a, b = np.sqrt(rng.random(len(t))), rng.random(len(t))
    spot = (np.stack([1 - a, a * (1 - b), a * b], 1)[:, :, None] * p[t]).sum(1)
    top = spot[:, 1].max()
    low = top - spot[:, 1].min()
    n, fringe = style["locks"], style["length"][0] < 0.15
    roots = spot[look.spread(spot * (1, 0.75, 1), np.arange(len(spot)), n)]          # fewer low down, where locks from above hang over them
    edge = spot[hairline(spot)]
    roots = np.concatenate([roots, edge])
    n, fine = len(roots), np.arange(len(roots)) >= n
    tree = cKDTree(solid)
    at = roots.copy()
    outward = unit(normals[tree.query(at, 6)[1]].mean(1))
    front = np.clip((-(roots[:, 2]) - 0.02) / 0.09, 0, 1)
    side = np.sign(roots[:, 0] - (style["part"] or 0) * (front > 0.1) + rng.normal(0, 0.006, n))
    layer = 0.003 + 0.012 * rng.random(n) * np.clip((roots[:, 1] - top + 0.75 * low) / (0.75 * low), 0.15, 1)     # the upper ones lie on top
    if style["part"] is None:
        comb = np.stack([0.35 * side * np.clip(np.abs(roots[:, 0]) / 0.06, 0, 1), np.full(n, -0.05), np.full(n, 1.0)], 1)
    else:
        aside = np.clip(front / 0.3, np.clip(np.abs(roots[:, 0]) / 0.06, 0, 1), 1)         # the parting ends at the crown
        comb = np.stack([side * (0.9 - 0.3 * (1 - front)) * aside, np.full(n, -0.45), 0.75 - 0.55 * front], 1)
        if fringe:                                          # short in front: a rough fringe, not a parting
            comb[:, 0] = comb[:, 0] * (1 - 0.65 * front)
            comb[:, 1] -= 0.5 * front
            comb[:, 2] -= 0.5 * front
    comb = unit(comb + rng.normal(0, style["mess"], (n, 3)))
    length = (style["length"][0] * front + style["length"][1] * (1 - front)) * rng.uniform(0.72, 1.12, n)
    length = np.where(roots[:, 1] < top - 0.6 * low, length * 0.75, length)
    if fringe:                                              # uneven, down to about the brows
        above = roots[:, 1] - eye[1] - 0.018
        length = np.where((front > 0.5) & (np.abs(roots[:, 0]) < 0.06), np.minimum(length, np.maximum(0.035, above * rng.uniform(0.75, 1.15, n))), length)
    rows = int(np.ceil(length.max() / STEP)) + 1
    reach = length / (rows - 1)
    going = unit(outward * style["lift"] + comb)
    at = at - outward * 0.002
    line, wide = [at.copy()], [np.cross(outward, going)]
    phase, turn = rng.uniform(0, 6.3, n), rng.uniform(16, 30, n)
    for r in range(1, rows):
        gone = r * reach
        pull = style["fall"] * np.clip(gone / 0.05, 0, 3)
        if style["part"] is None:                           # combed back: it hangs only from behind the ears on
            pull *= np.clip((at[:, 2] - eye[2] - 0.07) / 0.05, 0.04, 1)
            going = unit(going + np.where(at[:, 2] < eye[2] + 0.10, 0.35, 0)[:, None] * np.array([0, 0, 1.0]))
        going = unit(going + pull[:, None] * np.array([0, -1.0, 0]) + 0.35 * comb * np.exp(-gone / 0.06)[:, None])
        at = at + going * reach[:, None]
        for _ in range(3):                                  # out of the head, neck and shoulders, and off the face
            d, k = tree.query(at, 8)
            m = unit(normals[k].mean(1))
            over = ((at[:, None] - solid[k]) * normals[k]).sum(2).mean(1)
            need = np.minimum(layer, 0.003 + 0.4 * gone)
            for ear in ears:                                # over them, not through
                need = need + style["ears"] * np.exp(-((at - ear) ** 2).sum(1) / 0.045 ** 2) * np.clip(gone / 0.05, 0, 1)
            at += m * np.clip(need - over, 0, 0.005)[:, None]
            face = (at[:, 2] < eye[2] + 0.055) & (at[:, 1] < eye[1] + (0.008 if fringe else 0.045)) & (at[:, 1] > eye[1] - 0.16)
            clear = 0.062 + 0.12 * np.clip(at[:, 2] - eye[2], -0.05, 0.05)
            s = np.where(at[:, 0] >= 0, 1, -1)
            at[:, 0] = np.where(face & (np.abs(at[:, 0]) < clear), s * (0.5 * np.abs(at[:, 0]) + 0.5 * clear), at[:, 0])
        going = unit(0.6 * going + 0.4 * unit(at - line[-1]))
        m = unit(normals[tree.query(at, 5)[1]].mean(1))
        away = unit(at * (1, 0, 1) - np.array([0, 0, solid[:, 2].mean()]) * (0, 0, 1))
        across = unit(np.cross(unit(m + away), going))
        line.append(at.copy())
        wide.append(across)
    line, wide = np.array(line), np.array(wide)
    down = np.arange(rows)[:, None] * reach[None]
    sway = style["wave"] * np.sin(phase + turn * down) * np.clip(down / 0.08, 0, 1)
    return line + unit(wide) * sway[:, :, None], unit(wide), fine


def main(folder, base):
    path = os.path.join(folder, "Look.xml")
    with open(path, encoding="utf-8") as fh:
        text = fh.read()
    sex = "male" if 'Base="Male"' in text else "female"
    text = "".join(x for x in text.splitlines(True) if not any('Mesh="Hair\\%s.cch"' % s["file"] in x or '<Hang Hair="%d"' % s["id"] in x for s in STYLES))
    pos, uv, parts = kit.read_model(os.path.join(folder, "Template.mwm"), tempfile.mkdtemp())[:3]
    region = look.scalp_region(Image.open(os.path.join(base, "skins", "young_african_%s.png" % sex)).convert("RGB"))
    tris = np.concatenate([np.asarray(i).reshape(-1, 3) for n, i in parts if n == "CC_Head_Skin"])
    middle = uv[tris].mean(1) * look.SIZE
    scalp = region[middle[:, 1].astype(int) % look.SIZE, middle[:, 0].astype(int) % look.SIZE] > 0.5
    body = np.concatenate([np.asarray(i).reshape(-1, 3) for n, i in parts if n in SOLID])
    p = pos[body]
    size = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1)
    near = p[:, :, 1].mean(1) > pos[tris][:, :, 1].max() - 0.62
    rng = np.random.default_rng(4)
    t = rng.choice(np.nonzero(near)[0], 60000, p=size[near] / size[near].sum())        # the body as many places, with their normals
    a, b = np.sqrt(rng.random(len(t))), rng.random(len(t))
    solid = (np.stack([1 - a, a * (1 - b), a * b], 1)[:, :, None] * p[t]).sum(1)
    normals = -unit(np.cross(p[t][:, 1] - p[t][:, 0], p[t][:, 2] - p[t][:, 0]))        # the game's triangles wind inwards
    head = uv[tris].reshape(-1, 2) * look.SIZE
    eye = pos[tris].reshape(-1, 3)[np.argmin(((head - (look.EYE[0], look.MIDDLE + look.EYE[1])) ** 2).sum(1))]
    solid, normals, ears = earless(solid, normals, eye)
    skin, ids, centre, _ = extras.ground(folder)
    light, mask = picture()
    os.makedirs(os.path.join(folder, "Hair"), exist_ok=True)
    light.save(os.path.join(folder, "Hair", "locks.png"), optimize=True)
    mask.save(os.path.join(folder, "Hair", "locks_mask.png"), optimize=True)
    mask.resize((512, 512), Image.LANCZOS).save(os.path.join(folder, "Hair", "locks_cover.png"), optimize=True)
    choices, hangs = [], []

    def tag(name, **a):
        return "\t<%s %s />\n" % (name, " ".join("%s=%s" % (k, quoteattr(str(x))) for k, x in a.items()))

    for style in STYLES:
        rng = np.random.default_rng(style["id"])
        line, wide, fine = grow(style, tris, pos[tris], scalp, solid, normals, ears, eye, rng)
        rows, n = line.shape[:2]
        half = rng.uniform(0.0075, 0.0125, n) * np.where(fine, 0.5, 1)
        if style["part"] is not None:                       # no broad ribbons over the forehead
            half *= np.interp(line[0, :, 2] - eye[2], (0.0, 0.05), (0.6, 1))
        along = np.linspace(0, 1, rows)
        shape = np.interp(along, (0, 0.15, 0.6, 1), (0.75, 1, 0.95, 0.6))
        at = np.stack([line - wide * (half * shape[:, None])[:, :, None], line + wide * (half * shape[:, None])[:, :, None]], 2)      # row, lock, side
        tile = rng.integers(TILES, size=n)
        turned = rng.random(n) < 0.5
        u = np.stack([(tile + np.where(turned, 0.98, 0.02)) / TILES, (tile + np.where(turned, 0.02, 0.98)) / TILES], 1)
        uvs = np.stack([np.broadcast_to(u[None], (rows, n, 2)), np.broadcast_to((0.004 + 0.992 * along)[:, None, None], (rows, n, 2))], 3)
        i = np.arange(rows * n * 2).reshape(rows, n, 2)
        q = np.stack([i[:-1, :, 0], i[:-1, :, 1], i[1:, :, 0], i[1:, :, 1]], -1).reshape(-1, 4)
        faces = np.concatenate([q[:, (0, 1, 2)], q[:, (1, 3, 2)]])
        corners = extras.tie(os.path.join(folder, "Hair", style["file"] + ".cch"), at.reshape(-1, 3), np.stack([faces, faces], 2), uvs.reshape(-1, 2), skin, ids, centre)
        print("  %-24s %d locks, %d triangles, %d vertices, y %.2f..%.2f" % (style["label"], n, len(faces), corners, at[..., 1].min(), at[..., 1].max()))
        choices.append(tag("Choice", Control="hair", Id=style["id"], Label=style["label"], Material="CC_Hair_Own_" + look.camel(style["file"]),
                           Mesh="Hair\\%s.cch" % style["file"], Picture="Hair\\locks.png", Mask="Hair\\locks_mask.png", Cover="Hair\\locks_cover.png", Undercoat=1))
        hangs.append(tag("Hang", Hair=style["id"], **(dict(zip(("Strands", "Links", "Top", "Loose", "Front"), style["hang"])) if style["hang"] else {"Strands": 0})))
    mark = '\t<Choice Control="brows"'
    k = text.index(mark)
    text = text[:k] + "".join(choices + hangs) + text[k:]
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(text)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

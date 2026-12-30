r"""Checks whether bodies fit the blocks they sit and lie in: cockpits, seats, beds, cryopods.

usage: python -I tools/clearance.py MOD OUT_FOLDER [--seats TEXT] [--worst N] [--plugin DLL] [--reuse] KIT:LABEL:VALUES[:HEEL/BALL|:suit|:ID+ID] ...

Bakes each body (KIT Female or Male, VALUES as tools/bake.ps1 takes them, or @PRESET; HEEL/BALL the sole it stands on, in cm, or the game's suit, or clothes of MOD), sits it in every block with the game's own
clips and this plugin (SE Offline), and finds where a block's surface runs inside it: each of some thousand places on the skin is
seen from the middle of its body part, and a surface in between is that far inside the body. The game's own character of the same sex, in
its suit, is measured alike: it sinks into cushions too, so what counts is how much deeper ours goes. "rests" is how much higher the lowest place of its
trunk is than the game's: ours should rest on the same seat. Prints the worst blocks per
body and writes all to OUT_FOLDER\clearance.csv. --seats keeps the blocks whose name has TEXT, --reuse takes the last run's
block models if they cover the blocks asked for, --plugin another build of the plugin than this repo's net48 one.
"""
import csv
import json
import os
import re
import shutil
import subprocess
import sys
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
PLUGIN = os.path.join(ROOT, "ClientPlugin", "bin", "Release", "net48", "CharacterCreator.dll")
OFFLINE = os.environ.get("SE_OFFLINE") or os.path.join(os.path.dirname(ROOT), "SE-Offline")
GAME = {"Female": "Default_Astronaut_Female", "Male": "Default_Astronaut"}
PLACES = 3000                       # on each skin
AREAS = (("head", ("Head", "Neck", "Helmet", "Eye")), ("arms", ("Upperarm", "Forearm", "Palm", "Collarbone", "RigL_", "RigR_")),
         ("legs", ("Thigh", "Calf")), ("feet", ("Foot",)), ("torso", ("",)))
PACK = ("Backpack",)                # what the game takes off in blocks without room for it


def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode:
        raise SystemExit("error: %s\n%s" % (cmd[1] if len(cmd) > 1 else cmd[0], (r.stderr or r.stdout).strip()[-1500:]))
    return r.stdout


def offline():
    for d, _, files in os.walk(OFFLINE):
        if "SEOffline.exe" in files and "Release" in d and os.sep + "obj" not in d:
            return os.path.join(d, "SEOffline.exe")
    raise SystemExit("error: no Release build of SE Offline in " + OFFLINE)


def stage(mod, bodies, work, plugin=PLUGIN):
    """A mod with one character per body, each with a model baked for it by this build of the plugin."""
    os.makedirs(os.path.join(work, "Data"))
    with open(os.path.join(mod, "Data", "Characters.sbc"), encoding="utf-8") as fh:
        text = fh.read()
    blocks = re.findall(r"\t\t<Character>.*?</Character>\n", text, re.S)

    def one(i):
        kit, _, values, sole = bodies[i]
        out = os.path.join(work, "b%d" % i, "body.mwm")
        run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "bake.ps1"), "-ModRoot", mod, "-Kit", kit, "-Out", out, "-Plugin", os.path.abspath(plugin)]
            + (["-Preset", values[1:]] if values.startswith("@") else ["-Values", values] if values else []) + (["-Suit"] if sole == "suit" else ["-Sole", sole] if "/" in sole else ["-Wear", sole.replace("+", ",")] if sole else []))
        block = next(b for b in blocks if "<SubtypeId>CC_%s</SubtypeId>" % kit in b)
        return re.sub(r"<Model>[^<]+", lambda m: "<Model>b%d\\body.mwm" % i, block.replace("CC_" + kit, "CC_Fit_%d" % i))

    with ThreadPoolExecutor(3) as pool:
        ours = list(pool.map(one, range(len(bodies))))
    head, tail = text[:text.index(blocks[0])], text[text.index(blocks[-1]) + len(blocks[-1]):]
    with open(os.path.join(work, "Data", "Characters.sbc"), "w", encoding="utf-8") as fh:
        fh.write(head + "".join(ours) + tail)


class Body:
    """A posed character: places on its skin, each with the bones it follows."""
    def __init__(self, folder):
        with open(os.path.join(folder, "character.json"), encoding="utf-8") as fh:
            info = json.load(fh)
        self.names = [b["name"] for b in info["bones"]]
        n = len(self.names)
        skin = np.array([b["skin"] for b in info["bones"]], np.float64).reshape(n, 4, 4)
        self.rest = np.array([b["absolute"] for b in info["bones"]], np.float64).reshape(n, 4, 4)[:, 3, :3]
        v = np.fromfile(os.path.join(folder, "character.bin"), np.float32).reshape(-1, 16)
        part = np.concatenate([np.full(p["count"], i) for i, p in enumerate(info["parts"])])
        name = [info["materials"][p["m"]]["name"] for p in info["parts"]]
        solid = np.array([not re.search("Hair|Lashes|Brows|EyeBrows", x) for x in name])
        self.pack = np.array([x in PACK for x in name])
        tri = v[:, :3].reshape(-1, 3, 3).astype(np.float64)
        area = np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1) * solid[part[::3]]
        rng = np.random.default_rng(1)
        t = rng.choice(len(tri), PLACES, p=area / area.sum())
        # a place anywhere in its triangle: the corners are posed each by its own bones, then blended
        r = np.sqrt(rng.random(PLACES))
        q = rng.random(PLACES)
        self.share = np.stack([1 - r, r * (1 - q), r * q], 1)
        corners = v[3 * t[:, None] + np.arange(3)]
        self.is_pack = self.pack[part[3 * t]]
        self.height = tri[solid[part[::3]]][:, :, 1].max()
        self.at = np.concatenate([corners[:, :, :3], np.ones((PLACES, 3, 1))], 2).astype(np.float64)
        self.bones, w = corners[:, :, 8:12].astype(int), corners[:, :, 12:16].astype(np.float64)
        self.weights = w / w.sum(2, keepdims=True)
        most = np.arange(PLACES), self.share.argmax(1)      # the nearest corner says which body part it is
        self.main = self.bones[most][np.arange(PLACES), w[most].argmax(1)]
        self.skin = skin
        self.poses = np.fromfile(os.path.join(folder, "poses.bin"), np.float32).reshape(-1, n, 4, 4).astype(np.float64)
        self.clips, at = {}, 0
        for c in info["clips"]:
            self.clips[c["name"]] = (at, len(c["times"]))
            at += len(c["times"])
        self.area = np.array([next(i for i, (_, keys) in enumerate(AREAS) if any(k in x for k in keys)) for x in self.names])[self.main]

    def posed(self, clip, when):
        """The places, and what each is seen from: the middle of its body part, level with it."""
        at, n = self.clips[clip]
        pose = self.poses[at + min(n - 1, int(n * when))]
        m = self.skin @ pose
        posed = sum(self.weights[:, :, k, None] * np.einsum("nci,ncij->ncj", self.at, m[self.bones[:, :, k]])[:, :, :3] for k in range(4))
        out = (self.share[:, :, None] * posed).sum(1)
        joints = pose[:, 3, :3]
        a = joints[self.main]
        child = {"SE_Rig%s%s" % (s, x): "SE_Rig%s%s" % (s, y) for s in "LR" for x, y in (("Thigh", "Calf"), ("Calf", "Foot"), ("Upperarm", "Forearm1"))}
        child.update({"SE_RigPelvis": "SE_RigSpine3", "SE_RigSpine1": "SE_RigSpine3", "SE_RigSpine2": "SE_RigSpine4", "SE_RigSpine3": "SE_RigRibcage", "SE_RigSpine4": "SE_RigNeck", "SE_RigRibcage": "SE_RigNeck"})
        end = np.array([self.names.index(child[x]) if child.get(x) in self.names else i for i, x in enumerate(self.names)])
        b = joints[end[self.main]]
        d = b - a
        f = np.clip(((out - a) * d).sum(1) / np.maximum((d * d).sum(1), 1e-9), 0, 1)
        f[(d * d).sum(1) < 1e-8] = 0
        pivot = a + d * f[:, None]
        for bone in np.unique(self.main):                   # the joints lie off the middle, the spine's near the back
            k = self.main == bone
            pivot[k] += (out[k] - pivot[k]).mean(0)
        return out, pivot


def inside(pivot, skin, tris):
    """How far inside each place a surface runs: the distance from the skin back to the surface nearest its pivot; 0 for none."""
    low, high = np.minimum(pivot, skin).min(0) - 0.01, np.maximum(pivot, skin).max(0) + 0.01
    near = tris[((tris.max(1) >= low) & (tris.min(1) <= high)).all(1)]
    depth = np.zeros(len(skin))
    ray = skin - pivot
    length = np.linalg.norm(ray, axis=1)
    if not len(near):
        return depth
    t_low, t_high = near.min(1), near.max(1)
    e1, e2 = near[:, 1] - near[:, 0], near[:, 2] - near[:, 0]
    order = np.lexsort((np.round(skin[:, 1], 1), np.round(skin[:, 0], 1), np.round(skin[:, 2], 1)))
    for chunk in np.array_split(order, max(1, len(order) // 40)):
        o, r = pivot[chunk], ray[chunk]
        lo, hi = np.minimum(o, skin[chunk]).min(0), np.maximum(o, skin[chunk]).max(0)
        k = np.nonzero(((t_high >= lo) & (t_low <= hi)).all(1))[0]
        if not len(k):
            continue
        h = np.cross(r[:, None], e2[k][None])
        det = (e1[k][None] * h).sum(2)
        with np.errstate(all="ignore"):
            inv = 1 / det
            s = o[:, None] - near[k, 0][None]
            u = (s * h).sum(2) * inv
            q = np.cross(s, e1[k][None])
            v = (r[:, None] * q).sum(2) * inv
            t = (e2[k][None] * q).sum(2) * inv
            hit = (np.abs(det) > 1e-14) & (u >= 0) & (v >= 0) & (u + v <= 1) & (t > 0.02) & (t < 1)
        first = np.where(hit, t, 1).min(1)
        depth[chunk] = (1 - first) * length[chunk]
    return depth


def measure(job):
    folder, who, seats, models = job
    body = Body(folder)
    with open(os.path.join(models, "models.json"), encoding="utf-8") as fh:
        info = json.load(fh)
    data = np.memmap(os.path.join(models, "models.bin"), np.float32, "r").reshape(-1, 8)
    rows = {}
    for key, seat in seats.items():
        block = info["blocks"].get(key)
        clip = seat["clip"].get(who)
        if not block or not clip or clip not in body.clips:
            continue
        tris = np.concatenate([np.asarray(data[p["first"]:p["first"] + p["count"], :3]) for p in block["parts"]
                               if "DECAL" not in info["materials"][p["m"]]["technique"]]).reshape(-1, 3, 3).astype(np.float64)
        place = np.array(seat["character"] or np.eye(4).ravel()).reshape(4, 4)
        found, low = np.zeros(PLACES), 9.0
        for when in (0.0, 0.5):
            skin, pivot = body.posed(clip, when)
            low = min(low, float(np.percentile((skin @ place[:3, :3] + place[3, :3])[(body.area == len(AREAS) - 1) & ~body.is_pack, 1], 2)))
            found = np.maximum(found, inside(pivot @ place[:3, :3] + place[3, :3], skin @ place[:3, :3] + place[3, :3], tris))
        if not seat["backpack"]:
            found[body.is_pack] = 0
        rows[key] = [(float(np.percentile(found[body.area == a], 99)) if (body.area == a).any() else 0.0) for a in range(len(AREAS))] + [low]
    return body.height, rows


def main(mod, out, text, worst, plugin, reuse, bodies):
    mod, out = os.path.abspath(mod), os.path.abspath(out)
    exe = offline()
    scratch = os.path.join(out, "clearance_work")           # all that is ever deleted lies in here
    for what, path in (("MOD", mod), ("the plugin", plugin)):
        real, root = (os.path.normcase(os.path.realpath(x)) for x in (path, scratch))
        if (real + os.sep).startswith(root + os.sep):
            raise SystemExit("error: %s is in %s, where this deletes files; choose another OUT_FOLDER" % (what, scratch))
    work = os.path.join(scratch, "mod")
    shutil.rmtree(work, ignore_errors=True)
    os.makedirs(work)
    stage(mod, bodies, work, plugin)
    who = ["CC_Fit_%d" % i for i in range(len(bodies))]
    games = sorted({GAME[b[0]] for b in bodies})
    seats_file, models = os.path.join(scratch, "seats.json"), os.path.join(scratch, "models")
    run([exe, "dump-seats", seats_file, "--mod", work] + [x for w in who + games for x in ("--character", w)])
    with open(seats_file, encoding="utf-8") as fh:
        seats = {k: s for k, s in json.load(fh).items() if text.lower() in k.lower()}
    if not seats:
        raise SystemExit("error: no block's name has %r in it" % text)
    asked = os.path.join(models, "asked.json")              # the blocks the models were read for: some have none
    if reuse and os.path.exists(asked):
        with open(asked, encoding="utf-8") as fh:
            reuse = set(seats) <= set(json.load(fh))
    else:
        reuse = False
    if not reuse:
        shutil.rmtree(models, ignore_errors=True)
        run([exe, "dump-models", models] + list(seats))
        with open(asked, "w", encoding="utf-8") as fh:
            json.dump(sorted(seats), fh)

    def pose(w):
        clips = sorted({s["clip"][w] for s in seats.values() if s["clip"].get(w)})
        folder = os.path.join(scratch, w)
        shutil.rmtree(folder, ignore_errors=True)
        run([exe, "dump-character", w, folder, "--mod", work, "--plugin", os.path.abspath(plugin), "--var", "sitting=1"] + [x for c in clips for x in ("--clip", c)])
        return folder

    with ThreadPoolExecutor(3) as pool:
        folders = list(pool.map(pose, who + games))
    with ProcessPoolExecutor(min(6, len(folders))) as pool:
        found = dict(zip(who + games, pool.map(measure, [(f, w, seats, models) for f, w in zip(folders, who + games)])))
    names = [a for a, _ in AREAS]
    with open(os.path.join(out, "clearance.csv"), "w", newline="", encoding="utf-8") as fh:
        table = csv.writer(fh)
        table.writerow(["body", "block"] + ["%s cm" % a for a in names] + ["%s more than the game's" % a for a in names] + ["rests cm higher"])
        for (kit, label, _, _), w in zip(bodies, who):
            height, rows = found[w]
            base = found[GAME[kit]][1]
            order, rests = [], []
            for key, (*depth, low) in rows.items():
                more = [d - b for d, b in zip(depth, base[key])]
                rests.append((low - base[key][-1], key))
                table.writerow([label, key] + ["%.1f" % (100 * d) for d in depth] + ["%.1f" % (100 * m) for m in more] + ["%.1f" % (100 * rests[-1][0])])
                order.append((max(more), key, depth, more))
            if not order:
                print("%s: none of the %d blocks could be measured" % (label, len(seats)))
                continue
            order.sort(reverse=True)
            rests.sort()
            print("%s: %.2f m tall (the game's %.2f); over 3 cm deeper than the game's in %d of %d blocks" % (
                label, height, found[GAME[kit]][0], sum(o[0] > 0.03 for o in order), len(order)))
            print("  rests against the game's: lowest %.0f cm (%s), middle %.0f, highest %.0f (%s)" % (
                100 * rests[0][0], rests[0][1], 100 * rests[len(rests) // 2][0], 100 * rests[-1][0], rests[-1][1]))
            for m, key, depth, more in order[:worst]:
                print("  %-44s %s" % (key, "  ".join("%s %.0f (+%.0f)" % (names[a], 100 * depth[a], 100 * more[a]) for a in np.argsort(more)[::-1][:3] if more[a] > 0.01)))


if __name__ == "__main__":
    args = sys.argv[1:]
    opts = {"--seats": "", "--worst": "8", "--plugin": PLUGIN}
    for o in opts:
        if o in args:
            i = args.index(o)
            opts[o] = args[i + 1]
            del args[i:i + 2]
    again = "--reuse" in args
    args = [a for a in args if a != "--reuse"]
    if len(args) < 3 or any(a.count(":") < 2 for a in args[2:]):
        raise SystemExit(__doc__)
    main(args[0], args[1], opts["--seats"], int(opts["--worst"]), opts["--plugin"], again, [tuple((a + ":").split(":")[:4]) for a in args[2:]])

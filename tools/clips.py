r"""Makes the clips a character without the space suit moves with, from freely licensed ones (CC0) made for another skeleton.

usage: python -I tools/clips.py SOURCE OUT.bin [--report]

SOURCE holds the .glb clips of Mesh2Motion (https://github.com/Mesh2Motion/mesh2motion-app, static/assets/human/animations).
Each is turned onto the game's skeleton and stands in for one of the game's clips (CLIPS), so it is given that clip's length,
puts the left foot forward at the same moment and covers the same ground: the game goes on mixing directions and speeds as it
does. The game's clips are read from the installed game to measure that and nothing of them is stored: the plugin takes what a
clip here doesn't say (the places of the joints, the helmet, the places for tools) from the game's own when it loads them.

OUT.bin, little-endian: int32 0x504C4343, int32 clips; per clip: string file of the game's clip, below Models\Characters\Animations
and without .mwm; float32 seconds; int32 frames F, int32 bones B; F x (float32 x, y, z): the pelvis' place; per bone: string name,
F x (4 x int16 / 32767: its rotation from its parent, x y z w). Strings are .NET BinaryWriter strings.
"""
import json
import os
import struct
import subprocess
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
RATE = 30                   # frames a second
REACH = 0.985               # of a leg's length: a foot further off than this pulls the hips down
SOFT = 0.955, 0.992         # ... from here on a leg stretches ever less, up to there: a knee that locks would snap
STAND = 0.995               # ... and this straight when standing
ARMS = 9, 6                 # degrees: how much closer to the body arms hang when standing, women's and men's
STAGGER = 0.4               # how much of a standing clip's step from one foot to the other stays
TURN = np.diag([-1.0, 1.0, -1.0])       # theirs face +z, the game's -z

# the game's clip ("Female\" ones are the women's): theirs, the one its feet come from, and for standing how far apart the
# feet are, for the hips' width (None: it walks). Their runs and crouches
# stoop more than the game's, and their steps back and sideways slide: there the game's stay, and the plugin straightens them.
CLIPS = {
    r"Female\idle": ("idle-subtle", "idle-subtle", 0.75),
    r"idle": ("idle-subtle", "idle-subtle", 1.05),
    r"Female\walk": ("walk-female", "walk-relaxed", None),
    r"walk": ("walk-relaxed", "walk-relaxed", None),
}
FINGERS = [("Thumb", "thumb"), ("Index", "index"), ("Middle", "middle"), ("Ring", "ring"), ("Little", "pinky")]


# ---------------------------------------------------------------- reading theirs

def decode(b, count, stride):
    """EXT_meshopt_compression, mode ATTRIBUTES, as the extension's specification describes it."""
    if b[0] != 0xA0:
        raise SystemExit("error: not a meshopt attribute stream")
    base = np.frombuffer(b[len(b) - stride:], "u1").astype(int).copy()
    out = np.zeros((count, stride), "u1")
    o, block = 1, min((8192 // stride) & ~15, 256)
    for first in range(0, count, block):
        n = min(block, count - first)
        groups = (n + 15) // 16
        for k in range(stride):
            head = b[o:o + (groups + 3) // 4]
            o += len(head)
            d = np.zeros(groups * 16, int)
            for g in range(groups):
                mode = (head[g // 4] >> (2 * (g % 4))) & 3
                if mode == 3:
                    d[g * 16:g * 16 + 16] = np.frombuffer(b[o:o + 16], "u1")
                    o += 16
                elif mode:
                    bits = 2 * mode
                    per, top = 8 // bits, (1 << bits) - 1
                    raw = b[o:o + 16 // per]
                    o += len(raw)
                    for i in range(16):
                        v = (raw[i // per] >> (8 - bits * (i % per + 1))) & top
                        if v == top:
                            v = b[o]
                            o += 1
                        d[g * 16 + i] = v
            d = d[:n]
            c = (base[k] + np.cumsum(np.where(d & 1, -(d >> 1) - 1, d >> 1))) & 255
            out[first:first + n, k] = c
            base[k] = c[-1]
    return out.tobytes()


def unfilter(b, kind):
    if kind in (None, "NONE"):
        return b
    if kind == "EXPONENTIAL":
        v = np.frombuffer(b, "<i4")
        return np.ldexp(((v << 8) >> 8).astype(float), v >> 24).astype("<f4").tobytes()
    if kind == "QUATERNION":
        v = np.frombuffer(b, "<i2").reshape(-1, 4).astype(float)
        last = v[:, 3].astype(int)
        x = v[:, :3] / ((last | 3)[:, None] * np.sqrt(2))
        r, i = np.zeros((len(v), 4)), np.arange(len(v))
        r[i, last & 3] = np.sqrt(np.maximum(0, 1 - (x ** 2).sum(1)))
        for k in range(3):
            r[i, ((last & 3) + k + 1) % 4] = x[:, k]
        return np.round(r * 32767).astype("<i2").tobytes()
    raise SystemExit("error: unknown filter " + kind)


class Theirs:
    """One of their clips: world rotations since the rest pose (T) and joint places, facing the game's way."""

    def __init__(self, path):
        b = open(path, "rb").read()
        n, = struct.unpack_from("<I", b, 12)
        g, data = json.loads(b[20:20 + n]), b[28 + n:]
        kinds = {5120: ("i1", 127), 5121: ("u1", 255), 5122: ("<i2", 32767), 5123: ("<u2", 65535), 5125: ("<u4", 1), 5126: ("<f4", 1)}
        views = {}

        def view(k):
            if k not in views:
                v = g["bufferViews"][k]
                e = v.get("extensions", {}).get("EXT_meshopt_compression")
                if e:
                    if e["mode"] != "ATTRIBUTES":
                        raise SystemExit("error: %s: mode %s" % (path, e["mode"]))
                    o = e.get("byteOffset", 0)
                    views[k] = unfilter(decode(data[o:o + e["byteLength"]], e["count"], e["byteStride"]), e.get("filter")), e["byteStride"]
                else:
                    o = v.get("byteOffset", 0)
                    views[k] = data[o:o + v["byteLength"]], v.get("byteStride")
            return views[k]

        def values(i):
            a = g["accessors"][i]
            t, full = kinds[a["componentType"]]
            c = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[a["type"]]
            raw, stride = view(a["bufferView"])
            r = np.ndarray((a["count"], c), t, raw, a.get("byteOffset", 0), (stride or c * np.dtype(t).itemsize, np.dtype(t).itemsize))
            return r.astype(float) / (full if a.get("normalized") else 1)

        self.nodes = g["nodes"]
        self.index = {x.get("name"): i for i, x in enumerate(self.nodes)}
        self.parent = {c: i for i, x in enumerate(self.nodes) for c in x.get("children", [])}
        anim, self.keys, self.seconds = g["animations"][0], {}, 0
        for c in anim["channels"]:
            s = anim["samplers"][c["sampler"]]
            t = values(s["input"])[:, 0]
            self.keys[c["target"]["node"], c["target"]["path"]] = t, values(s["output"])
            self.seconds = max(self.seconds, t[-1])
        self.rest_r, self.rest_p = self.world(None)

    def world(self, times):
        """World rotations (F, 3, 3) and places (F, 3) by name; times None: the rest pose, one frame."""
        n = 1 if times is None else len(times)
        done = {}

        def of(i, kind, default):
            if times is not None and (i, kind) in self.keys:
                t, v = self.keys[i, kind]
                return lerp(t, v, times, kind == "rotation")
            return np.repeat(np.array(self.nodes[i].get(kind, default), float)[None], n, 0)

        def go(i):
            if i not in done:
                r, p = matrices(of(i, "rotation", [0, 0, 0, 1])), of(i, "translation", [0, 0, 0])
                if i in self.parent:
                    pr, pp = go(self.parent[i])
                    p = pp + np.einsum("nij,nj->ni", pr, p)
                    r = pr @ r
                done[i] = r, p
            return done[i]
        for i in range(len(self.nodes)):
            go(i)
        names = {x.get("name"): i for i, x in enumerate(self.nodes) if x.get("name")}
        return {k: TURN @ done[i][0] @ TURN for k, i in names.items()}, {k: done[i][1] @ TURN for k, i in names.items()}

    def turned(self, times):
        r, p = self.world(times)
        return {k: r[k] @ np.swapaxes(self.rest_r[k], 1, 2) for k in r}, p


# ---------------------------------------------------------------- mathematics

def matrices(q):
    q = q / np.linalg.norm(q, axis=-1, keepdims=True)
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                     2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                     2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1).reshape(q.shape[:-1] + (3, 3))


def quaternions(m):
    """x y z w of rotation matrices (F, 3, 3), each near the one before it."""
    k = np.stack([np.stack([m[:, 0, 0] - m[:, 1, 1] - m[:, 2, 2], m[:, 0, 1] + m[:, 1, 0], m[:, 0, 2] + m[:, 2, 0], m[:, 2, 1] - m[:, 1, 2]], -1),
                  np.stack([m[:, 0, 1] + m[:, 1, 0], m[:, 1, 1] - m[:, 0, 0] - m[:, 2, 2], m[:, 1, 2] + m[:, 2, 1], m[:, 0, 2] - m[:, 2, 0]], -1),
                  np.stack([m[:, 0, 2] + m[:, 2, 0], m[:, 1, 2] + m[:, 2, 1], m[:, 2, 2] - m[:, 0, 0] - m[:, 1, 1], m[:, 1, 0] - m[:, 0, 1]], -1),
                  np.stack([m[:, 2, 1] - m[:, 1, 2], m[:, 0, 2] - m[:, 2, 0], m[:, 1, 0] - m[:, 0, 1], m[:, 0, 0] + m[:, 1, 1] + m[:, 2, 2]], -1)], 1)
    q = np.linalg.eigh(k)[1][:, :, -1]
    for i in range(1, len(q)):
        if q[i] @ q[i - 1] < 0:
            q[i] = -q[i]
    return q


def lerp(t, v, times, turn):
    j = np.clip(np.searchsorted(t, times), 1, max(len(t) - 1, 1))
    if len(t) == 1:
        return np.repeat(v[:1], len(times), 0)
    f = np.clip((times - t[j - 1]) / np.maximum(t[j] - t[j - 1], 1e-9), 0, 1)[:, None]
    a, b = v[j - 1], v[j]
    if turn:
        b = np.where((a * b).sum(1, keepdims=True) < 0, -b, b)
    r = a * (1 - f) + b * f
    return r / np.linalg.norm(r, axis=1, keepdims=True) if turn else r


def halfway(a, b, f=0.5):
    """Between two rotations (F, 3, 3)."""
    qa, qb = quaternions(a), quaternions(b)
    qb = np.where((qa * qb).sum(1, keepdims=True) < 0, -qb, qb)
    return matrices(qa * (1 - f) + qb * f)


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def swing(a, b):
    """The smallest turn from direction a to b (each (F, 3) or (3,))."""
    a, b = np.broadcast_arrays(unit(np.atleast_2d(a)), unit(np.atleast_2d(b)))
    v, c = np.cross(a, b), (a * b).sum(1)
    k = np.zeros((len(a), 3, 3))
    k[:, 0, 1], k[:, 0, 2], k[:, 1, 0], k[:, 1, 2], k[:, 2, 0], k[:, 2, 1] = -v[:, 2], v[:, 1], v[:, 2], -v[:, 0], -v[:, 1], v[:, 0]
    return np.eye(3) + k + k @ k / (1 + c)[:, None, None]


def yaw(turned):
    """How far it is turned to the left on average, in radians."""
    ahead = turned[:, :, 2].mean(0)
    return np.arctan2(ahead[0], ahead[2])


def about_y(angle):
    c, s = np.cos(angle), np.sin(angle)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def frame(along, side):
    x = unit(np.asarray(along, float))
    z = unit(np.cross(x, side))
    return np.stack([x, np.cross(z, x), z], -1)


# ---------------------------------------------------------------- reading the game's

def text(b, o):
    n = s = 0
    while True:
        c = b[o]
        o += 1
        n |= (c & 127) << s
        s += 7
        if c < 128:
            return b[o:o + n].decode("utf-8"), o + n


class Game:
    """The game's two skeletons and the clips named in CLIPS, through its own reader (tools/clipdump.ps1)."""

    def __init__(self, names):
        with tempfile.TemporaryDirectory() as tmp:
            out = os.path.join(tmp, "game.bin")
            r = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "clipdump.ps1"),
                                "-Out", out, "-Names", ";".join(names)], capture_output=True, text=True)
            if r.returncode:
                raise SystemExit("error: clipdump failed: " + (r.stderr or r.stdout).strip())
            b = open(out, "rb").read()
        o, self.skeletons, self.clips = 0, {}, {}
        for female in (True, False):
            n, = struct.unpack_from("<i", b, o)
            o, bones = o + 4, []
            for _ in range(n):
                name, o = text(b, o)
                parent, = struct.unpack_from("<i", b, o)
                m = np.frombuffer(b, "<f4", 16, o + 4).reshape(4, 4).astype(float)
                o += 68
                bones.append((name, parent, m[:3, :3].T, m[3, :3]))
            self.skeletons[female] = bones
        for name in names:
            seconds, n = struct.unpack_from("<di", b, o)
            o, bones = o + 12, {}
            for _ in range(n):
                bone, o = text(b, o)
                k, = struct.unpack_from("<i", b, o)
                bones[bone] = np.frombuffer(b, [("t", "<f8"), ("q", "<f4", 4), ("p", "<f4", 3)], k, o + 4)
                o += 4 + k * 36
            self.clips[name] = seconds, bones

    def pose(self, female, clip, count):
        seconds, keys = clip if clip else (1, {})
        times, done = np.arange(count) * seconds / count, []
        for name, parent, r, p in self.skeletons[female]:
            k = keys.get(name)
            if k is not None and len(k):
                r, p = matrices(lerp(k["t"], k["q"].astype(float), times, True)), lerp(k["t"], k["p"].astype(float), times, False)
            else:
                r, p = np.repeat(r[None], count, 0), np.repeat(p[None], count, 0)
            if parent >= 0:
                pr, pp = done[parent]
                r, p = pr @ r, pp + np.einsum("nij,nj->ni", pr, p)
            done.append((r, p))
        return {b[0]: d for b, d in zip(self.skeletons[female], done)}


# ---------------------------------------------------------------- from one to the other

def ground(toes, ankles, seconds):
    """How fast the ground goes by under the ball of a foot that stands on it (x, z), and when (0 to 1) the left foot is furthest ahead."""
    speeds = []
    for f in toes:
        v = (np.roll(f, -1, 0) - np.roll(f, 1, 0)) * len(f) / (2 * seconds)
        speeds.append(v[f[:, 1] < f[:, 1].min() + 0.012])
    v = np.median(np.concatenate(speeds)[:, [0, 2]], 0)
    along = (ankles[0] - ankles[1])[:, [0, 2]] @ -unit(v)
    wave = np.exp(-2j * np.pi * np.arange(len(along)) / len(along)) @ along      # its first harmonic: steadier than the peak
    return v, (-np.angle(wave) / (2 * np.pi)) % 1


def stepping(ball, ankle, way, speed):
    """What to add to a foot's place along way, so that it goes by at speed for as long as it stands on the ground."""
    n = len(ball)
    stands = (ball[:, 1] < ball[:, 1].min() + 0.02) | (ankle[:, 1] < ankle[:, 1].min() + 0.012)
    # the longest stretch of time it stands, over the clip's end too
    best, first = 0, 0
    for i in range(n):
        k = 0
        while k < n and stands[(i + k) % n]:
            k += 1
        if k > best:
            best, first = k, i
    along = np.roll(ball @ way, -first)
    at = np.arange(best) / n
    flat = -speed * at
    flat += along[:best].mean() - flat.mean()
    add = np.empty(n)
    add[:best] = flat - along[:best]
    # and off the ground from the one end to the other, as smoothly as it arrives
    a, b = add[best - 1], add[0]
    da, db = add[best - 1] - add[best - 3], add[2] - add[0]
    f, m = (np.arange(best, n) - best + 1) / (n - best + 1), (n - best + 1) / 2
    add[best:] = (2 * f ** 3 - 3 * f ** 2 + 1) * a + (f ** 3 - 2 * f ** 2 + f) * m * da + (3 * f ** 2 - 2 * f ** 3) * b + (f ** 3 - f ** 2) * m * db
    return np.roll(add, first), best / n


def transfer(game, name, theirs, walker, wide, report):
    walks = wide is None
    female = name.startswith("Female")
    old = game.clips[name]
    bind = {k: (r[0], p[0]) for k, (r, p) in game.pose(female, None, 1).items()}
    rest = {k: p[0] for k, p in theirs.rest_p.items()}
    seconds = old[0] if walks else theirs.seconds
    count = max(2, int(round(seconds * RATE)))
    even = np.arange(60) / 60

    def sampled(clip, when):
        """A clip's frames, its left foot furthest ahead at when."""
        share = np.arange(count) / count
        if walks:
            _, p = clip.world(even * clip.seconds)
            share = (share + ground([p["ball_l"], p["ball_r"]], [p["foot_l"], p["foot_r"]], seconds)[1] - when) % 1
        return clip.turned(share * clip.seconds)

    want, when, have = None, 0, None
    if walks:
        there = game.pose(female, old, 60)
        want, when = ground([there["SE_Rig%sR_Foot_tip1" % s][1] for s in "LR"], [there["SE_Rig%sFoot" % s][1] for s in "LR"], seconds)
        _, p = walker.world(even * walker.seconds)
        have, _ = ground([p["ball_l"], p["ball_r"]], [p["foot_l"], p["foot_r"]], seconds)
    turn, place = sampled(theirs, when)
    if walker is not theirs:
        steps = sampled(walker, when)
        for t in ("_l", "_r"):
            for k in ("thigh", "calf", "foot", "ball"):
                turn[k + t], place[k + t] = steps[0][k + t], steps[1][k + t]

    # they look a little down: on average level instead, half of it from the neck
    ahead = turn["head"][:, :, 2].mean(0)
    pitch = np.arctan2(ahead[1], np.hypot(ahead[0], ahead[2]))
    side = unit(turn["head"][:, :, 0].mean(0))
    for k, share in (("head", 1), ("neck_01", 0.5)):
        turn[k] = matrices(np.append(side * np.sin(pitch * share / 2), np.cos(pitch * share / 2))) @ turn[k]
    if not walks:
        # they stand turned to one side, one foot ahead: square the body, and the head to the front
        square = about_y(-yaw(turn["pelvis"]))
        turn = {k: square @ v for k, v in turn.items()}
        front = about_y(-yaw(turn["head"]))
        turn["head"], turn["neck_01"] = front @ turn["head"], halfway(np.repeat(np.eye(3)[None], count, 0), np.repeat(front[None], count, 0)) @ turn["neck_01"]
        for t, sign in (("_l", 1), ("_r", -1)):
            a = np.radians(ARMS[0 if female else 1]) * sign
            inward = np.array([[np.cos(a), -np.sin(a), 0], [np.sin(a), np.cos(a), 0], [0, 0, 1]])
            for k in turn:
                if k and k.endswith(t) and not k.startswith(("thigh", "calf", "foot", "ball", "clavicle")):
                    turn[k] = inward @ turn[k]

    thigh, calf, foot = ("SE_Rig%sThigh", "SE_Rig%sCalf", "SE_Rig%sFoot")
    long = sum(np.linalg.norm(bind[a % "L"][1] - bind[b % "L"][1]) for a, b in ((thigh, calf), (calf, foot)))
    scale = long / (np.linalg.norm(rest["thigh_l"] - rest["calf_l"]) + np.linalg.norm(rest["calf_l"] - rest["foot_l"]))
    stretch, most = 1.0, 0
    if walks:
        speed, way = np.linalg.norm(want), np.append(-unit(want), 0)[[0, 2, 1]]
        stretch = min(1.5, speed / (np.linalg.norm(have) * scale))
    world = {}

    def put(bone, turned, align=None):
        world[bone] = turned @ (np.eye(3) if align is None else align) @ bind[bone][0]

    pelvis = "SE_RigPelvis"
    put(pelvis, turn["pelvis"])
    put("SE_RigSpine1", halfway(turn["pelvis"], turn["spine_01"]))
    put("SE_RigSpine2", turn["spine_01"])
    put("SE_RigSpine3", turn["spine_02"])
    put("SE_RigSpine4", halfway(turn["spine_02"], turn["spine_03"]))
    put("SE_RigRibcage", turn["spine_03"])
    put("SE_RigNeck", turn["neck_01"])
    put("SE_RigHead", turn["head"])
    at = {pelvis: bind[pelvis][1] + (place["pelvis"] - rest["pelvis"]) * scale}
    if not walks:       # over the middle of the feet, swaying as theirs does
        at[pelvis][:, [0, 2]] += bind[pelvis][1][[0, 2]] - at[pelvis][:, [0, 2]].mean(0)
    for s, t in (("L", "_l"), ("R", "_r")):
        put("SE_Rig%sCollarbone" % s, turn["clavicle" + t])
        arm = {k: "SE_Rig%s%s" % (s, k) for k in ("Upperarm", "Forearm1", "Forearm2", "Forearm3", "Palm")}
        for mine, his, end, his_end in (("Upperarm", "upperarm", "Forearm1", "lowerarm"), ("Forearm1", "lowerarm", "Palm", "hand")):
            put(arm[mine], turn[his + t], swing(bind[arm[end]][1] - bind[arm[mine]][1], rest[his_end + t] - rest[his + t])[0])
        knuckle = "SE_Rig%s_%s_%d"
        across = bind[knuckle % (s, "Little", 1)][1] - bind[knuckle % (s, "Index", 1)][1]
        his_across = rest["pinky_01" + t] - rest["index_01" + t]
        hand = frame(rest["middle_01" + t] - rest["hand" + t], his_across) \
            @ frame(bind[knuckle % (s, "Middle", 1)][1] - bind[arm["Palm"]][1], across).T
        put(arm["Palm"], turn["hand" + t], hand)
        # the forearm's twist, a third and two thirds of the hand's
        local = np.swapaxes(world[arm["Forearm1"]], 1, 2) @ world[arm["Palm"]]
        still = bind[arm["Forearm1"]][0].T @ bind[arm["Palm"]][0]
        axis = unit(bind[arm["Forearm1"]][0].T @ (bind[arm["Palm"]][1] - bind[arm["Forearm1"]][1]))
        q = quaternions(local @ still.T)
        angle = 2 * np.arctan2(q[:, :3] @ axis, q[:, 3])
        angle = (angle + np.pi) % (2 * np.pi) - np.pi
        for k, f in (("Forearm2", 1 / 3), ("Forearm3", 2 / 3)):
            half = angle * f / 2
            twist = matrices(np.concatenate([axis * np.sin(half)[:, None], np.cos(half)[:, None]], 1))
            world[arm[k]] = world[arm["Forearm1"]] @ twist @ bind[arm["Forearm1"]][0].T @ bind[arm[k]][0]
        for mine, his in FINGERS:
            for i in (1, 2, 3):
                a = bind[knuckle % (s, mine, i)][1]
                d = bind[knuckle % (s, mine, i + 1)][1] - a if i < 3 else a - bind[knuckle % (s, mine, i - 1)][1]
                e = rest["%s_%02d%s" % (his, i + 1, t) if i < 3 else "%s_04_leaf%s" % (his, t)] - rest["%s_%02d%s" % (his, i, t)]
                put(knuckle % (s, mine, i), turn["%s_%02d%s" % (his, i, t)], frame(e, his_across) @ frame(d, across).T)

        # the leg: the foot where theirs is, for this leg's length and the ground it covers
        hip = at[pelvis] + np.einsum("nij,j->ni", world[pelvis] @ bind[pelvis][0].T, bind[thigh % s][1] - bind[pelvis][1])
        ankle = bind[foot % s][1] + (place["foot" + t] - rest["foot" + t]) * scale
        if not walks:
            step = square @ (place["foot" + t] - (place["foot_l"] + place["foot_r"]) / 2).mean(0) * scale
            ankle = np.repeat(np.array([[bind[thigh % s][1][0] * wide, bind[foot % s][1][1], bind[foot % s][1][2] + step[2] * STAGGER]]), count, 0)
            out = np.clip(yaw(turn["foot" + t]), -0.3, 0.3)
            turn["foot" + t] = turn["ball" + t] = np.repeat(about_y(out)[None], count, 0)
        ball = np.einsum("nij,j->ni", turn["foot" + t], bind["SE_Rig%sR_Foot_tip1" % s][1] - bind[foot % s][1])
        if walks:
            ankle += np.outer(ankle @ way * (stretch - 1), way)
            add, stood = stepping(ankle + ball, ankle, way, speed * seconds)
            ankle, most = ankle + np.outer(add, way), max(most, np.abs(add).max())
        # this foot has another shape: on its toes it would dip into the ground
        ankle[:, 1] += np.maximum(0, bind["SE_Rig%sR_Foot_tip1" % s][1][1] - (ankle + ball)[:, 1])
        upper, lower = (np.linalg.norm(bind[a % s][1] - bind[b % s][1]) for a, b in ((thigh, calf), (calf, foot)))
        world["ankle" + s], world["hip" + s], world["bones" + s] = ankle, hip, (upper, lower)
    if walks and report:
        print("  %-14s %.2f s (was %.2f), step x%.2f, corrected by up to %.0f cm, stands %.0f %%, %.2f m/s"
              % (name, seconds, walker.seconds, stretch, 100 * most, 100 * stood, speed))
    # a foot out of reach pulls the hips down; standing, they are as high as the legs let them
    down = np.zeros(count) if walks else np.full(count, -1.0)
    for s in "LR":
        line = world["hip" + s] - world["ankle" + s]
        most = sum(world["bones" + s]) * (REACH if walks else STAND)
        high = np.sqrt(np.maximum(most ** 2 - line[:, 0] ** 2 - line[:, 2] ** 2, 0))
        down = np.maximum(down, line[:, 1] - high)
    if walks:
        # early and evenly: the greatest of three frames, smoothed over seven, and a part of it all the time
        near = np.max([np.roll(down, k) for k in (-1, 0, 1)], 0)
        bell = np.array([1, 3, 6, 7, 6, 3, 1]) / 27
        down = np.sum([np.roll(near, k - 3) * bell[k] for k in range(7)], 0)
        down = down * 0.6 + down.mean() * 0.4
    at[pelvis][:, 1] -= down
    for s, t in (("L", "_l"), ("R", "_r")):
        hip, ankle, (upper, lower) = world.pop("hip" + s), world.pop("ankle" + s), world.pop("bones" + s)
        hip = hip - np.array([0, 1, 0]) * down[:, None]
        line = ankle - hip
        far, way = np.linalg.norm(line, axis=1), unit(line)
        if walks:
            start, end = (f * (upper + lower) for f in SOFT)
            far = np.where(far > start, end - (end - start) * np.exp((start - np.maximum(far, start)) / (end - start)), far)
            ankle = hip + way * far[:, None]
        knee = place["calf" + t] - place["thigh" + t]
        knee = unit(knee - (knee * unit(place["foot" + t] - place["thigh" + t])).sum(1, keepdims=True) * unit(place["foot" + t] - place["thigh" + t]))
        knee = unit(knee - (knee * way).sum(1, keepdims=True) * way)
        c = np.clip((upper ** 2 + far ** 2 - lower ** 2) / (2 * upper * far), -1, 1)
        bend = hip + (way * c[:, None] + knee * np.sqrt(1 - c ** 2)[:, None]) * upper
        for a, start, end, his, his_end, mine_end in ((thigh, hip, bend, "thigh", "calf", calf), (calf, bend, ankle, "calf", "foot", foot)):
            put(a % s, turn[his + t], swing(bind[mine_end % s][1] - bind[a % s][1], rest[his_end + t] - rest[his + t])[0])
            now_way = np.einsum("nij,j->ni", world[a % s] @ bind[a % s][0].T, bind[mine_end % s][1] - bind[a % s][1])
            world[a % s] = swing(now_way, end - start) @ world[a % s]
        put(foot % s, turn["foot" + t])
        put("SE_Rig%sR_Foot_tip1" % s, turn["ball" + t])

    local = {}
    for bone, parent, _, _ in game.skeletons[female]:
        if bone in world:
            up = game.skeletons[female][parent][0]
            local[bone] = np.swapaxes(world[up], 1, 2) @ world[bone] if up in world else bind[up][0].T @ world[bone]
    parent = next(p for b, p, _, _ in game.skeletons[female] if b == pelvis)
    if parent >= 0:
        r, p = bind[game.skeletons[female][parent][0]]
        at[pelvis] = (at[pelvis] - p) @ r
    return seconds, at[pelvis], {k: quaternions(v) for k, v in local.items()}


def string(s):
    b = s.encode("utf-8")
    if len(b) > 127:
        raise SystemExit("error: too long a name: " + s)
    return bytes([len(b)]) + b


def main(source, out, report):
    game, cache = Game(list(CLIPS)), {}
    data = struct.pack("<ii", 0x504C4343, len(CLIPS))
    for name, (body, feet, wide) in CLIPS.items():
        for file in (body, feet):
            if file not in cache:
                cache[file] = Theirs(os.path.join(source, file + ".glb"))
        seconds, place, turns = transfer(game, name, cache[body], cache[feet], wide, report)
        # the last frame is the first again: the game starts a clip over without a step between
        place = np.concatenate([place, place[:1]])
        data += string(name) + struct.pack("<fii", seconds, len(place), len(turns)) + place.astype("<f4").tobytes()
        for bone, q in turns.items():
            data += string(bone) + np.round(np.concatenate([q, q[:1]]) * 32767).astype("<i2").tobytes()
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "wb") as fh:
        fh.write(data)
    print("wrote %s: %d clips, %.0f KB" % (out, len(CLIPS), len(data) / 1e3))


if __name__ == "__main__":
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    main(sys.argv[1], sys.argv[2], "--report" in sys.argv[3:])

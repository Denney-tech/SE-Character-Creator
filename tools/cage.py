r"""Writes a kit's Cage.ccs: the points round the body that clothes are tied to but that the kit's model doesn't have.

usage: python -I tools/cage.py SAMPLES KIT

MakeHuman's clothes hang on its body's own points and on invisible ones round it (helpers: 13380 and up). SAMPLES are those the kit was
built from (tools/kit.py), each with helpers.npy, its helper points (Blender space, m). KIT holds the kit's Shapes.ccs, which is
only read: every control, pair and corner gets its entry here in the same order. ClientPlugin/Cage.cs reads the file:
  "CCCG", int32 version, int32 count, count x uint16 point (MakeHuman's number), float32 step, int32 entries,
  then per entry: byte 0 for none, else 1, int32 moved, moved x uint16 (which of the count), moved x 3 int16 (steps)
"""
import gzip
import json
import os
import struct
import sys
from concurrent.futures import ThreadPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import kit  # noqa: E402

BODY = 13380
VERSION = 1


def turned(w):
    """Blender's space to the game's."""
    return np.c_[-w[:, 0], w[:, 2], w[:, 1]]


def skin_used(folder):
    """The kit's source vertices, by model vertex, and which of the body's its model has."""
    with gzip.open(os.path.join(folder, "Shapes.ccs"), "rb") as fh:
        n, = struct.unpack("<8xi4x", fh.read(16))
        source = np.frombuffer(fh.read(4 * n), "<i4")
    used = np.zeros(BODY, bool)
    used[source[source < BODY]] = True
    return source, used


def points(folder):
    """All of MakeHuman's points of a sample, in the game's space."""
    with np.load(os.path.join(folder, "scene.npz")) as z:
        m = json.loads(str(z["meta"]))[0]
        if m["n"] != BODY:
            raise SystemExit("error: %s doesn't start with the body" % folder)
        return turned(np.concatenate([z[m["key"]].astype(float), np.load(os.path.join(folder, "helpers.npy")).astype(float)]))


def controls_of(folder):
    """The kit's controls in its own order: name, low, base, high."""
    with gzip.open(os.path.join(folder, "Shapes.ccs"), "rb") as fh:
        b = fh.read()
    n, = struct.unpack_from("<i", b, 8)
    o = 16 + 4 * n + 4                                      # past the source vertices and the step
    count, = struct.unpack_from("<i", b, o)
    o += 4
    out = []
    for _ in range(count):
        name, o = kit.rstr(b, o)
        out.append((name, *struct.unpack_from("<fff", b, o)))
        o += 12
    return out


def main(samples, folder):
    with open(os.path.join(samples, "controls.json"), encoding="utf-8") as fh:
        ctl = json.load(fh)
    by_name = {c["name"]: c for c in ctl["controls"]}       # the kit may have some of them only
    controls = []
    for name, *ends in controls_of(folder):
        c = by_name.get(name)
        if c is None or not np.allclose(ends, [c["low"], c["base"], c["high"]], atol=1e-5):
            raise SystemExit("error: the kit's %s isn't the samples'" % name)
        controls.append(c)
    index = {c["name"]: i for i, c in enumerate(controls)}
    ends = [[e and e[1] for e in kit.ends_of(c)] for c in controls]
    jobs = list(ends)
    pairs = [(index[a], index[b]) for a, b in ctl["pairs"] if a in index and b in index]
    jobs += [[x and y and x + "+" + y for x in ends[i] for y in ends[j]] for i, j in pairs]
    _, used = skin_used(folder)
    base = points(os.path.join(samples, "base"))
    ids = np.r_[np.nonzero(~used)[0], np.arange(BODY, len(base))]
    names = sorted({n for job in jobs for n in job if n})
    with ThreadPoolExecutor(8) as pool:
        got = dict(zip(names, pool.map(lambda n: (points(os.path.join(samples, n)) - base)[ids], names)))
    entries = []
    for at, job in enumerate(jobs):
        row = []
        for corner, name in enumerate(job):
            d = got[name] if name else None
            if name and at >= len(controls):                # beyond the sum of the two controls' own ends
                i, j = pairs[at - len(controls)]
                d = d - entries[i][corner // 2] - entries[j][corner % 2]
            row.append(d)
        entries.append(row)
    flat = [d for row in entries for d in row]
    step = max(kit.QUANT, max(np.abs(d).max() for d in flat if d is not None) / 32000)
    blob = bytearray(b"CCCG" + struct.pack("<ii", VERSION, len(ids)))
    blob += ids.astype("<u2").tobytes() + struct.pack("<fi", step, len(flat))
    for d in flat:
        blob += struct.pack("<B", d is not None)
        if d is not None:
            moved = np.nonzero(np.abs(d).max(1) >= kit.DROP)[0]
            blob += struct.pack("<i", len(moved)) + moved.astype("<u2").tobytes() + np.round(d[moved] / step).astype("<i2").tobytes()
    path = os.path.join(folder, "Cage.ccs")
    with gzip.GzipFile(path, "wb", mtime=0) as fh:
        fh.write(bytes(blob))
    print("wrote %s: %d points (%d of the skin), %d entries, %.1f MB" % (path, len(ids), (~used).sum(), len(flat), os.path.getsize(path) / 1e6))


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

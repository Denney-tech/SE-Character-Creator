r"""The mod's ready-made textures at the size their originals deserve. tools/mod.py runs it on the exported ones.

The game loads a texture whole at its High texture quality, from the half size at Medium and from the quarter at Low, out of the smaller
sizes each DDS holds. So one file serves all three, and it should be as large as its original has detail for, up to LARGEST.
"""
import os
import re
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import look  # noqa: E402  (tools/look.py)

LARGEST = 2048
PLAIN = 64                     # px: a map of one colour (over 32, below which the game's quality setting works differently)
TEXCONV = os.path.join(os.environ.get("SE_MODSDK") or r"C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineersModSDK",
                       "Tools", "TexturePacking", "Tools", "texconv.exe")
FORMATS = {98: "BC7_UNORM", 99: "BC7_UNORM_SRGB"}


def side(path, largest=LARGEST):
    """The largest power of two a square picture fills, up to largest."""
    with Image.open(path) as im:
        if im.width != im.height:
            raise SystemExit("error: %s is not square" % path)
        return min(largest, 1 << (im.width.bit_length() - 1))


def header(path):
    """Width and DXGI format of a DDS file."""
    with open(path, "rb") as fh:
        head = fh.read(148)
    if head[:4] != b"DDS " or head[84:88] != b"DX10":
        raise SystemExit("error: %s is not a DDS file as exported" % path)
    return struct.unpack("<I", head[16:20])[0], struct.unpack("<I", head[128:132])[0]


def write(px, dst):
    """Replaces a DDS with these pixels (RGBA bytes), in its own format, with all smaller sizes."""
    with tempfile.TemporaryDirectory() as tmp:
        png = os.path.join(tmp, os.path.splitext(os.path.basename(dst))[0] + ".png")
        Image.fromarray(px, "RGBA").save(png)
        fmt = FORMATS[header(dst)[1]]
        srgb = ["-srgb"] if fmt.endswith("SRGB") else []            # the numbers stay as they are
        r = subprocess.run([TEXCONV, "-nologo", "-y", "-m", "0", "-sepalpha", "-if", "FANT", "-f", fmt] + srgb + ["-o", os.path.dirname(dst), png],
                           capture_output=True, text=True)
        if r.returncode or header(dst)[0] != px.shape[1]:
            raise SystemExit("error: texconv on %s: %s" % (dst, (r.stdout + r.stderr).strip()))


def resized(path, size):
    im = Image.open(path).convert("RGBA")
    if im.width != size:                                         # each channel by itself: colour under clear pixels counts
        im = Image.merge("RGBA", [c.resize((size, size), Image.LANCZOS) for c in im.split()])
    return np.array(im)


def one(dst, original):
    name = os.path.basename(dst)
    if original:
        size = side(original)
        if size > header(dst)[0]:
            px = resized(original, size)
            if name.endswith("_alphamask.dds"):
                px[..., :3], px[..., 3] = px[..., 3:], 255
            else:
                px[..., 3] = 0                                   # the alpha of a colour texture is metal
            if np.ptp(px.reshape(-1, 4), axis=0).max() > 4:
                write(px, dst)
                return "%s: %d" % (name, size)
    px = np.asarray(Image.open(dst).convert("RGBA")).reshape(-1, 4)
    if len(px) > PLAIN * PLAIN and np.ptp(px, axis=0).max() <= 4:
        write(np.tile(np.median(px, axis=0).round().astype(np.uint8), (PLAIN, PLAIN, 1)), dst)
        return "%s: one colour, %d" % (name, PLAIN)
    return None


def main(folder, assets, clothes):
    """The hair masks and the clothes' colours in folder from their originals; every map of one colour made small."""
    jobs = []
    for f in sorted(os.listdir(folder)):
        original = None
        m = re.fullmatch(r"CC_(\w+)_(alphamask|cm)\.dds", f)
        if m and m[2] == "alphamask" and m[1] in {name for _, name, _ in look.HAIR}:
            original = look.picture_of(os.path.join(assets, "hair"), m[1])
        elif m and m[2] == "cm" and os.path.isdir(os.path.join(clothes, m[1])):
            original = look.picture_of(clothes, m[1])
        if f.endswith(".dds"):
            jobs.append((os.path.join(folder, f), original))
    with ThreadPoolExecutor(4) as pool:
        for line in pool.map(lambda j: one(*j), jobs):
            if line:
                print("  " + line)

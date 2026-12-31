r"""Pictures of a kit at given values: bakes each variant with the plugin's own Baker and shoots it with SE Character
Viewer, as one sheet (a row of views per variant).

usage: VIEWER_PYTHON -I tools/preview.py MOD OUT.png [--views front,face,...] [--columns N] [--clip NAME] [--time S,S,...] [--character CC_Male] [--extras MOD] [--port N] LABEL:VALUES[:HEEL/BALL|:suit|:ID+ID] ...

A sheet with several times shows each view at each of them. VALUES is what tools/bake.ps1 takes, on top of the mod's character: "muscle=0.7,hair=3", or @PRESET, or both
("@Slim,hair=3"). HEEL/BALL stands the body on a sole that high, in cm ("9/2"); suit puts the game's space suit on it, IDs clothes. Runs three shots at a time, on ports N to N + 2: sheets made at
once need ranges that don't overlap. Needs the viewer's Python (Pillow).
"""
import os
import re
import shutil
import subprocess
import sys
import zlib
from concurrent.futures import ThreadPoolExecutor

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
VIEWER = os.path.join(os.path.dirname(ROOT), "SE-Character-Viewer")
PY = os.path.join(VIEWER, ".venv", "Scripts", "python.exe")
PLUGIN = os.path.join(ROOT, "ClientPlugin", "bin", "Release", "net48", "CharacterCreator.dll")
VIEWS = {"front": (["--yaw", "15"], (360, 560)), "side": (["--yaw", "90"], (360, 560)), "back": (["--yaw", "180"], (360, 560)),
         "face": (["--yaw", "15", "--pitch", "0", "--zoom", "5.5", "--focus", "0.925"], (480, 560)),
         "feet": (["--yaw", "75", "--pitch", "5", "--zoom", "5", "--focus", "0.07"], (560, 420)),
         "eye": (["--yaw", "0", "--pitch", "0", "--zoom", "13", "--focus", "0.93"], (560, 560)),
         "profile": (["--yaw", "80", "--pitch", "0", "--zoom", "5.5", "--focus", "0.925"], (480, 560)),
         "rear": (["--yaw", "180", "--pitch", "5", "--zoom", "2.6", "--focus", "0.8"], (480, 560)),
         "beside": (["--yaw", "115", "--pitch", "5", "--zoom", "2.6", "--focus", "0.8"], (480, 560)),
         "chest": (["--yaw", "20", "--pitch", "5", "--zoom", "2.6", "--focus", "0.72"], (480, 560)),
         "bust": (["--yaw", "25", "--pitch", "0", "--zoom", "4", "--focus", "0.74"], (480, 480)),
         "bustside": (["--yaw", "80", "--pitch", "0", "--zoom", "4", "--focus", "0.74"], (420, 480)),
         "bustlow": (["--yaw", "15", "--pitch", "-25", "--zoom", "4.5", "--focus", "0.72"], (480, 480)),
         "legs": (["--yaw", "10", "--pitch", "0", "--zoom", "2.2", "--focus", "0.33"], (360, 520)),
         "shoes": (["--yaw", "85", "--pitch", "0", "--zoom", "6", "--focus", "0.05"], (520, 360)),
         "toes": (["--yaw", "35", "--pitch", "12", "--zoom", "6", "--focus", "0.05"], (480, 360)),
         "above": (["--yaw", "20", "--pitch", "50", "--zoom", "5", "--focus", "0.94"], (480, 560)),
         "hairline": (["--yaw", "50", "--pitch", "10", "--zoom", "9", "--focus", "0.95"], (560, 560)),
         "brow": (["--yaw", "20", "--pitch", "0", "--zoom", "9", "--focus", "0.915"], (560, 420)),
         "nape": (["--yaw", "165", "--pitch", "15", "--zoom", "4.5", "--focus", "0.91"], (480, 560)),
         "behind": (["--yaw", "160", "--pitch", "5", "--zoom", "3.5", "--focus", "0.88"], (480, 560))}


def run(cmd, **kw):
    r = subprocess.run(cmd, capture_output=True, text=True, **kw)
    if r.returncode:
        raise SystemExit("error: %s" % (r.stderr or r.stdout).strip()[-1500:])
    return r.stdout.strip()


def main(mod, out, views, columns, variants, clip, time, character, extras, port):
    mod = os.path.abspath(mod)
    work = os.path.join(ROOT, "build", "preview", "%s_%08x" % (os.path.splitext(os.path.basename(out))[0][:40], zlib.crc32(os.path.abspath(out).encode())))
    shutil.rmtree(work, ignore_errors=True)
    os.makedirs(os.path.join(work, "Data"))
    with open(os.path.join(mod, "Data", "Characters.sbc"), encoding="utf-8") as fh:
        text = fh.read()
    all_ = re.findall(r"\t\t<Character>.*?</Character>\n", text, re.S)
    one = next(c for c in all_ if "<SubtypeId>%s</SubtypeId>" % character in c)
    for c in all_:
        if c != one:
            text = text.replace(c, "")
    with open(os.path.join(mod, "CharacterCreator", "Presets.xml"), encoding="utf-8") as fh:
        kit = re.search(r'<Character Name="%s" Kit="([^"]+)"' % character, fh.read()).group(1)
    blocks = []

    def bake(i):
        values = variants[i][1].split(",") if variants[i][1] else []
        preset = [v[1:] for v in values if v.startswith("@")]
        rest = ",".join(v for v in values if v and not v.startswith("@"))
        cmd = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "bake.ps1"), "-ModRoot", mod,
               "-Kit", kit, "-Character", character, "-Out", os.path.join(work, "v%d" % i, "body.mwm")]
        cmd += (["-Preset", preset[0]] if preset else []) + (["-Values", rest] if rest else [])
        cmd += ["-Extras", extras] if extras else []
        on = variants[i][2]
        cmd += ["-Suit"] if on == "suit" else ["-Sole", on] if "/" in on else ["-Wear", on.replace("+", ",")] if on else []
        print(variants[i][0], run(cmd).split(" in ")[-1], flush=True)

    with ThreadPoolExecutor(3) as pool:
        list(pool.map(bake, range(len(variants))))
    for i in range(len(variants)):
        b = one.replace(character, "CC_Preview_%d" % i)
        blocks.append(re.sub(r"<Model>[^<]+", lambda m, i=i: "<Model>v%d\\body.mwm" % i, b))
    with open(os.path.join(work, "Data", "Characters.sbc"), "w", encoding="utf-8") as fh:
        fh.write(text.replace(one, "".join(blocks)))

    def shoot(job):
        i, view, at = job
        args, size = VIEWS[view]
        png = os.path.join(work, "v%d" % i, view + at + ".png")
        env = dict(os.environ, CHARVIEW_CONTENT_ROOTS=os.pathsep.join((work, mod)), CHARVIEW_PLUGINS=PLUGIN, CHARACTER_CREATOR_CLIPS=mod)
        run([PY, "-m", "charview", "shot", png, "--def", "CC_Preview_%d" % i, "--mod", work, "--clip", clip, "--t", at,
             "--gpu", "--tex", "2048", "--port", str(port + i % 3), "--size", "%dx%d" % size] + args, cwd=VIEWER, env=env)
        return png

    times = time.split(",")
    # a lane has its own port, and one variant's shots share a dump the first of them makes
    lanes = [[(i, v, t) for i in range(lane, len(variants), 3) for v in views for t in times] for lane in range(3)]
    with ThreadPoolExecutor(3) as pool:
        done = {}
        for lane, pngs in zip(lanes, pool.map(lambda lane: [shoot(j) for j in lane], lanes)):
            done.update(zip(lane, pngs))
    width = sum(VIEWS[v][1][0] for v in views) * len(times)
    height = max(VIEWS[v][1][1] for v in views) + 22
    rows = -(-len(variants) // columns)
    sheet = Image.new("RGB", (columns * width, rows * height), (24, 26, 30))
    draw = ImageDraw.Draw(sheet)
    for i, (label, _, _) in enumerate(variants):
        x, y = i % columns * width, i // columns * height
        draw.text((x + 6, y + 5), label, fill=(235, 235, 235))
        for v in views:
            for t in times:
                im = Image.open(done[i, v, t]).convert("RGB")
                sheet.paste(im, (x, y + 22))
                x += im.width
    sheet.save(out)
    shutil.rmtree(work, ignore_errors=True)             # a failed run's stays, to look into
    print("wrote", out, sheet.size)


if __name__ == "__main__":
    args = sys.argv[1:]
    opts = {"--views": "front,face", "--columns": "1", "--clip": "Idle_Female", "--time": "1", "--character": "CC_Female", "--extras": "", "--port": "8790"}
    for o in opts:
        if o in args:
            at = args.index(o)
            opts[o] = args[at + 1]
            del args[at:at + 2]
    if len(args) < 3:
        raise SystemExit(__doc__)
    main(args[0], args[1], opts["--views"].split(","), int(opts["--columns"]), [(a + "::").split(":")[:3] for a in args[2:]], opts["--clip"], opts["--time"],
         opts["--character"], opts["--extras"], int(opts["--port"]))

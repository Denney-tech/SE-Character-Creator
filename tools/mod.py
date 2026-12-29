r"""Puts the companion mod together: the text files in Mod/, the kits, the textures and the fallback models.

usage: python -I tools/mod.py KITS ASSETS CLOTHES BASE_SAMPLE [BASE_SAMPLE ...] OUT

KITS holds a folder per kit (tools/kit.py, tools/look.py, tools/heritage.py); each BASE_SAMPLE is a kit's base sample, whose mod/
folder has the exported textures. ASSETS and CLOTHES are the folders tools/look.py takes: the originals the
hair masks and clothes are made from at full size (tools/textures.py). OUT is replaced. The colour textures the plugin paints itself stay out. Each character's
fallback model, for players without the plugin, is baked with the plugin's own net48 build (tools/bake.ps1).
"""
import os
import re
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import textures  # noqa: E402  (tools/textures.py)

PAINTED = re.compile(r"CC_(Skin_|afro|bob|braid|long|ponytail|short|eyebrow).*_cm\.dds$|_eye_cm\.dds$", re.I)


def main(kits, assets, clothes, *rest):
    bases, out = rest[:-1], rest[-1]
    text = os.path.join(os.path.dirname(HERE), "Mod")
    if os.path.exists(out):
        if not os.path.isdir(os.path.join(out, "CharacterCreator")):
            raise SystemExit("error: %s is there and is not this mod" % out)
        shutil.rmtree(out)
    shutil.copytree(text, out)
    for kit in os.listdir(kits):
        shutil.copytree(os.path.join(kits, kit), os.path.join(out, "CharacterCreator", kit))
    dst = os.path.join(out, "Textures", "CharacterCreator")
    os.makedirs(dst)
    for base in bases:                                      # the hair, brows, lashes and eyes are the same in all of them
        src = os.path.join(base, "mod", "Textures", "CharacterCreator")
        for f in os.listdir(src):
            if f.endswith(".dds") and not PAINTED.search(f):
                shutil.copy(os.path.join(src, f), dst)
    textures.main(dst, assets, clothes)
    with open(os.path.join(out, "Data", "Characters.sbc"), encoding="utf-8") as fh:
        models = dict(re.findall(r"<Name>([^<]+)</Name>\s*<Model>([^<]+)</Model>", fh.read()))
    with open(os.path.join(out, "CharacterCreator", "Presets.xml"), encoding="utf-8") as fh:
        characters = re.findall(r'<Character Name="([^"]+)" Kit="([^"]+)"', fh.read())
    for name, kit in characters:
        r = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "bake.ps1"),
                            "-ModRoot", out, "-Kit", kit, "-Character", name, "-Portable", "-Out", os.path.join(out, models[name])],
                           capture_output=True, text=True)
        if r.returncode:
            raise SystemExit("error: the fallback model of %s failed: %s" % (name, (r.stderr or r.stdout).strip()))
        print(r.stdout.strip())
    print("wrote %s: %.0f MB" % (out, sum(os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(out) for f in fs) / 1e6))


if __name__ == "__main__":
    if len(sys.argv) < 6:
        raise SystemExit(__doc__)
    main(*(os.path.abspath(a) for a in sys.argv[1:]))

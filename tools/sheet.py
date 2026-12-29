"""Viewer sheet for SE Character Creator: the test bodies in a set of poses, without and with the plugin.

usage: python -I sheet.py OUT.png [--poses "LABEL|LABEL..."] ROWSPEC...
ROWSPEC is LABEL:CHARACTER:MODE, MODE "raw" (game clips, no plugin) or "plugin". Columns are POSES below (all, or the
ones --poses names, separated by "|").
Runs each shot through SE Character Viewer with CHARVIEW_PLUGINS / CHARVIEW_VARS set per shot. The test mod is
CC_TEST_MOD (default: the local Mods folder's "CC Test"); build the plugin (net48) first. Run it with the viewer's
Python, which has PIL.
"""
import os
import subprocess
import sys

from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
VIEWER = os.path.join(os.path.dirname(ROOT), "SE-Character-Viewer")
PY = os.path.join(VIEWER, ".venv", "Scripts", "python.exe")
MOD = os.environ.get("CC_TEST_MOD", os.path.join(os.environ.get("APPDATA", ""), "SpaceEngineers", "Mods", "CC Test"))
PLUGIN = os.path.join(ROOT, "ClientPlugin", "bin", "Release", "net48", "CharacterCreator.dll")
SHOTS = os.path.join(ROOT, "build", "shots")

# (label, clip, t, extra viewer args, controller variables)
POSES = [
    ("front", "Idle_Female", 1.0, [], ""),
    ("back", "Idle_Female", 1.0, ["--yaw", "180"], ""),
    ("idle, side", "Idle_Female", 1.0, ["--yaw", "90"], ""),
    ("walk, side", "Walk", 0.3, ["--yaw", "90"], ""),
    ("run, side", "Run", 0.2, ["--yaw", "90"], ""),
    ("crouch", "CrouchIdle", 0.5, ["--yaw", "35"], ""),
    ("crouch, side", "CrouchIdle", 0.5, ["--yaw", "90"], ""),
    ("cockpit seat", None, 0.5, ["--seat", "Cockpit/LargeBlockCockpitSeat", "--yaw", "-20", "--zoom", "0.8"], "sitting=1"),
    ("captain chair", None, 0.5, ["--seat", "Cockpit/LargeBlockCaptainChair", "--yaw", "-30"], "sitting=1"),
]
W, H = 300, 420


def shot(out, character, mode, clip, t, extra, variables):
    env = dict(os.environ, CHARVIEW_CONTENT_ROOTS=MOD)
    env.pop("CHARVIEW_PLUGINS", None)
    env.pop("CHARVIEW_VARS", None)
    if mode == "plugin":
        env["CHARVIEW_PLUGINS"] = PLUGIN
    if variables:
        env["CHARVIEW_VARS"] = variables
    args = [PY, "-m", "charview", "shot", out, "--def", character, "--mod", MOD, "--size", "%dx%d" % (W, H)]
    if clip:
        args += ["--clip", clip, "--t", str(t)]
    args += extra
    r = subprocess.run(args, cwd=VIEWER, env=env, capture_output=True, text=True)
    if r.returncode != 0 or not os.path.exists(out):
        raise SystemExit("shot failed for %s: %s" % (out, (r.stderr or r.stdout)[-800:]))


def main(out, rows, poses=None):
    global POSES
    if poses:
        known = {p[0]: p for p in POSES}
        missing = [p for p in poses if p not in known]
        if missing:
            raise SystemExit("unknown pose %s; known: %s" % (", ".join(missing), ", ".join(known)))
        POSES = [known[p] for p in poses]
    os.makedirs(SHOTS, exist_ok=True)
    head = 28
    sheet = Image.new("RGB", (120 + W * len(POSES), head + H * len(rows)), (30, 30, 34))
    d = ImageDraw.Draw(sheet)
    for c, p in enumerate(POSES):
        d.text((120 + c * W + 8, 8), p[0], fill=(230, 230, 230))
    for r, spec in enumerate(rows):
        label, character, mode = spec.split(":")
        d.text((8, head + r * H + H // 2), label, fill=(230, 230, 230))
        for c, (name, clip, t, extra, variables) in enumerate(POSES):
            png = os.path.join(SHOTS, "%s_%s_%s.png" % (character, mode, name.replace(", ", "_").replace(" ", "_")))
            shot(png, character, mode, clip, t, extra, variables)
            sheet.paste(Image.open(png).convert("RGB").resize((W, H)), (120 + c * W, head + r * H))
            print("shot", label, name, flush=True)
    sheet.save(out)
    print("wrote", out)


if __name__ == "__main__":
    args = sys.argv[1:]
    poses = None
    if "--poses" in args:
        i = args.index("--poses")
        poses = args[i + 1].split("|")
        del args[i:i + 2]
    if len(args) < 2:
        raise SystemExit(__doc__)
    main(args[0], args[1:], poses)

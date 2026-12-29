"""Compare joint positions between dump-character outputs, clip by clip (same clip order in each).

usage: python -I compare.py REF_DUMP DUMP [DUMP...]
Prints, per clip, the largest and mean distance (cm) of chosen joints from REF over all sampled times, and the head's
largest turn (degrees)."""
import json
import sys

import numpy as np

JOINTS = ["SE_RigLPalm", "SE_RigRPalm", "SE_RigLForearm1", "SE_RigRForearm1", "SE_RigHead", "SE_RigNeck",
          "SE_RigRibcage", "SE_RigLFoot", "SE_RigRFoot", "SE_RigPelvis"]


def load(folder):
    j = json.load(open(folder + "/character.json", encoding="utf-8"))
    names = [b["name"] for b in j["bones"]]
    poses = np.fromfile(folder + "/poses.bin", np.float32).reshape(-1, len(names), 4, 4)
    return names, j["clips"], poses


def main(ref, others):
    rn, rc, rp = load(ref)
    for o in others:
        on, oc, op = load(o)
        print("== %s vs %s" % (o.split("/")[-1], ref.split("/")[-1]))
        for a, b in zip(rc, oc):
            n = min(len(a["times"]), len(b["times"]))
            if n == 0:
                print("  %s: no samples (%d, %d)" % (a["name"], len(a["times"]), len(b["times"])))
                continue
            fa, fb = a["offset"] // len(rn), b["offset"] // len(on)
            pa = rp[fa:fa + n]
            pb = op[fb:fb + n]
            row = []
            for jn in JOINTS:
                d = np.linalg.norm(pa[:, rn.index(jn), 3, :3] - pb[:, on.index(jn), 3, :3], axis=1) * 100
                row.append("%s %.1f/%.1f" % (jn.replace("SE_Rig", ""), d.max(), d.mean()))
            ha = pa[:, rn.index("SE_RigHead"), :3, :3]
            hb = pb[:, on.index("SE_RigHead"), :3, :3]
            ang = [np.degrees(np.arccos(np.clip((np.trace(x.T @ y) - 1) / 2, -1, 1))) for x, y in zip(ha, hb)]
            print("  %-28s n=%3d head turn %.1f deg | %s" % (a["name"][-28:], n, max(ang), "  ".join(row)))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2:])

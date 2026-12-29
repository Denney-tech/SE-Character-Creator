r"""How close a baked model comes to the body pipeline's own build at the same values.

usage: python -I tools/compare_bake.py KIT BAKED.mwm REFERENCE_FOLDER [MATERIAL ...]

KIT is the kit folder (its Shapes.ccs gives each vertex's source vertex); BAKED.mwm a model tools/bake.ps1 made;
REFERENCE_FOLDER a pipeline sample at the same values (model.mwm, scene.npz; see tools/kit.py). Prints the vertex
error per exported object (mean, 95th percentile, largest, in mm), the joint error (bind offsets, mm) and the normal
error (degrees, against the reference model's normals at the same source vertex; per object, the vertices off by more
than 45 degrees, which show as crumpled spots). MATERIAL names the hair an add-on mod brings under a name of its own
(its style's Material); any other part the kit doesn't have stops the comparison.
"""
import gzip
import os
import struct
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import kit  # noqa: E402  (tools/kit.py)


# what the bake adds to the template: planted beards, undercoats and brows, and hairstyles from meshes of their own
GROWN = ("CC_Hair_Beard", "CC_Hair_Undercoat", "CC_Brows_Hair", "CC_Hair_Own_", "CC_Hair_X_")


def sources(kit_dir):
    with gzip.open(os.path.join(kit_dir, "Shapes.ccs"), "rb") as fh:
        head = fh.read(16)
        magic, version, v, s = head[:4], *struct.unpack("<iii", head[4:])
        if magic != b"CCSH":
            raise SystemExit("error: %s is not a shape file" % kit_dir)
        return np.frombuffer(fh.read(4 * v), "<i4"), s


def main(kit_dir, baked, ref, *own):
    with tempfile.TemporaryDirectory(prefix="cccmp_", ignore_cleanup_errors=True) as cache:
        compare(kit_dir, baked, ref, own, cache)


def compare(kit_dir, baked, ref, own, cache):
    src, n_src = sources(kit_dir)
    pos, _, parts, bones, order, _ = kit.read_model(baked, cache)
    normals = kit.read_model.normals
    shown = {name for name, _ in parts}                       # the bake drops styles that aren't chosen, keeping the order
    _, _, tparts, _, _, _ = kit.read_model(os.path.join(kit_dir, "Template.mwm"), cache)
    ours = {name for name, _ in tparts}
    strange = sorted(name for name in shown - ours if not name.startswith(GROWN) and name not in own)
    if strange:
        raise SystemExit("error: the baked model has parts the kit doesn't: %s" % ", ".join(strange))
    src = src[np.unique(np.concatenate([idx for name, idx in tparts if name in shown]))]
    kept = np.unique(np.concatenate([idx for name, idx in parts if name in ours]))     # without the hair the bake plants or adds
    pos, normals = pos[kept], normals[kept]
    rpos, ruv, rparts, rbones, _, _ = kit.read_model(os.path.join(ref, "model.mwm"), cache)
    rnormals = kit.read_model.normals
    scene, objects, uvs = kit.read_scene(os.path.join(ref, "scene.npz"))
    if len(pos) != len(src) or len(scene) != n_src:
        raise SystemExit("error: the baked model or the reference doesn't match the kit")
    err = np.linalg.norm(pos - scene[src], axis=1) * 1000
    print("%-44s %8s %8s %8s" % ("object", "mean", "p95", "max"))
    for name, first, n, _ in objects:
        sel = (src >= first) & (src < first + n)
        if sel.any():
            e = err[sel]
            print("%-44s %8.2f %8.2f %8.2f" % (name[-44:], e.mean(), np.percentile(e, 95), e.max()))
    print("%-44s %8.2f %8.2f %8.2f" % ("all", err.mean(), np.percentile(err, 95), err.max()))
    # The reference's own normal per source vertex (its model splits differently: average its copies' normals).
    rsrc, _, _ = kit.map_sources(rpos, ruv, rparts, scene, objects, uvs)
    acc = np.zeros((n_src, 3))
    np.add.at(acc, rsrc, rnormals)
    ln = np.linalg.norm(acc, axis=1)
    ok = ln[src] > 1e-6
    ref_n = acc[src][ok] / ln[src][ok][:, None]
    ang = np.degrees(np.arccos(np.clip((normals[ok] * ref_n).sum(1), -1, 1)))
    print("normals: mean %.2f deg, p95 %.2f, largest %.1f (split copies of one source averaged on the reference side)"
          % (ang.mean(), np.percentile(ang, 95), ang.max()))
    for name, first, n, _ in objects:
        bent = int(((src[ok] >= first) & (src[ok] < first + n) & (ang > 45)).sum())
        if bent:
            print("  over 45 deg: %5d  %s" % (bent, name[-60:]))
    order = [n for n in order if n in rbones]  # the baker adds the hair bones
    j = np.array([np.linalg.norm(bones[n][1][3, :3] - rbones[n][1][3, :3]) for n in order]) * 1000
    worst = order[int(j.argmax())]
    print("joints: mean %.2f mm, largest %.2f mm (%s)" % (j.mean(), j.max(), worst))


if __name__ == "__main__":
    if len(sys.argv) < 4:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])

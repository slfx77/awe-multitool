import struct, glob, os, json, collections
from jn2paths import JN2_DATA
import omtdir

JN2 = JN2_DATA

def rd(fmt, d, p):
    v = struct.unpack_from(fmt, d, p)
    return v, p + struct.calcsize(fmt)

def link(d, p):
    (filled,), p = rd(">h", d, p)
    if filled:
        ty = d[p:p+4].decode("latin1"); p += 4
        (cid,), p = rd(">i", d, p)
        return (ty, cid), p
    return None, p

def parse_shape(d, off, size):
    p = off
    assert d[p:p+4] == b"3DSP", d[p:p+4]
    p += 4
    (ver,), p = rd(">I", d, p)
    p += 32  # two spheres
    if 1 <= ver <= 2:
        p += 4  # customFarZClip
        p += 2  # doCustomFarZClip
    (nv,), p = rd(">I", d, p)
    p += 12 * nv
    (npoly,), p = rd(">I", d, p)
    polys = []
    for _ in range(npoly):
        p += 6                       # twoSided, selected, priorityKey
        p += 4                       # userId
        if ver > 0:
            p += 8                   # correctSorting, backCorrectSorting
        p += 2                       # sortReferencePoint
        (nc,), p = rd(">H", d, p)
        stride = 12 + (4 if ver > 1 else 0)
        p += nc * stride
        p += 12                      # normal
        (loadMat,), p = rd(">h", d, p)
        mat = None
        if loadMat:
            mat, p = link(d, p)
        polys.append((nc, mat))
    return ver, polys, p - off, size

def parse_material(d, off, size):
    p = off
    (ver, mtype), p = rd(">hh", d, p)
    p += 4   # alphaChannel
    p += 2   # noFog
    tex = None
    if mtype == 0:
        p += 6
    else:
        p += 24
        p += 2   # gouraud
        if mtype == 2:
            p += 4   # shaded, contain? -- careful
            # re-read properly:
            p -= 4
            (shaded,), p = rd(">h", d, p)
            (contain,), p = rd(">h", d, p)
            if contain == 1:
                tex, p = link(d, p)
    return mtype, tex

report = {}
for omt_path in sorted(glob.glob(os.path.join(JN2, "omt", "*.omt"))):
    d = open(omt_path, "rb").read()
    try:
        dirs = omtdir.read_indexed(omt_path)
    except Exception as e:
        report[os.path.basename(omt_path)] = {"error": str(e)}
        continue
    shapes = dirs.get("3DSh", {})
    mats = dirs.get("3DMa", {})
    canv = dirs.get("Canv", {})
    if not shapes:
        continue
    dropped_by_shape = collections.Counter()
    total_by_shape = collections.Counter()
    dangling_mat_ids = collections.Counter()
    nullmat_by_shape = collections.Counter()
    for cid, (nm, off, size) in shapes.items():
        try:
            ver, polys, consumed, sz = parse_shape(d, off, size)
        except Exception as e:
            dropped_by_shape[nm + " PARSE-FAIL"] = str(e)
            continue
        for (nc, mat) in polys:
            total_by_shape[nm] += 1
            if mat is None:
                nullmat_by_shape[nm] += 1
            elif mat[1] not in mats:
                dropped_by_shape[nm] += 1
                dangling_mat_ids[mat[1]] += 1
    # dangling texture links
    dangling_tex = collections.Counter()
    for cid, (nm, off, size) in mats.items():
        try:
            mtype, tex = parse_material(d, off, size)
        except Exception:
            continue
        if tex and tex[1] not in canv:
            dangling_tex[tex[1]] += 1
    report[os.path.basename(omt_path)] = {
        "shapes": len(shapes), "materials": len(mats), "canvases": len(canv),
        "shapesWithDanglingMaterialPolys": {k: v for k, v in dropped_by_shape.items()},
        "danglingMaterialIds": dict(dangling_mat_ids),
        "shapesWithNullMaterialPolys": {k: v for k, v in nullmat_by_shape.items() if v},
        "danglingTextureCanvasIds": dict(dangling_tex),
        "polysTotal": sum(total_by_shape.values()),
    }

json.dump(report, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "shapes.json"), "w"), indent=1)

print("=== shapes losing polygons to a DANGLING material link (dropped by the viewer) ===")
for f, r in report.items():
    dd = r.get("shapesWithDanglingMaterialPolys") or {}
    if dd:
        tree = {k: v for k, v in dd.items() if any(t in str(k).lower() for t in ("tree","trunk","palm","cact","pine","bush","leaf","leaves","top"))}
        print(f"{f}: {sum(v for v in dd.values() if isinstance(v,int))} polys in {len(dd)} shapes; ids={r['danglingMaterialIds']}")
        print("    tree-ish:", tree if tree else "none")
        print("    sample:", dict(list(dd.items())[:10]))
print()
print("=== dangling TEXTURE links (surface renders untextured) ===")
for f, r in report.items():
    if r.get("danglingTextureCanvasIds"):
        print(f, r["danglingTextureCanvasIds"])

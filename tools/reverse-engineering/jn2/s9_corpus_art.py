"""Corpus cross-check: which .gam properties name art files, per class code."""
import struct, glob, os, json, collections

JN2 = os.path.join(
    os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")),
    "Sample", "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)", "DATA1")
OUT = os.path.dirname(os.path.abspath(__file__))

def parse(path):
    data = open(path, "rb").read()
    count = struct.unpack_from(">I", data, 4)[0]
    p = 8
    out = []
    for _ in range(count):
        cls = data[p:p+4].decode("latin1")
        pc = struct.unpack_from(">I", data, p+4)[0]
        p += 8
        props = []
        for _ in range(pc):
            nl = data[p]; p += 1
            name = data[p:p+nl].decode("latin1"); p += nl
            t, sz = struct.unpack_from(">II", data, p); p += 8
            if t == 1:
                inner = data[p]; p += 1
                val = data[p:p+inner].decode("latin1"); p += inner
            else:
                val = data[p:p+sz]; p += sz
            props.append((name, t, val))
        p += 4
        out.append((cls, props))
    return out

by_class = collections.defaultdict(lambda: collections.defaultdict(collections.Counter))
propnames = collections.defaultdict(collections.Counter)
for f in sorted(glob.glob(os.path.join(JN2, "gam", "*.gam"))):
    for cls, props in parse(f):
        for name, t, val in props:
            if t != 1 or not isinstance(val, str):
                continue
            low = val.lower()
            for ext in ('.grn', '.ase', '.omt', '.png'):
                if low.endswith(ext):
                    by_class[cls][ext][val] += 1
                    propnames[cls][name] += 1
res = {}
for cls in sorted(by_class):
    res[cls] = {ext: dict(sorted(c.items())) for ext, c in by_class[cls].items()}
    res[cls]['_props'] = dict(propnames[cls])
json.dump(res, open(os.path.join(OUT, "corpus_art.json"), "w"), indent=1)
for cls in sorted(res):
    d = res[cls]
    print(cls, {k: (len(vv) if k != '_props' else vv) for k, vv in d.items()})

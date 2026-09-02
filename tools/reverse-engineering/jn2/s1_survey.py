"""Survey: registry, RTTI type descriptors, corpus codes, literal fourCC immediates."""
import struct, glob, os, json, sys, collections, re
from jn2paths import JN2_DATA, REVERSE_ENGINEERING_ROOT

JN2 = JN2_DATA
OUT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, REVERSE_ENGINEERING_ROOT)
import pe

EXE = os.path.join(JN2, "Neutron2.exe")
b, base, secs = pe.load(EXE)
text = next(s for s in secs if s[0] == '.text')
TEXT_LO = base + text[1]
TEXT_HI = TEXT_LO + text[2]
print(f"text {TEXT_LO:#x}..{TEXT_HI:#x}")

# ---- corpus codes
def parse(path):
    data = open(path, "rb").read()
    count = struct.unpack_from(">I", data, 4)[0]
    p = 8
    objs = []
    for _ in range(count):
        cls = data[p:p+4].decode("latin1")
        pc = struct.unpack_from(">I", data, p+4)[0]
        p += 8
        for _ in range(pc):
            nl = data[p]; p += 1
            name = data[p:p+nl].decode("latin1"); p += nl
            t, sz = struct.unpack_from(">II", data, p); p += 8
            if t == 1:
                inner = data[p]; p += 1
                p += inner
            else:
                p += sz
        p += 4
        objs.append(cls)
    return objs

corpus = collections.Counter()
for f in sorted(glob.glob(os.path.join(JN2, "gam", "*.gam"))):
    for c in parse(f):
        corpus[c] += 1
print(f"corpus classes: {len(corpus)}")

# ---- registry
REG_OFF = 0x13ca50
STRIDE = 0x24
registry = {}
reg_order = []
o = REG_OFF
while True:
    code = b[o:o+4][::-1].decode("ascii", "replace")
    name = b[o+4:o+STRIDE].split(b"\0")[0].decode("ascii", "replace")
    if code == '----':
        o += STRIDE; continue
    if not (all(0x20 <= ord(c) < 0x7F for c in code) and name.startswith('C')):
        break
    registry[code] = name
    reg_order.append((pe.off2va(secs, base, o), code, name))
    o += STRIDE
print(f"registry: {len(registry)} rows, VA {pe.off2va(secs,base,REG_OFF):#x}..{pe.off2va(secs,base,o):#x}")

# ---- RTTI type descriptors
rtti = {}
for m in re.finditer(rb'\.\?AV(C3D[A-Za-z0-9_]*|[A-Za-z0-9_]+)@@', b):
    name = m.group(1).decode()
    va = pe.off2va(secs, base, m.start())
    # type descriptor object starts 8 bytes before the name
    rtti.setdefault(name, []).append((m.start(), va))
print(f"RTTI type descriptors: {len(rtti)}")

# ---- literal fourCC immediates in .text
def imm_le(code):
    return struct.pack('<I', struct.unpack('>I', code.encode())[0])

allcodes = sorted(set(list(corpus.keys()) + list(registry.keys())))
hits = collections.defaultdict(list)
for code in allcodes:
    imm = imm_le(code)
    start = 0
    while True:
        i = b.find(imm, start)
        if i < 0: break
        va = pe.off2va(secs, base, i)
        if va and TEXT_LO <= va < TEXT_HI:
            # what precedes?
            hits[code].append((i, va, b[max(0,i-3):i].hex()))
        start = i + 1

json.dump({
    "corpus": corpus,
    "registry": registry,
    "regOrder": [[hex(v), c, n] for v, c, n in reg_order],
    "rtti": {k: [hex(v) for _, v in vs] for k, vs in sorted(rtti.items())},
    "textImm": {k: [[hex(v), pre] for _, v, pre in vs] for k, vs in sorted(hits.items())},
}, open(os.path.join(OUT, "survey.json"), "w"), indent=1)

print("\n-- corpus codes NOT in registry:")
missing = [c for c in corpus if c not in registry]
print(sorted(missing))
print("\n-- RTTI C3D* names:", len([k for k in rtti if k.startswith('C3D')]))
print("\n-- codes with .text immediates:", len(hits))
for c in sorted(hits):
    pres = collections.Counter(p for _, _, p in hits[c])
    print(f"  {c} n={len(hits[c])} pre={dict(pres)}")

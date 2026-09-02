"""Art bindings: attribute every art-asset string reference to a factory class."""
import json, os, struct, re, collections, bisect
from jn2lib import *

OUT = os.path.dirname(os.path.abspath(__file__))
F = json.load(open(os.path.join(OUT, "factory_raw.json")))
cases = F["cases"]

# ---------- function boundaries in .text ----------
starts = set()
i = o(TEXT_LO)
end = o(TEXT_LO) + 0xc8efe
while i < end - 2:
    if b[i] == 0xCC and b[i+1] == 0xCC:
        j = i
        while j < end and b[j] == 0xCC:
            j += 1
        va = v(j)
        if va:
            starts.add(va)
        i = j
    else:
        i += 1
starts.add(TEXT_LO)
for c in cases.values():
    starts.add(int(c['ctor'], 16))
FSTART = sorted(starts)
print(f"function starts: {len(FSTART)}")

def owner(va):
    k = bisect.bisect_right(FSTART, va) - 1
    return FSTART[k] if k >= 0 else None

def fn_end(fs):
    k = bisect.bisect_right(FSTART, fs)
    return FSTART[k] if k < len(FSTART) else TEXT_HI

# ---------- art strings ----------
ART = {}
for ext, kind in (('omt', 'omt'), ('ase', 'ase'), ('grn', 'grn'), ('png', 'png')):
    for m in re.finditer((r'[ -~]{1,60}\.' + ext + r'\x00').encode(), b):
        va = v(m.start())
        if va:
            ART[va] = (kind, m.group(0)[:-1].decode())
print(f"art strings: {len(ART)}")

GENERIC_OMT = {'sprites.omt', 'retainedsprites.omt', 'icons.omt', 'permanenticons.omt',
               'soundeffects.omt', 'music.omt', 'alpha.omt', 'screens.omt', 'splash.omt',
               'effects.omt', 'musiclogo.omt'}

# ---------- xrefs: push imm32 / mov reg,imm32 in .text ----------
xrefs = collections.defaultdict(list)      # string VA -> [site VA]
for sva in ART:
    needle = struct.pack('<I', sva)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0:
            break
        site = v(i)
        if site and TEXT_LO <= site < TEXT_HI:
            xrefs[sva].append(site)
        st = i + 1

# ---------- call graph (direct calls only) ----------
calls = collections.defaultdict(set)       # fn -> callees
callers = collections.defaultdict(set)
i = o(TEXT_LO)
while i < end - 5:
    if b[i] == 0xE8:
        rel = struct.unpack_from('<i', b, i + 1)[0]
        src = v(i)
        dst = v(i + 5) + rel if v(i + 5) else None
        if src and dst and TEXT_LO <= dst < TEXT_HI:
            f = owner(src)
            if f is not None and dst in starts:
                calls[f].add(dst)
                callers[dst].add(f)
    i += 1
print(f"call edges from {len(calls)} functions")

CTORS = {int(d['ctor'], 16): c for c, d in cases.items()}

def collect(fn, depth):
    """art strings referenced by fn, plus callees up to `depth` that no other ctor owns"""
    seen = set()
    frontier = [(fn, 0)]
    found = []
    while frontier:
        f, d = frontier.pop()
        if f in seen:
            continue
        seen.add(f)
        lo, hi = f, fn_end(f)
        for sva, sites in xrefs.items():
            for s in sites:
                if lo <= s < hi:
                    found.append((ART[sva][0], ART[sva][1], hex(s), hex(f), d))
        if d < depth:
            for cal in calls.get(f, ()):
                if cal in CTORS and cal != fn:
                    continue                       # never cross into another class's ctor
                if len(callers.get(cal, ())) > 6:
                    continue                       # shared helper
                frontier.append((cal, d + 1))
    return found

# shape-id push adjacent to an omt push (JN1 idiom)
def omt_index(site_va, limit=0x60):
    pc = site_va
    ins0 = next(iter(dis(pc, n=1)), None)
    if ins0 is None:
        return None
    pc = site_va - 1                              # the push opcode
    pc = site_va + 4
    for _ in range(24):
        ins = next(iter(dis(pc, n=1)), None)
        if ins is None:
            return None
        if ins.mnemonic == 'push' and (ins.op_str.startswith('0x') or ins.op_str.isdigit()):
            try:
                iv = int(ins.op_str, 16) if ins.op_str.startswith('0x') else int(ins.op_str)
            except ValueError:
                iv = None
            if iv is not None and iv < 0x400:
                nxt = next(iter(dis(ins.address + ins.size, n=1)), None)
                if nxt is not None and nxt.mnemonic == 'push' and nxt.op_str in ('eax', 'ecx', 'edx', 'esi'):
                    return iv
        if ins.address > site_va + limit:
            return None
        pc = ins.address + ins.size
    return None

art = {}
for code, d in sorted(cases.items()):
    fn = int(d['ctor'], 16)
    hits = collect(fn, 2)
    omts = []
    for kind, name, site, f, dep in hits:
        bn = os.path.basename(name.replace('\\', '/'))
        if kind == 'omt':
            omts.append((bn, site, omt_index(int(site, 16)), dep))
    art[code] = dict(
        cls=d['name'], ctor=d['ctor'],
        omt=[dict(container=n, site=s, shapeId=ix, depth=dep) for n, s, ix, dep in omts],
        ase=sorted({os.path.basename(n.replace('\\', '/')) for k, n, s, f, dep in hits if k == 'ase'}),
        grn=sorted({os.path.basename(n.replace('\\', '/')) for k, n, s, f, dep in hits if k == 'grn'}),
        png=sorted({os.path.basename(n.replace('\\', '/')) for k, n, s, f, dep in hits if k == 'png'}),
    )

json.dump(art, open(os.path.join(OUT, "art_raw.json"), "w"), indent=1)
n_any = sum(1 for a in art.values() if a['omt'] or a['ase'] or a['grn'] or a['png'])
print(f"classes with art: {n_any}/{len(art)}")
for c in sorted(art):
    a = art[c]
    if a['omt'] or a['ase'] or a['grn'] or a['png']:
        print(f"{c} {a['cls']:26} omt={[(x['container'],x['shapeId']) for x in a['omt']][:4]} "
              f"ase={a['ase'][:4]} grn={a['grn'][:4]} png={a['png'][:4]}")

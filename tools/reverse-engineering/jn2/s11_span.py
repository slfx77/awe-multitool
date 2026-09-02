"""Second art pass: attribute leftover art references by the JN1 rule -
every reference between one class's ctor and the next class's ctor belongs to that class.
Only references no call-graph walk already claimed are added, tagged via="linear-span".
"""
import json, os, struct, re, collections, bisect
from jn2lib import *

OUT = os.path.dirname(os.path.abspath(__file__))
art = json.load(open(os.path.join(OUT, "art.json")))
F = json.load(open(os.path.join(OUT, "factory_raw.json")))
cases = F["cases"]

CT = sorted((int(d['ctor'], 16), c) for c, d in cases.items())
CTVA = [x[0] for x in CT]

def span_owner(va):
    k = bisect.bisect_right(CTVA, va) - 1
    return CT[k][1] if k >= 0 else None

claimed = set()
for c, d in art.items():
    for grp in ('animations', 'textures', 'omtShapes', 'memberDefaults', 'otherRefs'):
        for r in d.get(grp, []) or []:
            if 'site' in r:
                claimed.add(r['site'])
    for r in d.get('spriteDatabase', []):
        pass

ART = {}
for ext in ('omt', 'ase', 'grn', 'png'):
    for m in re.finditer((r'[ -~]{1,60}\.' + ext + r'\x00').encode(), b):
        va = v(m.start())
        if va:
            ART[va] = (ext, m.group(0)[:-1].decode())

def ins_at(va):
    return next(iter(dis(va, n=1)), None)

added = collections.Counter()
for sva, (ext, nm) in ART.items():
    needle = struct.pack('<I', sva)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0:
            break
        st = i + 1
        site = v(i)
        if not (site and TEXT_LO <= site < TEXT_HI):
            continue
        if b[i-1] not in (0x68, 0xBF, 0xBE, 0xBB, 0xB8, 0xB9, 0xBA):
            continue
        anchor = site - 1
        if hex(anchor) in claimed:
            continue
        code = span_owner(anchor)
        if code is None or anchor >= CTVA[-1] + 0x8000:
            continue
        base_name = os.path.basename(nm.replace('\\', '/'))
        role = 'ref'
        anim = None
        if b[i-1] == 0x68:
            pc = anchor
            target = None
            for _ in range(10):
                ins = ins_at(pc)
                if ins is None:
                    break
                if ins.mnemonic == 'call':
                    target = ins.op_str
                    break
                pc = ins.address + ins.size
            if target and target.endswith('0xe0]'):
                role = 'anim'
                nx = ins_at(anchor + 5)
                if nx is not None and nx.mnemonic == 'push' and nx.op_str.startswith('0x'):
                    anim = cstr(int(nx.op_str, 16), 40)
            elif target and target.endswith('0xfc]'):
                role = 'texture'
            elif target == '0x4a4180':
                role = 'omtShape'
        rec = dict(file=base_name, ext=ext, role=role, anim=anim, site=hex(anchor), via='linear-span')
        art[code].setdefault('spanRefs', []).append(rec)
        if ext == 'grn' and base_name not in art[code]['granny']:
            art[code]['granny'].append(base_name)
        if ext == 'ase' and base_name not in art[code]['ase']:
            art[code]['ase'].append(base_name)
        if ext == 'png' and base_name not in art[code]['png']:
            art[code]['png'].append(base_name)
        added[code] += 1

for c, d in art.items():
    d['granny'] = sorted(set(d['granny']))
    d['ase'] = sorted(set(d['ase']))
    d['png'] = sorted(set(d['png']))
    if d['artKind'] == 'none':
        d['artKind'] = ('granny' if d['granny'] else 'ase-mesh' if d['ase']
                        else 'sprite' if d['spriteDatabase'] or d['omtShapes'] else 'none')
    if d['granny']:
        d['grannyBound'] = True
        d['artKind'] = 'granny' if d['artKind'] in ('none',) else d['artKind']

json.dump(art, open(os.path.join(OUT, "art.json"), "w"), indent=1)
print("span-added refs:", sum(added.values()), "over", len(added), "classes")
print("still none:", sorted(c for c, d in art.items() if d['artKind'] == 'none'))
print("still none WITH corpus rows:", sorted(c for c, d in art.items() if d['artKind'] == 'none' and d['corpusRows']))
print("granny-bound:", sorted(c for c, d in art.items() if d['grannyBound']))

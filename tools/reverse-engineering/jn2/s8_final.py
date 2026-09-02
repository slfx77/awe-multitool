"""Final JN2 pass: factory.json + art.json.

Idioms verified in Neutron2.exe (imagebase 0x400000):
  animation  push "<MESH>.ase|.grn" ; push "<ANIMNAME>" ; mov ecx,obj ; call [vtbl+0xE0]
  texture    push 0 ; push "<TEX>.png"            ; mov ecx,obj ; call [vtbl+0xFC]
  container  push "<name>.omt" ; call 0x4a4180 ; push <shapeId> ; push eax ; call 0x4b2c80
  sprite db  mov edi,"<name>.omt" ; rep movsb -> this+0x598, with
             mov [this+0x594],<SpriteIndex>  and  mov [this+0x590],<n>
  granny db  mov edi,"<model>.grn" ; rep movsb -> a member
"""
import json, os, struct, re, collections, bisect
from jn2lib import *

OUT = os.path.dirname(os.path.abspath(__file__))
F = json.load(open(os.path.join(OUT, "factory_raw.json")))
R = json.load(open(os.path.join(OUT, "rtti_check.json")))
S = json.load(open(os.path.join(OUT, "survey.json")))
cases, corpus = F["cases"], S["corpus"]

# ---------------- palette table (3 sections, '----' separated) ----------------
PAL_VA = 0x53c618
STRIDE = 0x24
palette = {}
pal_rows = []
section = 0
p = o(PAL_VA)
while True:
    tag = b[p:p+4]
    if tag == b'\xff\xff\xff\xff':
        break
    code = tag[::-1].decode('latin1')
    name = b[p+4:p+STRIDE].split(b'\0')[0].decode('latin1')
    if code == '----':
        section += 1
    else:
        palette[code] = name
        pal_rows.append((hex(v(p)), section, code, name))
    p += STRIDE
PAL_END = v(p)

# ---------------- function boundaries + call graph ----------------
starts = set()
tlo, thi = o(TEXT_LO), o(TEXT_LO) + 0xc8efe
i = tlo
while i < thi - 2:
    if b[i] == 0xCC and b[i+1] == 0xCC:
        j = i
        while j < thi and b[j] == 0xCC:
            j += 1
        if v(j):
            starts.add(v(j))
        i = j
    else:
        i += 1
starts.add(TEXT_LO)
CTOR_OF = {int(d['ctor'], 16): c for c, d in cases.items()}
starts |= set(CTOR_OF)
FSTART = sorted(starts)

def owner(va):
    k = bisect.bisect_right(FSTART, va) - 1
    return FSTART[k] if k >= 0 else None

def fn_end(fs):
    k = bisect.bisect_right(FSTART, fs)
    return FSTART[k] if k < len(FSTART) else TEXT_HI

calls, callers = collections.defaultdict(set), collections.defaultdict(set)
i = tlo
while i < thi - 5:
    if b[i] == 0xE8:
        rel = struct.unpack_from('<i', b, i + 1)[0]
        src, nxt = v(i), v(i + 5)
        if src and nxt:
            dst = nxt + rel
            if dst in starts:
                f = owner(src)
                if f is not None:
                    calls[f].add(dst)
                    callers[dst].add(f)
    i += 1

def reach(fn, depth=3):
    seen, frontier = set(), [(fn, 0)]
    while frontier:
        f, d = frontier.pop()
        if f in seen:
            continue
        seen.add(f)
        if d < depth:
            for cal in calls.get(f, ()):
                if cal in CTOR_OF and cal != fn:
                    continue
                if len(callers.get(cal, ())) > 8:
                    continue
                frontier.append((cal, d + 1))
    return seen

REACH = {c: reach(int(d['ctor'], 16)) for c, d in cases.items()}
FN_OWNERS = collections.defaultdict(set)
for c, fns in REACH.items():
    for f in fns:
        FN_OWNERS[f].add(c)

# ---------------- art strings + push sites ----------------
ART = {}
for ext in ('omt', 'ase', 'grn', 'png'):
    for m in re.finditer((r'[ -~]{1,60}\.' + ext + r'\x00').encode(), b):
        va = v(m.start())
        if va:
            ART[va] = (ext, m.group(0)[:-1].decode())

def anystr(va, maxlen=64):
    s = cstr(va, maxlen)
    return s

def ins_at(va):
    return next(iter(dis(va, n=1)), None)

records = []          # (fnVA, kind, payload dict)
for sva, (ext, nm) in ART.items():
    needle = struct.pack('<I', sva)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0:
            break
        site = v(i)
        st = i + 1
        if not (site and TEXT_LO <= site < TEXT_HI):
            continue
        base_name = os.path.basename(nm.replace('\\', '/'))
        pushva = site - 1
        if b[i-1] == 0x68:                       # push imm32
            # look ahead for the consuming call
            pc = pushva
            prev = None
            target = None
            args = []
            for _ in range(10):
                ins = ins_at(pc)
                if ins is None:
                    break
                if ins.mnemonic == 'push':
                    args.append(ins.op_str)
                if ins.mnemonic == 'call':
                    target = ins.op_str
                    break
                pc = ins.address + ins.size
            fn = owner(pushva)
            if target and target.endswith('0xe0]'):
                anim = None
                nx = ins_at(pushva + 5)
                if nx is not None and nx.mnemonic == 'push' and nx.op_str.startswith('0x'):
                    anim = anystr(int(nx.op_str, 16), 40)
                records.append((fn, 'anim', dict(file=base_name, ext=ext, anim=anim, site=hex(pushva))))
            elif target and target.endswith('0xfc]'):
                records.append((fn, 'texture', dict(file=base_name, ext=ext, site=hex(pushva))))
            elif ext == 'omt' and target == '0x4a4180':
                shape = None
                pc = pushva + 5
                for _ in range(12):
                    ins = ins_at(pc)
                    if ins is None:
                        break
                    if ins.mnemonic == 'push' and ins.op_str not in ('eax', 'ecx', 'edx', 'esi', 'edi', 'ebx'):
                        try:
                            ivv = int(ins.op_str, 16) if ins.op_str.startswith('0x') else int(ins.op_str)
                        except ValueError:
                            ivv = None
                        nx = ins_at(ins.address + ins.size)
                        if ivv is not None and ivv < 0x1000 and nx is not None and nx.mnemonic == 'push' \
                           and nx.op_str in ('eax', 'ecx', 'edx', 'esi'):
                            shape = ivv
                            break
                    pc = ins.address + ins.size
                records.append((fn, 'omtShape', dict(container=base_name, shapeId=shape, site=hex(pushva))))
            else:
                records.append((fn, 'push', dict(file=base_name, ext=ext, call=target, site=hex(pushva))))
        elif b[i-1] in (0xBF, 0xBE, 0xBB, 0xB8, 0xB9, 0xBA):   # mov reg, imm32  -> rep movs copy
            movva = site - 1
            fn = owner(movva)
            idx = None
            pc = max(fn, movva - 0x60)
            while pc < movva:
                ins = ins_at(pc)
                if ins is None:
                    break
                if ins.mnemonic == 'mov' and '+ 0x594]' in ins.op_str and ', 0x' in ins.op_str:
                    try:
                        idx = int(ins.op_str.split(', ')[-1], 16)
                    except ValueError:
                        pass
                pc = ins.address + ins.size
            pc = movva
            for _ in range(20):
                ins = ins_at(pc)
                if ins is None:
                    break
                if ins.mnemonic == 'mov' and '+ 0x594]' in ins.op_str and ', 0x' in ins.op_str and idx is None:
                    try:
                        idx = int(ins.op_str.split(', ')[-1], 16)
                    except ValueError:
                        pass
                pc = ins.address + ins.size
            records.append((fn, 'defaultDb', dict(file=base_name, ext=ext, spriteIndex=idx, site=hex(movva))))
        st = i + 1

byfn = collections.defaultdict(list)
for fn, kind, d in records:
    byfn[fn].append((kind, d))

# ---------------- assemble ----------------
GENERIC = {'sprites.omt', 'retainedsprites.omt', 'icons.omt', 'soundeffects.omt',
           'music.omt', 'alpha.omt', 'screens.omt', 'splash.omt', 'effects.omt',
           'musiclogo.omt', 'permanentobjects.omt', 'permanenticons.omt'}

art = {}
for code, d in sorted(cases.items()):
    ctor = int(d['ctor'], 16)
    fns = REACH[code]
    anims, texs, omts, dbs, other = [], [], [], [], []
    shared = set()
    for f in fns:
        excl = FN_OWNERS.get(f, {code}) == {code}
        for kind, rec in byfn.get(f, ()):
            r = dict(rec)
            r['fn'] = hex(f)
            if not excl:
                r['sharedWith'] = sorted(FN_OWNERS[f] - {code})
                shared |= set(r['sharedWith'])
            (anims if kind == 'anim' else texs if kind == 'texture'
             else omts if kind == 'omtShape' else dbs if kind == 'defaultDb' else other).append(r)
    grn = sorted({a['file'] for a in anims if a['ext'] == 'grn'} |
                 {x['file'] for x in dbs if x['ext'] == 'grn'} |
                 {x['file'] for x in other if x['ext'] == 'grn'})
    ase = sorted({a['file'] for a in anims if a['ext'] == 'ase'} |
                 {x['file'] for x in other if x['ext'] == 'ase'} |
                 {x['file'] for x in dbs if x['ext'] == 'ase'})
    png = sorted({t['file'] for t in texs} | {x['file'] for x in other if x['ext'] == 'png'} |
                 {x['file'] for x in dbs if x['ext'] == 'png'})
    own_omt = sorted({x['container'] for x in omts if x['container'].lower() not in GENERIC})
    spritedb = sorted({(x['file'], x.get('spriteIndex')) for x in dbs if x['ext'] == 'omt'},
                      key=lambda t: (t[0], -1 if t[1] is None else t[1]))
    kind = ('granny' if grn else 'ase-mesh' if ase else 'omt-shape' if own_omt
            else 'sprite' if spritedb or omts else 'none')
    art[code] = dict(
        code=code, cls=R.get(code, {}).get('rttiOwn') or d['name'], ctor=d['ctor'],
        artKind=kind, granny=grn, ase=ase, png=png,
        omtShapes=[{k: x[k] for k in ('container', 'shapeId', 'site', 'fn')} for x in omts],
        spriteDatabase=[{'container': f, 'defaultSpriteIndex': ix} for f, ix in spritedb],
        animations=[{'anim': a.get('anim'), 'mesh': a['file'], 'site': a['site'],
                     'fn': a['fn'], **({'sharedWith': a['sharedWith']} if 'sharedWith' in a else {})}
                    for a in sorted(anims, key=lambda x: x['site'])],
        textures=[{'file': t['file'], 'site': t['site'], 'fn': t['fn'],
                   **({'sharedWith': t['sharedWith']} if 'sharedWith' in t else {})}
                  for t in sorted(texs, key=lambda x: x['site'])],
        memberDefaults=[x for x in dbs if x['ext'] != 'omt'],
        otherRefs=other,
        sharedEvidenceWith=sorted(shared),
        corpusRows=corpus.get(code, 0),
    )

json.dump(art, open(os.path.join(OUT, "art.json"), "w"), indent=1)

# ---------------- factory.json ----------------
classes = []
for code in sorted(cases):
    d = cases[code]
    rt = R.get(code, {})
    pushed = d['name']
    rtti = rt.get('rttiOwn')
    ev = [f"factory case at {d['cmpVa']} ({d['edge']}) -> block {d['block']}",
          f"push {d['size']} sizeof; call operator new 0x4b3aa0; push 1; mov ecx,eax; call ctor {d['ctor']}",
          f"registers class id {d['classId']} and pushes its own name literal \"{pushed}\" at {d['nameVa']}"]
    if rtti:
        ev.append(f"ctor installs vtable {rt['vtable']} whose RTTI type descriptor is .?AV{rtti}@@")
    if code in palette:
        ev.append(f"name->code palette row \"{palette[code]}\"")
    classes.append(dict(
        code=code,
        **{'class': rtti or pushed},
        ctorVa=d['ctor'],
        sizeof=d['size'],
        classId=d['classId'],
        factoryCaseVa=d['cmpVa'],
        creationBlockVa=d['block'],
        vtable=rt.get('vtable'),
        rttiName=rtti,
        ctorNameLiteral=pushed,
        paletteName=palette.get(code),
        corpusRows=corpus.get(code, 0),
        artKind=art[code]['artKind'],
        evidence='; '.join(ev),
    ))

unmatched = [dict(code=c, paletteName=palette[c], corpusRows=corpus.get(c, 0),
                  reason="palette row at 0x53cbdc has no case in the factory compare tree and the "
                         "immediate '3CML' occurs nowhere in .text - a cut class")
             for c in sorted(palette) if c not in cases]

out = dict(
    exe=os.path.join(JN2, "Neutron2.exe"), imageBase="0x400000",
    factoryVa=F['factoryVa'], factoryEndVa="0x49590a",
    operatorNew=F['operatorNew'], defaultArmVa=F['defaultArm'],
    defaultArmString=F['defaultString'],
    registrationTailVa="0x4958ef",
    paletteVa=hex(PAL_VA), paletteEndVa=hex(PAL_END), paletteRows=len(palette),
    paletteSections=3,
    classes=classes, unmatched=unmatched,
    notes="",
)
json.dump(out, open(os.path.join(OUT, "factory.json"), "w"), indent=1)

print("classes:", len(classes), "unmatched:", len(unmatched))
print("corpus covered:", len(set(corpus) & set(cases)), "/", len(corpus))
k = collections.Counter(a['artKind'] for c, a in art.items() if c in corpus)
print("art kinds over the 87 corpus classes:", dict(k))
print("granny-bound corpus classes:", sorted(c for c in corpus if art[c]['artKind'] == 'granny'))
json.dump(pal_rows, open(os.path.join(OUT, "palette.json"), "w"), indent=1)

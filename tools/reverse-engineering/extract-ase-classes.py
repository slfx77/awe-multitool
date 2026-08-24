import struct, os, re, json, collections
import pe
from strings import strings

ROOT = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'
EXE = os.path.join(ROOT, 'Neutron.exe')
b, base, secs = pe.load(EXE)
_, ss = strings(EXE, 1)
STR = {0x400000 + o: s for o, s in ss}

text = [s for s in secs if s[0] == '.text'][0]
lo, hi = text[3], text[3] + text[4]

CALL_TEX = re.compile(rb'\xff[\x90-\x97]\xf0\x00\x00\x00')
CALL_ANIM = re.compile(rb'\xff[\x90-\x97]\xd8\x00\x00\x00')

def sites(pattern):
    return [m.start() for m in pattern.finditer(b, lo, hi)]

def preceding_pushes(off, want=2, back=32):
    """Walk back collecting push imm32 (68) and push imm8 (6A) in order."""
    out = []
    i = off - 1
    seg = b[max(lo, off - back):off]
    k = len(seg)
    # scan forward through the window recording pushes, keep the last ones
    j = 0
    found = []
    while j < len(seg):
        if seg[j] == 0x68 and j + 5 <= len(seg):
            found.append(('i32', struct.unpack_from('<I', seg, j + 1)[0], j))
            j += 5
        elif seg[j] == 0x6A and j + 2 <= len(seg):
            found.append(('i8', seg[j + 1], j))
            j += 2
        else:
            j += 1
    return found

tex = []
for off in sites(CALL_TEX):
    f = preceding_pushes(off)
    cands = [x for x in f if x[0] == 'i32' and STR.get(x[1], '').lower().endswith('.png')]
    if not cands:
        continue
    name = STR[cands[-1][1]]
    npos = cands[-1][2]
    slots = [x for x in f if x[2] < npos]
    slot = slots[-1][1] if slots else None
    tex.append((pe.off2va(secs, base, off), slot, name))

anim = []
for off in sites(CALL_ANIM):
    f = preceding_pushes(off)
    cands = [x for x in f if x[0] == 'i32' and STR.get(x[1], '').lower().endswith('.ase')]
    if not cands:
        continue
    name = STR[cands[-1][1]]
    npos = cands[-1][2]
    tags = [x for x in f if x[0] == 'i32' and x[2] < npos and STR.get(x[1])]
    tag = STR[tags[-1][1]] if tags else None
    anim.append((pe.off2va(secs, base, off), tag, name))

tex.sort(); anim.sort()
print('texture sites', len(tex), 'anim sites', len(anim))

events = sorted([(a, 'A', t, n) for a, t, n in anim] + [(a, 'T', s, n) for a, s, n in tex])
groups = []
cur = []
last = None
for e in events:
    if last is not None and e[0] - last > 0x400:
        groups.append(cur); cur = []
    cur.append(e); last = e[0]
if cur:
    groups.append(cur)

out = []
for g in groups:
    ases = [(x[2], x[3]) for x in g if x[1] == 'A']
    texs = [(x[2], x[3]) for x in g if x[1] == 'T']
    out.append(dict(va=hex(g[0][0]), textures=texs, ases=ases))
json.dump(out, open(os.path.join(os.path.dirname(__file__), 'classcalls.json'), 'w'), indent=1)
for o in out:
    print(o['va'], 'TEX', o['textures'])
    print('      ASE', [f'{t}:{n}' for t, n in o['ases']])

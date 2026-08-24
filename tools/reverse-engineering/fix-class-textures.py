# Repairs the per-mesh texture in ase-classes.json.
#
# Constructors register skins into numbered slots:
#     push <slot>; push <pngAddr>; call [reg+0xF0]
# Slot 0 is the skin the engine draws by default; higher slots are swapped in by
# gameplay (jimyshock.png is Jimmy's electrocution gag, comandertalk.png the
# commander's talking face). The original derivation took the last texture a
# constructor registered, which dressed Jimmy as an X-ray skeleton.
#
# A class's meshes and textures interleave in registration order, and the
# proximity grouping cannot always split adjacent constructors, so each mesh
# takes the nearest slot-0 texture registration by code address rather than the
# group's first: sparrow.ase sits in a merged bird-and-powerline group whose
# first slot-0 texture is the powerline's.
#
# Rewrites src/AweMultitool/Assets/ase-classes.json in place.

import json, os, re, struct, bisect
import pe
from strings import strings

ROOT = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'
EXE = os.path.join(ROOT, 'Neutron.exe')
TABLE = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                     '..', '..', 'src', 'AweMultitool', 'Assets', 'ase-classes.json')

b, base, secs = pe.load(EXE)
_, ss = strings(EXE, 1)
STR = {0x400000 + o: s for o, s in ss}

text = next(s for s in secs if s[0] == '.text')
lo, hi = text[3], text[3] + text[4]

CALL_TEX = re.compile(rb'\xff[\x90-\x97]\xf0\x00\x00\x00')
CALL_ANIM = re.compile(rb'\xff[\x90-\x97]\xd8\x00\x00\x00')


def pushes_before(off, back=32):
    seg = b[max(lo, off - back):off]
    found = []
    j = 0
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


tex_sites = []      # (va, slot, png)
for m in CALL_TEX.finditer(b, lo, hi):
    found = pushes_before(m.start())
    cands = [x for x in found if x[0] == 'i32' and STR.get(x[1], '').lower().endswith('.png')]
    if not cands:
        continue
    name = STR[cands[-1][1]]
    npos = cands[-1][2]
    slots = [x for x in found if x[2] < npos]
    slot = slots[-1][1] if slots else None
    tex_sites.append((pe.off2va(secs, base, m.start()), slot, name))

ase_sites = {}      # lower-case ase name -> va of its registration
for m in CALL_ANIM.finditer(b, lo, hi):
    found = pushes_before(m.start())
    cands = [x for x in found if x[0] == 'i32' and STR.get(x[1], '').lower().endswith('.ase')]
    if not cands:
        continue
    ase_sites[STR[cands[-1][1]].lower()] = pe.off2va(secs, base, m.start())

# Group registration sites the same way the extractor does: a gap over 0x400
# starts a new constructor (or a merged run of small adjacent ones).
events = sorted(
    [(va, 'T', slot, name) for va, slot, name in tex_sites] +
    [(va, 'A', None, name) for name, va in ase_sites.items()])
groups = []
current = []
last = None
for event in events:
    if last is not None and event[0] - last > 0x400:
        groups.append(current)
        current = []
    current.append(event)
    last = event[0]
if current:
    groups.append(current)

tex_sorted = sorted((va, name) for va, slot, name in tex_sites)
tex_vas = [va for va, _ in tex_sorted]

# The class primary is the first slot-0 texture of the mesh's group; variants
# registered right beside a mesh (the bird class binds bats, sparrow and
# vulture skins each next to their meshes) win over it by proximity.
primary_by_va = {}
for group in groups:
    texs = [(va, slot, name) for va, kind, slot, name in group if kind == 'T']
    primary = next((name for va, slot, name in texs if slot in (0, None)), None)
    if primary is None and texs:
        primary = texs[0][2]
    for va, kind, _, name in group:
        if kind == 'A':
            primary_by_va[va] = primary


def nearest_texture(va, reach=0x120):
    i = bisect.bisect_left(tex_vas, va)
    best = None
    for j in (i - 1, i):
        if 0 <= j < len(tex_sorted):
            distance = abs(tex_sorted[j][0] - va)
            if distance <= reach and (best is None or distance < best[0]):
                best = (distance, tex_sorted[j][1])
    return best[1] if best else None


# The bird constructor registers bats.png through a `jmp` into a shared tail
# (VA 0x44181d: push 0; push "bats.png"; jmp +0x6c) instead of the inline
# call the scan matches, so proximity mis-buckets the bat and second vulture
# meshes under sparrow.png. Pinned by hand from that disassembly.
OVERRIDES = {
    'batsfly.ase': 'bats.png',
    'batstop.ase': 'bats.png',
    'vulture02.ase': 'vulture.png',
}

rows = json.load(open(TABLE))
changed = 0
for row in rows:
    if not row['class']:
        continue
    va = ase_sites.get(row['ase'].lower())
    if va is None:
        continue
    texture = OVERRIDES.get(row['ase'].lower()) or nearest_texture(va) or primary_by_va.get(va)
    if texture and texture != row['texture']:
        print(f"{row['ase']:24} {row['texture'] or '(none)'} -> {texture}")
        row['texture'] = texture
        changed += 1

json.dump(rows, open(TABLE, 'w'), indent=1)
print(f'{changed} rows repaired')

# Recovers the .gam entity class tables from Neutron.exe.
#
# Three independent structures are read:
#
# 1. The class registry: an array of {char[4] code, char[32] name} records in .data
#    (VA 0x4f2928, stride 0x24) that the engine itself uses to describe entity classes.
#    This is the only place the mapping from a .gam fourCC ('3PHO') to a C++ class
#    (C3DPhoneBooth) exists.
#
# 2. The entity factory: a compare-tree over the fourCC read big-endian into eax
#    (3D <imm32> followed by jcc). Each creation block does `push size; call new;
#    ...; call ctor`, which yields the constructor VA per class code. (A second,
#    similar-looking 81 FA compare-tree elsewhere is a sizeof lookup — its equal
#    paths all converge on `add eax, size; ret` tails, not constructors.)
#
# 3. Constructor bodies: classes whose art is compiled in reference it there.
#    Two idioms appear:
#      push "<name>.omt" ; call strcpy-ish       -> the class's container
#      ... 6A <idx> / 68 <imm32> ; push eax      -> the shape chunk id inside it
#    Classes whose art is an .ASE mesh are already covered by ase-classes.json and
#    are joined by class name, not re-derived here.
#
# A fourth table rides along: each level-loader function loads its sky container
# (omt\bluesky3.omt etc.) just before its own level container, so pairing each sky
# string ref with the level ref that follows it recovers the level->sky map.
#
# Output: ../src/AweMultitool/Assets/gam-classes.json

import struct, os, re, json, sys, collections, argparse

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pe

# The corpus root is derived from this script's location rather than hardcoded, so the script runs
# wherever the repository is checked out. --build selects which game's executable to read; the
# defaults reproduce the committed Jimmy Neutron gam-classes.json byte for byte.
REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
ASSETS = os.path.join(REPO_ROOT, 'src', 'AweMultitool', 'Assets')
DEFAULT_BUILD = 'Jimmy Neutron Boy Genius (2001-10-2, PC - Final)'

_ap = argparse.ArgumentParser(description='Recover the .gam entity class tables from an AWE executable.')
_ap.add_argument('--build', default=DEFAULT_BUILD,
                 help='the Sample/Builds/<name> directory holding the executable')
_ap.add_argument('--exe', default='Neutron.exe', help='the executable within the build DATA1')
_ap.add_argument('--out', default=os.path.join(ASSETS, 'gam-classes.json'),
                 help='the class-registry JSON to write')
_args = _ap.parse_args()

ROOT = os.path.join(REPO_ROOT, 'Sample', 'Builds', _args.build, 'DATA1')
EXE = os.path.join(ROOT, _args.exe)
OUT = _args.out

b, base, secs = pe.load(EXE)
text = next(s for s in secs if s[0] == '.text')
TEXT_LO = base + text[1]
TEXT_HI = TEXT_LO + text[2]


def cstr(va, maxlen=96):
    off = pe.va2off(secs, base, va)
    if off is None:
        return None
    end = b.find(b'\0', off, off + maxlen)
    if end < 0:
        return None
    try:
        return b[off:end].decode('ascii')
    except UnicodeDecodeError:
        return None


# ---------------------------------------------------------------- 1. registry

REGISTRY_VA = 0x4F2928
STRIDE = 0x24

def read_registry():
    rows = {}
    o = pe.va2off(secs, base, REGISTRY_VA)
    while True:
        code = b[o:o + 4][::-1].decode('ascii', 'replace')
        name = b[o + 4:o + STRIDE].split(b'\0')[0].decode('ascii', 'replace')
        if code == '----':          # section separator inside the table
            o += STRIDE
            continue
        if not (all(0x20 <= ord(c) < 0x7F for c in code) and name.startswith('C')):
            break
        rows[code] = name
        o += STRIDE
    return rows


# ----------------------------------------------------------------- 2. factory

def find_factory_blocks(codes):
    """Maps each fourCC to its creation-block VA by decoding the compare-tree."""
    blocks = {}
    for code in codes:
        imm = struct.pack('<I', struct.unpack('>I', code.encode())[0])
        start = 0
        while True:
            i = b.find(b'\x3d' + imm, start)        # cmp eax, '<code>'
            if i < 0:
                break
            va = pe.off2va(secs, base, i)
            if va and TEXT_LO <= va < TEXT_HI:
                target = follow_equal_branch(i + 5)
                if target:
                    blocks.setdefault(code, []).append(target)
            start = i + 1
    return blocks


def follow_equal_branch(off, hops=4):
    """From the byte after `cmp eax, imm32`, finds where the equal case lands."""
    for _ in range(hops):
        op = b[off]
        if op == 0x0F and b[off + 1] == 0x84:       # je rel32
            rel = struct.unpack_from('<i', b, off + 2)[0]
            return pe.off2va(secs, base, off + 6 + rel)
        if op == 0x74:                              # je rel8
            rel = struct.unpack_from('<b', b, off + 1)[0]
            return pe.off2va(secs, base, off + 2 + rel)
        if op == 0xE9:                              # jmp rel32 to a shared tail
            rel = struct.unpack_from('<i', b, off + 1)[0]
            off = pe.va2off(secs, base, pe.off2va(secs, base, off + 5 + rel))
            continue
        if op in (0x7C, 0x7D, 0x7E, 0x7F):          # signed jcc guarding the je
            off += 2
            continue
        if op == 0x0F and b[off + 1] in (0x8C, 0x8D, 0x8E, 0x8F):
            off += 6
            continue
        if op == 0x0F and b[off + 1] == 0x85:       # jne rel32: equal falls through
            return pe.off2va(secs, base, off + 6)
        if op == 0x75:                              # jne rel8
            return pe.off2va(secs, base, off + 2)
        return None
    return None


def calls_in(va, span):
    off = pe.va2off(secs, base, va)
    out = []
    for i in range(off, off + span):
        if b[i] == 0xE8:
            rel = struct.unpack_from('<i', b, i)[0] if False else struct.unpack_from('<i', b, i + 1)[0]
            dest = pe.off2va(secs, base, i + 5 + rel)
            if dest and TEXT_LO <= dest < TEXT_HI:
                out.append((pe.off2va(secs, base, i), dest))
    return out


def resolve_ctors(blocks):
    """Creation blocks call operator new then the ctor; new is the shared target."""
    first_targets = collections.Counter()
    per_code = {}
    for code, targets in blocks.items():
        for t in targets:
            calls = calls_in(t, 0x50)
            if calls:
                per_code.setdefault(code, []).append(calls)
                first_targets[calls[0][1]] += 1
    if not first_targets:
        return {}
    operator_new = first_targets.most_common(1)[0][0]
    ctors = {}
    for code, blocklists in per_code.items():
        for calls in blocklists:
            for _, dest in calls:
                if dest != operator_new:
                    ctors.setdefault(code, dest)
                    break
    return ctors


# ------------------------------------------------- 3. constructor asset scan

OMT_NAME = re.compile(rb'[ -~]{3,40}\.omt\0')
ASE_NAME = re.compile(rb'[ -~]{3,40}\.(ase|ASE)\0')

def string_vas(pattern):
    out = {}
    for m in pattern.finditer(b):
        va = pe.off2va(secs, base, m.start())
        if va:
            out[va] = m.group(0)[:-1].decode('ascii')
    return out


OMT_STRINGS = string_vas(OMT_NAME)
ASE_STRINGS = string_vas(ASE_NAME)

# Containers every class touches for bookkeeping, never as its own body.
GENERIC = {'sprites.omt', 'retainedsprites.omt', 'icons.omt', 'permanenticons.omt',
           'soundeffects.omt', 'music.omt', 'alpha.omt', 'screens.omt', 'splash.omt',
           'effects.omt'}


def scan_ctor(va, limit=0x900, stop_at=None):
    """Collects the class's own container (+ shape index) and first .ase ref."""
    off = pe.va2off(secs, base, va)
    end = off + limit
    if stop_at:
        stop_off = pe.va2off(secs, base, stop_at)
        if stop_off and off < stop_off < end:
            end = stop_off
    omt = None
    omt_index = None
    ase = None
    i = off
    while i < end:
        if b[i] == 0x68:  # push imm32
            imm = struct.unpack_from('<I', b, i + 1)[0]
            name = OMT_STRINGS.get(imm)
            if name and os.path.basename(name.replace('\\', '/')).lower() not in GENERIC and omt is None:
                omt = os.path.basename(name.replace('\\', '/'))
                # The shape id follows as an argument push for the load call:
                # `6A xx` immediately followed by `push eax/ecx` (50/51), in
                # one of two shapes —
                #   68 <name>; E8 strdup; 6A 06; 50; mov [esi+568], eax; E8 load
                #   68 <name>; E8 strdup; mov...; mov...; 6A 05; 51; E8 load
                j = i + 5
                while j < min(i + 0x48, end):
                    if b[j] == 0x6A and b[j + 1] != 0xFF and b[j + 2] in (0x50, 0x51):
                        omt_index = b[j + 1]
                        break
                    j += 1
            aname = ASE_STRINGS.get(imm)
            if aname and ase is None:
                ase = os.path.basename(aname.replace('\\', '/'))
            i += 5
            continue
        i += 1
    return omt, omt_index, ase


# ------------------------------------------------------------ 4. level skies

def level_sky_map():
    """Each level loader pushes its sky container shortly before its own."""
    interesting = {}
    for va, s in OMT_STRINGS.items():
        base_name = os.path.basename(s.replace('\\', '/')).lower()
        if base_name.startswith(('level', 'vr')) or 'sky' in base_name or base_name == 'space.omt':
            interesting[va] = base_name
    refs = []
    for va, name in interesting.items():
        needle = struct.pack('<I', va)
        start = 0
        while True:
            i = b.find(needle, start)
            if i < 0:
                break
            rva = pe.off2va(secs, base, i)
            if rva and TEXT_LO <= rva < TEXT_HI:
                refs.append((rva, name))
            start = i + 1
    refs.sort()
    sky_refs = [(va, n) for va, n in refs if 'sky' in n or n == 'space.omt']
    level_refs = [(va, n[:-4]) for va, n in refs if not ('sky' in n or n == 'space.omt')]

    # Outdoor loaders push night/dusk/day as a time-of-day choice, then their
    # own container within the same function; the last of the cluster is the
    # daytime default. level7 alone pushes its sky just *after* its container.
    # So: a lone sky within 0x100 after a level ref belongs to that level;
    # any other sky belongs to the next level ref, if it is within a
    # function's reach.
    skies = {}
    for i, (va, name) in enumerate(sky_refs):
        lone = all(abs(v - va) > 0x100 for v, _ in sky_refs[:i] + sky_refs[i + 1:])
        prev_level = next(((lv, ln) for lv, ln in reversed(level_refs) if lv < va), None)
        next_level = next(((lv, ln) for lv, ln in level_refs if lv > va), None)
        if lone and prev_level and va - prev_level[0] < 0x100:
            skies[prev_level[1]] = name
        elif next_level and next_level[0] - va < 0x500:
            skies[next_level[1]] = name       # cluster: last writer wins = day
    return skies


# ----------------------------------------------------------------------- main

registry = read_registry()
print(f'{len(registry)} classes in the registry')

blocks = find_factory_blocks(registry.keys())
ctors = resolve_ctors(blocks)
print(f'{len(ctors)} constructors resolved through the factory')

# The factory's compare tree lowers nearby codes to `sub eax, imm8` deltas, so
# some fourCCs never appear in it literally. Every constructor also registers
# its own code, though — `68 <code>; mov ecx, reg; call` — which anchors the
# codes the factory walk missed to a point inside their constructor.
def self_push_anchor(code):
    imm = struct.pack('<I', struct.unpack('>I', code.encode())[0])
    start = 0
    while True:
        i = b.find(b'\x68' + imm, start)
        if i < 0:
            return None
        va = pe.off2va(secs, base, i)
        if va and TEXT_LO <= va < 0x459000 and b[i + 5] == 0x8B and 0xC8 <= b[i + 6] <= 0xCF:
            return va
        start = i + 1


# First resolve a scan-start VA for every code, then bound each scan by the
# next class's start so one constructor's assets never bleed into a neighbour.
starts = {}
anchored = 0
for code in registry:
    ctor = ctors.get(code)
    if not ctor:
        ctor = self_push_anchor(code)
        if ctor:
            anchored += 1
    if ctor:
        starts[code] = ctor
print(f'{anchored} more anchored through their self-registration push')

boundary_list = sorted(set(starts.values()))
def next_boundary(va):
    import bisect
    i = bisect.bisect_right(boundary_list, va)
    return boundary_list[i] if i < len(boundary_list) else None

classes = []
for code in sorted(registry):
    entry = {'code': code, 'class': registry[code]}
    start = starts.get(code)
    if start:
        entry['ctor'] = hex(start)
        omt, idx, ase = scan_ctor(start, stop_at=next_boundary(start))
        if omt:
            entry['omt'] = omt
            if idx is not None:
                entry['omtIndex'] = idx
        if ase:
            entry['ase'] = ase
    classes.append(entry)

skies = level_sky_map()
print(f'{len(skies)} levels with a sky')

with open(OUT, 'w') as f:
    json.dump({'classes': classes, 'levelSkies': skies}, f, indent=1)
print(f'wrote {os.path.normpath(OUT)}')

for e in classes:
    extra = {k: v for k, v in e.items() if k not in ('code', 'class')}
    if extra.get('omt') or extra.get('ase'):
        print(f"{e['code']}  {e['class']:24} {extra}")
for lvl, sky in sorted(skies.items()):
    print(f'  {lvl:12} -> {sky}')

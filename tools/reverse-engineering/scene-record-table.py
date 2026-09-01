"""Solve the scene record-size table and regenerate src/AweMultitool/Assets/scene-records.json.

A scene file is a stream of serialised C++ objects: a four-character class code stored as a
little-endian integer, a u16 class version, and a body whose length lives only in the engine's own
class layout. Nothing in a record states a length, so the table below is measured, and the measure
is boundary closure: every byte before generation 3's terminal ENOD belongs to a record, so a wrong
fixed length misses the stream boundary. The generation-3 block search may have multiple closing
allocations, making closure necessary there rather than proof that the first solution is unique.

The solve runs in three passes.

  1. Seed. For every candidate record start, take the distance to the next candidate start. Records
     are contiguous, so for a real record that distance is its size; a four-letter run inside a name
     or a float payload scatters instead of clustering, and the majority throws it away.

  2. Propagate. Walk each file with what is known. At the first record whose size is not, try every
     plausible landing and keep the one where the whole rest of the file walks to the end with no
     further guesses. When exactly one landing does that, the size is forced. Repeat to a fixed
     point.

  3. Prune. Drop every versioned row or by-code fallback no successful walk actually selected,
     then re-verify that dropping them changed nothing.

Nineteen record shapes have field-backed lengths, implemented in Core/Formats/Scene/SceneFile:

  GRID  24 + (2 * halfExtent)^2                     the walk raster, which states its own extent
  CAMR  a versioned base, plus u16 w, u16 h and w*h cells when the u16 at +274 reads 1
  MUSC  6 + 512 * u16-at-+4                         its word is a block count, not a version
  MODL  versioned base + 512 * u16-at-+10           both known versions carry the count there
  ANIM  32 + 384 * (i16-at-+4 - 8), count >= 8      the generation-3 writer's field schema
  WALK  6 + 26 * nonnegative-i16-at-+4              an inherited generation-3 walk list
  IDLE  10/34 + 512 * nonnegative-i16-at-+8         Movie top-level / LCP inherited layouts
  EVNT  6 + 512 * nonnegative-i16-at-+4             a generation-3 event list
  five compact-v40 and five extended-v43 roots       two inherited layouts, each with two dynamic
                                                     lists of paired 256-byte strings
  other generation-3 records can still grow in whole 512-byte blocks, so the reader resolves
  those by requiring the stream to close

Usage:  python scene-record-table.py [path-to-Sample/Builds]
"""

import collections
import json
import os
import re
import struct
import sys

TAG_RE = re.compile(rb'[A-Z0-9]{4}')
CODE_RE = re.compile(r'^[A-Z0-9]{4}$')
MAX_VERSION = 64
GRID = 'DIRG'
CAMERA = 'RMAC'
MUSIC = 'CSUM'
MODEL = 'LDOM'
MODEL_COUNT_OFFSET = 10
SPOT = 'TOPS'
ACTOR_2D = 'NAD2'
OBJECT_2D = 'BOD2'
MOVIE = 'IVOM'
BINK = 'KNIB'
NPC = 'XCPN'
ITEM = 'METI'
PLAYER_CHARACTER = 'XXCP'
INVENTORY = 'IVNI'
DOOR = 'ROOD'
IDLE = 'ELDI'
ANIMATION = 'MINA'
WALK = 'KLAW'
EVENT = 'TNVE'
DONE = b'ENOD'
GEN3_PREAMBLE = 4 + 256
TILE_MAP_FLAG = 274
BLOCK = 512
MAX_BLOCKS = 40
IDLE_COUNT_OFFSET = 8
MOVIE_IDLE_FIXED_LENGTH = 10
LCP_IDLE_FIXED_LENGTH = 34
ANIMATION_FIXED_FIELDS = 8
ANIMATION_FIXED_LENGTH = 32
ANIMATION_FIELD_LENGTH = 384
WALK_ENTRY_LENGTH = 26
ITEM_TRAILER_LENGTH = 24

DIALECT_OTHER = 'other'
DIALECT_MOVIE = 'movie'
DIALECT_LCP = 'lcp'

COMPOSITE_NONE = 'none'
COMPOSITE_ITEM_MODEL = 'item-model'
COMPOSITE_ITEM_ANIMATION = 'item-animation'
COMPOSITE_NPC_MODEL = 'npc-model'
COMPOSITE_NPC_ANIMATION = 'npc-animation'
COMPOSITE_NPC_WALK = 'npc-walk'
COMPOSITE_NPC_IDLE = 'npc-idle'
COMPOSITE_PC_MODEL = 'pc-model'
COMPOSITE_PC_ANIMATION = 'pc-animation'
COMPOSITE_PC_WALK = 'pc-walk'
COMPOSITE_DOOR_MODEL = 'door-model'
COMPOSITE_DOOR_ANIMATION = 'door-animation'

# (first-count offset, first-list offset, fixed length), all relative to the record's tag. The
# second count immediately follows list one; every entry is two char[256] strings. The version-43
# roots enable one additional 12-byte inherited branch, shifting both counts and the fixed length.
DYNAMIC_ROOTS = {
    (SPOT, 40): (866, 868, 1420),
    (ACTOR_2D, 40): (866, 868, 1420),
    (OBJECT_2D, 40): (866, 868, 1420),
    (MOVIE, 40): (866, 868, 1420),
    (BINK, 40): (866, 868, 1420),
    (NPC, 43): (878, 880, 1432),
    (ITEM, 43): (878, 880, 1432),
    (PLAYER_CHARACTER, 43): (878, 880, 1432),
    (INVENTORY, 43): (878, 880, 1432),
    (DOOR, 43): (878, 880, 1432),
}

# The camera's fixed part, measured as the distance to the next record in the 826 files that carry
# no tile map. Seeded rather than solved: the camera is both the first record and a variable one,
# so nothing precedes it to pin it down.
CAMERA_BASES = {20: 4170, 22: 272, 23: 274, 24: 276, 27: 312}

GAMES = {
    'eotm': ('SpongeBob SquarePants Employee of the Month (2002-9-3, PC - Final)', ('.scn',)),
    'bfbb': ('SpongeBob SquarePants Battle for Bikini Bottom (2003-9-16, PC - Final)', ('.scn3',)),
    'scooby': ('Scooby-Doo 2 Monsters Unleashed (2004-2-23, PC - Final)', ('.stoo',)),
    'movie': ('The SpongeBob SquarePants Movie (2004-9-3, PC - Final)', ('.sb4',)),
    'lcp': ('SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)', ('.sb5',)),
}


def scenes(builds, game):
    name, extensions = GAMES[game]
    root = os.path.join(builds, name, 'DATA1')
    found = []
    for directory, _sub, files in os.walk(root):
        for f in files:
            if os.path.splitext(f)[1].lower() in extensions:
                found.append(os.path.join(directory, f))
    return sorted(found)


def tag_at(b, p):
    return b[p:p + 4].decode('latin-1'), struct.unpack_from('<H', b, p + 4)[0]


def start_of(b):
    return GEN3_PREAMBLE if b[:4] == b'NECS' else 0


def end_of(b):
    """The record-stream end. Gen 3 closes with the unversioned four-byte DONE sentinel."""
    if start_of(b) != GEN3_PREAMBLE:
        return len(b)
    if not b.endswith(DONE):
        raise ValueError('generation-3 scene is missing its terminal ENOD')
    return len(b) - len(DONE)


def candidates(b):
    """Where a record could begin. Only ever used to guess an unknown length, so a plausible
    version word is required — it costs nothing on records reached by arithmetic."""
    return [m.start() for m in TAG_RE.finditer(b)
            if m.start() + 6 <= len(b) and struct.unpack_from('<H', b, m.start() + 4)[0] <= MAX_VERSION]


def grid_size(b, p):
    half = struct.unpack_from('<f', b, p + 4)[0]
    if not (0.5 <= half <= 512) or half != int(half):
        return None
    side = int(half) * 2
    return 24 + side * side


def camera_size(b, p):
    _tag, version = tag_at(b, p)
    base = CAMERA_BASES.get(version)
    if base is None or p + base > len(b):
        return None
    if base < TILE_MAP_FLAG + 2 or struct.unpack_from('<H', b, p + TILE_MAP_FLAG)[0] != 1:
        return base
    if p + base + 4 > len(b):
        return None
    w, h = struct.unpack_from('<HH', b, p + base)
    if not (0 < w <= 4096 and 0 < h <= 4096):
        return None
    return base + 4 + w * h


def dynamic_root_size(b, p, first_count_offset, first_list_offset, fixed_length):
    if p + first_count_offset + 2 > len(b):
        return None
    first = struct.unpack_from('<h', b, p + first_count_offset)[0]
    if first < 0:
        return None
    second_count_offset = p + first_list_offset + first * BLOCK
    if second_count_offset + 2 > len(b):
        return None
    second = struct.unpack_from('<h', b, second_count_offset)[0]
    if second < 0:
        return None
    length = fixed_length + (first + second) * BLOCK
    return length if p + length <= len(b) else None


def scene_dialect(b):
    if b[:4] != b'NECS' or len(b) < GEN3_PREAMBLE:
        return DIALECT_OTHER
    self_path = b[4:GEN3_PREAMBLE].split(b'\0', 1)[0].lower()
    if self_path.endswith(b'.sb4'):
        return DIALECT_MOVIE
    if self_path.endswith(b'.sb5'):
        return DIALECT_LCP
    return DIALECT_OTHER


def is_generation3(dialect):
    return dialect in (DIALECT_MOVIE, DIALECT_LCP)


def signed_count_size(b, p, count_offset, fixed_length, entry_length):
    if p + count_offset + 2 > len(b):
        return None
    count = struct.unpack_from('<h', b, p + count_offset)[0]
    if count < 0:
        return None
    length = fixed_length + count * entry_length
    return length if p + length <= len(b) else None


def animation_size(b, p, fields):
    # Both generation-3 writers emit all eight fixed fields. Older loader compatibility branches
    # are not writer-produced corpus shapes and accepting them would allow malformed short chunks.
    if fields < ANIMATION_FIXED_FIELDS or fields > 0x7fff:
        return None
    length = ANIMATION_FIXED_LENGTH + (fields - ANIMATION_FIXED_FIELDS) * ANIMATION_FIELD_LENGTH
    return length if p + length <= len(b) else None


def walk_size(b, p):
    return signed_count_size(b, p, 4, 6, WALK_ENTRY_LENGTH)


def event_size(b, p):
    return signed_count_size(b, p, 4, 6, BLOCK)


def idle_size(b, p, fixed_length):
    return signed_count_size(b, p, IDLE_COUNT_OFFSET, fixed_length, BLOCK)


def can_read_composite(tag, version, dialect, state):
    if dialect != DIALECT_LCP:
        return True
    expected = {
        COMPOSITE_ITEM_MODEL: MODEL,
        COMPOSITE_ITEM_ANIMATION: ANIMATION,
        COMPOSITE_NPC_MODEL: MODEL,
        COMPOSITE_NPC_ANIMATION: ANIMATION,
        COMPOSITE_NPC_WALK: WALK,
        COMPOSITE_NPC_IDLE: IDLE,
        COMPOSITE_PC_MODEL: MODEL,
        COMPOSITE_PC_ANIMATION: ANIMATION,
        COMPOSITE_PC_WALK: WALK,
        COMPOSITE_DOOR_MODEL: MODEL,
        COMPOSITE_DOOR_ANIMATION: ANIMATION,
    }.get(state)
    if expected is not None:
        if tag != expected:
            return False
        if state in (COMPOSITE_ITEM_MODEL, COMPOSITE_NPC_MODEL, COMPOSITE_PC_MODEL,
                     COMPOSITE_DOOR_MODEL):
            return version == 3
        if state in (COMPOSITE_ITEM_ANIMATION, COMPOSITE_NPC_ANIMATION,
                     COMPOSITE_PC_ANIMATION, COMPOSITE_DOOR_ANIMATION):
            return ANIMATION_FIXED_FIELDS <= version <= 0x7fff
        if state == COMPOSITE_NPC_IDLE:
            return version == 0
        return True
    # These are inherited suffixes in LCP, never independent scene-level objects.
    return tag not in (ANIMATION, WALK, IDLE)


def composite_trailing_length(dialect, state):
    return ITEM_TRAILER_LENGTH if dialect == DIALECT_LCP and state == COMPOSITE_ITEM_ANIMATION else 0


def next_composite_state(dialect, state, tag, version):
    if dialect != DIALECT_LCP:
        return COMPOSITE_NONE
    transitions = {
        COMPOSITE_ITEM_MODEL: COMPOSITE_ITEM_ANIMATION,
        COMPOSITE_ITEM_ANIMATION: COMPOSITE_NONE,
        COMPOSITE_NPC_MODEL: COMPOSITE_NPC_ANIMATION,
        COMPOSITE_NPC_ANIMATION: COMPOSITE_NPC_WALK,
        COMPOSITE_NPC_WALK: COMPOSITE_NPC_IDLE,
        COMPOSITE_NPC_IDLE: COMPOSITE_NONE,
        COMPOSITE_PC_MODEL: COMPOSITE_PC_ANIMATION,
        COMPOSITE_PC_ANIMATION: COMPOSITE_PC_WALK,
        COMPOSITE_PC_WALK: COMPOSITE_NONE,
        COMPOSITE_DOOR_MODEL: COMPOSITE_DOOR_ANIMATION,
        COMPOSITE_DOOR_ANIMATION: COMPOSITE_NONE,
    }
    if state in transitions:
        return transitions[state]
    if version != 43:
        return COMPOSITE_NONE
    return {
        ITEM: COMPOSITE_ITEM_MODEL,
        INVENTORY: COMPOSITE_ITEM_MODEL,
        NPC: COMPOSITE_NPC_MODEL,
        PLAYER_CHARACTER: COMPOSITE_PC_MODEL,
        DOOR: COMPOSITE_DOOR_MODEL,
    }.get(tag, COMPOSITE_NONE)


def is_exact_gen3_shape(b, p, tag=None, version=None):
    if tag is None or version is None:
        tag, version = tag_at(b, p)
    dialect = scene_dialect(b)
    if not is_generation3(dialect):
        return False
    if tag in (ANIMATION, WALK, EVENT):
        return True
    return ((dialect == DIALECT_MOVIE and tag == IDLE and version in (0, 1)) or
            (dialect == DIALECT_LCP and tag == IDLE and version == 0))


def bypasses_record_table(b, p, tag, version):
    """Whether size_of resolves this shape without consulting either generated record map."""
    return (tag in (GRID, CAMERA, MUSIC) or
            (tag, version) in DYNAMIC_ROOTS or
            is_exact_gen3_shape(b, p, tag, version))


def sizer(table, unversioned):
    def size_of(b, p):
        tag, version = tag_at(b, p)
        dialect = scene_dialect(b)
        if tag == GRID:
            return grid_size(b, p)
        if tag == CAMERA:
            return camera_size(b, p)
        if tag == MUSIC:
            # The word is a block count, not a class version.
            return 6 + version * BLOCK
        if tag == MODEL:
            base = table.get((tag, version))
            if base is None or p + MODEL_COUNT_OFFSET + 2 > len(b):
                return None
            blocks = struct.unpack_from('<H', b, p + MODEL_COUNT_OFFSET)[0]
            return base + blocks * BLOCK
        dynamic = DYNAMIC_ROOTS.get((tag, version))
        if dynamic is not None:
            return dynamic_root_size(b, p, *dynamic)
        if tag == ANIMATION and is_generation3(dialect):
            return animation_size(b, p, version)
        if tag == WALK and is_generation3(dialect):
            return walk_size(b, p)
        if tag == IDLE and dialect == DIALECT_MOVIE and version in (0, 1):
            return idle_size(b, p, MOVIE_IDLE_FIXED_LENGTH)
        if tag == IDLE and dialect == DIALECT_LCP and version == 0:
            return idle_size(b, p, LCP_IDLE_FIXED_LENGTH)
        if tag == EVENT and is_generation3(dialect):
            return event_size(b, p)
        hit = table.get((tag, version))
        return hit if hit is not None else unversioned.get(tag)
    return size_of


def run(b, size_of, p, state=COMPOSITE_NONE):
    """Walk with known sizes only. A pending LCP owner stage must also finish."""
    n = end_of(b)
    dialect = scene_dialect(b)
    while p < n:
        if p + 6 > n:
            return p, p, state
        tag, version = tag_at(b, p)
        if not can_read_composite(tag, version, dialect, state):
            return p, p, state
        s = size_of(b, p)
        if s is None or s < 6 or p + s > n:
            return p, p, state
        trailing = composite_trailing_length(dialect, state)
        if p + s + trailing > n:
            return p, p, state
        state = next_composite_state(dialect, state, tag, version)
        p += s + trailing
    return (p, None, state) if state == COMPOSITE_NONE else (p, p, state)


def walk(b, size_of):
    """The whole file, letting any record grow by whole blocks. Returns the chain or None."""
    n = end_of(b)
    dialect = scene_dialect(b)
    memo = {}

    def step(p, state):
        if p == n:
            return [] if state == COMPOSITE_NONE else None
        if p + 6 > n:
            return None
        memo_key = (p, state)
        if memo_key in memo:
            return memo[memo_key]
        memo[memo_key] = None
        tag, version = tag_at(b, p)
        if not can_read_composite(tag, version, dialect, state):
            return None
        base = size_of(b, p)
        if base is None or base < 6:
            return None
        trailing = composite_trailing_length(dialect, state)
        next_state = next_composite_state(dialect, state, tag, version)
        # Field-backed records already include their exact counts; unlike the unresolved growable
        # classes they must not receive another guessed block count on top.
        exact_blocks = (tag in (GRID, CAMERA, MUSIC, MODEL) or
                        (tag, version) in DYNAMIC_ROOTS or
                        is_exact_gen3_shape(b, p, tag, version))
        limit = 1 if exact_blocks else MAX_BLOCKS
        for k in range(limit):
            size = base + k * BLOCK
            if p + size + trailing > n:
                break
            rest = step(p + size + trailing, next_state)
            if rest is not None:
                memo[memo_key] = [(p, base, k)] + rest
                return memo[memo_key]
        return None

    return step(start_of(b), COMPOSITE_NONE)


def learn_one(b, size_of, cands):
    """One forced observation from this file, or None."""
    n = end_of(b)
    dialect = scene_dialect(b)
    _end, stop, state = run(b, size_of, start_of(b))
    if stop is None:
        return None
    if stop + 6 > n:
        return None
    tag, version = tag_at(b, stop)
    if not can_read_composite(tag, version, dialect, state):
        return None
    trailing = composite_trailing_length(dialect, state)
    next_state = next_composite_state(dialect, state, tag, version)
    landings = []
    for q in cands:
        if q < stop + 6 + trailing:
            continue
        tail, tail_stop, _tail_state = run(b, size_of, q, next_state)
        if tail_stop is None and tail == n:
            landings.append(q)
            if len(landings) > 1:
                return None
    return ((tag, version), landings[0] - stop - trailing) if len(landings) == 1 else None


def seed(blobs):
    gaps = collections.defaultdict(collections.Counter)
    for _game, _path, b, cands in blobs:
        end = end_of(b)
        for i, p in enumerate(cands):
            tag, version = tag_at(b, p)
            if is_exact_gen3_shape(b, p, tag, version):
                continue
            nxt = cands[i + 1] if i + 1 < len(cands) else end
            gaps[(tag, version)][nxt - p] += 1

    table = {}
    for key, counts in gaps.items():
        if key[0] in (GRID, CAMERA, MUSIC, IDLE):
            continue
        total = sum(counts.values())
        best, n = counts.most_common(1)[0]
        if total >= 2 and n / total >= 0.5 and best >= 6:
            table[key] = best
    return table


def propagate(blobs, table, rounds=25):
    unversioned = {}
    for r in range(rounds):
        size_of = sizer(table, unversioned)
        found = collections.defaultdict(collections.Counter)
        complete = 0
        for _game, _path, b, cands in blobs:
            end, stop, _state = run(b, size_of, start_of(b))
            if stop is None and end == end_of(b):
                complete += 1
                continue
            got = learn_one(b, size_of, cands)
            if got is None:
                continue
            (tag, version), size = got
            # The stop position is reached by arithmetic rather than by the candidate filter, so an
            # earlier wrong size can land on filler and offer it as a class. Refusing anything that
            # is not four printable code characters is what keeps that out of the table — and it
            # matters: one such row let the walk skip whole regions it cannot really parse, and
            # inflated the reported coverage by 70 files.
            if (tag not in (GRID, CAMERA, MUSIC, IDLE) and CODE_RE.match(tag) and
                    not (is_generation3(scene_dialect(b)) and tag in (ANIMATION, WALK, EVENT))):
                found[(tag, version)][size] += 1

        new = dict(table)
        for key, counts in found.items():
            if key in table:
                continue
            best, n = counts.most_common(1)[0]
            if n >= 2 and n / sum(counts.values()) >= 0.6:
                new[key] = best

        # A code whose size never varies with its version word does not carry one: the u16 is some
        # other field, and in Employee of the Month's STPT it is uninitialised memory that reads
        # differently in every file. One size then covers every spelling of it.
        by_tag = collections.defaultdict(set)
        for (tag, _version), size in new.items():
            by_tag[tag].add(size)
        fresh = {t: next(iter(s)) for t, s in by_tag.items() if len(s) == 1}

        print(f'round {r}: {complete}/{len(blobs)} complete, {len(new)} rows, {len(fresh)} unversioned')
        if (new, fresh) == (table, unversioned):
            break
        table, unversioned = new, fresh

    return table, unversioned


def coverage(blobs, table, unversioned):
    size_of = sizer(table, unversioned)
    exact = collections.Counter()
    total = collections.Counter()
    used_keys = set()
    used_tags = set()
    for game, _path, b, _cands in blobs:
        total[game] += 1
        chain = walk(b, size_of)
        if chain is None:
            continue
        exact[game] += 1
        for p, _base, _k in chain:
            key = tag_at(b, p)
            # A formula-backed record never consults the unversioned map. In particular, all
            # corpus IDLE chunks are Gen3 exact shapes; their mere presence must not preserve the
            # unsupported historic ten-byte fallback.
            if not bypasses_record_table(b, p, *key):
                # Size lookup prefers an exact (code, version) row. Preserve the by-code fallback
                # only when that row was absent and the successful walk therefore selected it.
                # Merely seeing a tag is insufficient: otherwise every versioned class whose
                # observed sizes happen to agree leaves a dead fallback in the generated asset.
                if key in table:
                    used_keys.add(key)
                elif key[0] in unversioned:
                    used_tags.add(key[0])
    return exact, total, used_keys, used_tags


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    default = os.path.join(here, '..', '..', 'Sample', 'Builds')
    builds = sys.argv[1] if len(sys.argv) > 1 else os.path.normpath(default)

    blobs = []
    for game in GAMES:
        for path in scenes(builds, game):
            with open(path, 'rb') as h:
                b = h.read()
            blobs.append((game, path, b, candidates(b)))
    if not blobs:
        print(f'No scene files under {builds}')
        return 1
    print(f'{len(blobs)} scene file(s)')

    table = seed(blobs)
    print(f'seeded {len(table)} rows')
    table, unversioned = propagate(blobs, table)

    exact, total, used_keys, used_tags = coverage(blobs, table, unversioned)
    table = {k: v for k, v in table.items() if k in used_keys}
    unversioned = {t: s for t, s in unversioned.items() if t in used_tags}
    exact, total, _used_keys, _used_tags = coverage(blobs, table, unversioned)

    print()
    for game in GAMES:
        print(f'{game}: {exact[game]}/{total[game]} consume every byte')
    print(f'{sum(exact.values())}/{sum(total.values())} overall, '
          f'{len(table)} rows and {len(unversioned)} unversioned code(s)')

    document = {
        'records': [{'code': tag[::-1], 'version': version, 'size': size}
                    for (tag, version), size in sorted(table.items())],
        'unversioned': [{'code': tag[::-1], 'size': size}
                        for tag, size in sorted(unversioned.items())],
        'cameraBases': [{'version': version, 'size': size}
                        for version, size in sorted(CAMERA_BASES.items())],
    }
    destination = os.path.normpath(
        os.path.join(here, '..', '..', 'src', 'AweMultitool', 'Assets', 'scene-records.json'))
    with open(destination, 'w', encoding='utf-8') as h:
        json.dump(document, h, indent=1)
        h.write('\n')
    print(f'wrote {destination}')
    return 0


if __name__ == '__main__':
    sys.exit(main())

# AWE Games formats: `.gam`, `.tsk`, and the `mCTy` chunk

**Status:** `.gam` is solved — all 35 files parse to their exact byte length. `.tsk` and the `mCTy`
instance records remain open.

## Summary

Three formats in *Jimmy Neutron: Boy Genius* are **not** part of Open Media Toolkit. They are AWE
Games' own layer on top of it, and no public documentation of any kind exists for them — the OMT
v2.5.0 SDK contains no `.gam`, no `.tsk`, and no `mCTy`. Everything below was recovered from the
shipped data.

`mCTy` is registered with the OMT object database at runtime via `OMediaDataBase::register_object()`,
which is why it appears alongside genuine OMT chunk types in the directory.

All three are big-endian, matching the OMT container they live beside.

---

## `.gam` — level and entity data

35 files, `gam/Level*.gam`, `gam/VR0*.gam`, holding 3,299 objects across 93 class codes and 244
distinct property names. All 35 parse to their exact byte length.

```
char[4]  levelId          // 'LEV1', 'LV1A', 'VR01' — the level's own id, not a constant magic
u32      objectCount

repeat objectCount:
    char[4]  classCode    // '3JIM', '3TRE', '3PIC', …
    u32      propertyCount
    repeat propertyCount:
        u8    nameLength
        char  name[nameLength]
        u32   type
        u32   size
        byte  value[...]  // see the table; type 1 stores 1 + size bytes, everything else stores size
    u32      trailer      // four opaque bytes, see below
```

Three things here are easy to get wrong, and each one desynchronises the whole stream:

- **The four-character header is per level, not a magic.** There is nothing constant to validate
  against; the structure parsing cleanly to the end of the file is the only check available.
- **The second word is an object count, not a byte size.** Objects are grouped and self-delimiting;
  they are not a flat property stream to be re-segmented at each `ObjectTag`.
- **Every object ends with four bytes beyond its last property.** Their values are neither
  float-like nor index-like and differ between objects that are otherwise identical, so their
  meaning is unknown — but consuming them is what makes all 35 files land exactly on their end.

Value types:

| Code | Meaning | Encoding | Uses |
|---:|---|---|---:|
| 1 | string | `u8 length` then that many characters; `size` repeats the length | 22,505 |
| 2 | flags | four packed bytes | 3,295 |
| 3 | float | IEEE-754 32-bit, big-endian | 26,965 |
| 4 | enumeration | 32-bit, big-endian | 4 |
| 6 | word | 32-bit, big-endian | 31,275 |

Type 6 carries integers, booleans and four-character codes alike: `ObjectID` holds `'3TRE'` where
`SpriteIndex` holds a chunk number. Type 2 appears only on `RotateToDest`, exactly once per object;
type 4 only on `LightType`, four times in the whole game.

**A parser must fail loudly on an unrecognised type code rather than skipping the record** — the
stream is self-describing only as far as `size`, and silently tolerating unknowns would hide real
gaps in this table.

### What a `.gam` can resolve on its own

Every object carries `ObjectTag`, `ObjectID`, `PositionX/Y/Z`, `RotationX/Y/Z`, `TaskName` and
`Debug`; four of the 3,299 are empty stubs with no properties at all. Positions are in the same
world coordinates as the container's geometry, so they need the same Z negation on import.

Two property pairs point at real data rather than at engine internals:

- `SpriteDatabase` + `SpriteIndex` — a sibling `.omt` filename and a **chunk id** inside it (not a
  directory position). 2,648 objects carry one. `sprites.omt` and `permanenticons.omt` hold world
  art; `icons.omt` holds editor markers for logic objects that were never drawn in the game.
- `SoundDatabase` + `SoundIndex` — the same arrangement for `Wave` chunks.

`SpriteSize` is the billboard's height in world units, measured about the entity's position rather
than from its base. A `3TRE` with `SpriteSize` 500 at y = 564 spans 314 to 814, and its trunk mesh
tops out at 350 — the canopy overlaps the trunk by the width of a branch. This holds across every
tree in level1: bottoms land between 294 and 325 against trunk tops near 350, which no other
anchoring convention reproduces.

Sprite references resolve completely, with a single exception: `C3DLEAVES` in `Level1.gam` asks
`icons.omt` for chunk 45, and that container holds only ids 0 to 11. It is an editor marker, so
nothing visible is lost.

**`.gam` rarely names a mesh.** 78 objects carry a direct reference — `OmtDatabase` + `OmtIndex`
(a container and a `3DSh` chunk id: the doors, `C3DOmtObj` and `C3DAIOmtObj`) or `ASEFile` (15
objects, mostly doors, optionally with a `PNGFile` skin). For everything else, entity geometry
comes from the C++ class behind the fourCC, and the binding lives only in `Neutron.exe` — see the
next section.

Two entity files have no matching container: `Level3B.gam` and `Level3E.gam`, four objects each.

### The entity class tables inside `Neutron.exe`

Three structures in the executable finish what the data alone cannot say. All three are recovered
by `tools/extract-gam-classes.py` and ship as `src/JimmyPCTool/Assets/gam-classes.json`.

**The class registry** (VA `0x4f2928`): an array of `{char[4] code, char[32] name}` records at
stride 0x24, 121 of them plus one `----` separator. This is the engine's own mapping from a
`.gam` fourCC to its class — `3PHO` → `C3DPhoneBooth`, `3ROK` → `C3DRock`, `LOAD` →
`C3DLoadLevel`. Codes never appear in the binary as strings; the factory compares them as
big-endian integers.

**Constructor art.** The entity factory (a `cmp eax, '<code>'` compare tree around VA `0x45a600`,
lowered to `sub eax` deltas for nearby codes) yields each class's constructor, and the constructor
names its compiled-in art:

```
push "phone.omt" ; call strdup ; mov [this+4A8], eax    ; the class's container
... 6A 06 ; push eax ; call load                        ; the 3DSh chunk id inside it
```

18 classes load a container shape this way — the phone booth (`phone.omt` shape 0), rocks
(`objectslevel5a.omt` shape 10, `rock03`), trash cans (`objects.omt` shape 4, `trash02`), the
merry-go-round, sailboat, turrets. 54 more register `.ASE` meshes instead and join the table in
`ase-classes.json`. Classes with neither are logic objects with no body.

**Level skies.** Each level-loader function pushes its sky container beside its own: outdoor
loaders carry a three-way `nightsky.omt`/`dusksky.omt`/`bluesky3.omt` choice switched on a
time-of-day value, interiors and the VR rooms none, `level5` its alien sky and `level7` (plus the
rocket trip levels `level1d`–`1f`) `space.omt`. The sky is ordinary `3DSh` geometry — a dome the
engine keeps centred on the camera, which is why a viewer must exclude it from framing and draw it
without depth.

---

## `.tsk` — task / save state

Header `LV1B`. References `.gam` filenames (`level1b.gam`) and object tags (`LIBBY`, `BENNY`,
`SCENE`, `CLONE`, `KITTY1`, `HYDRANT1`, `REACTOR`, `STARTEXP`).

`Neutron.exe` shows the family: `NewGame.tsk`, `RestartLevel.tsk`, and `JimmyGame%d.tsk` for save
slots 1–10. Only `NewGame.tsk` ships on the disc; the rest are written at runtime.

The internal record layout is not yet confirmed. This is the lowest-value format in the game and is
deliberately last in the work queue.

---

## `mCTy` — game class-type registry

One chunk per `.omt` file, 99 in total. It records which OMT classes the file instantiates and how
many of each.

```
u16  formatVersion = 5
u32  classCount
repeat classCount:
    char[4]  type            // matches a directory chunk type, e.g. 'Canv', 'Wave'
    u16      classVersion
    u32      classId
    u16      instanceCount
    byte     instanceRecord[9][instanceCount]
```

The trailing byte of each 9-byte instance record is a sequential index (`0, 1, 2, …`); the remaining
eight bytes are zero in every file examined, so their purpose is unknown.

Verified against `icons.omt` (declares 12 `Canv`, directory holds 12), `sounds.omt` (4 `Wave`), and
`musicvr01.omt` (1 `Wave`).

`mCTy` is redundant with the directory for extraction purposes — a reader can ignore it — but it is
worth parsing as a consistency check.

---

## Open questions

- The eight leading bytes of each `mCTy` instance record.
- The four trailing bytes of each `.gam` object record.
- `.gam` type codes other than 1, 2, 3, 4 and 6 (none observed, but the space is clearly larger).
- `.tsk` record layout.
- Which of the three time-of-day skies each outdoor level actually shows during play; the tables
  carry the daytime default.

## Evidence trail

- All structure recovered by direct analysis of the retail disc `J_NeutronPC.bin`; the files were
  decompressed in memory out of `DATA1.CAB` and parsed from first principles.
- Confirmed absent from the OMT v2.5.0 LGPL sources by exhaustive grep — these are genuinely
  undocumented formats, and this file is, as far as can be determined, their only description.
- Backstop if the empirical reconstruction proves insufficient: `OMT2.dll` exports 1358 decorated
  MSVC C++ symbols across 138 classes, so Ghidra will auto-name the library from its export table and
  the game's `register_object()` call sites can be read directly.

# The AWE Games engine family

**Status:** Survey complete. Eight further AWE Games PC titles examined beside *Jimmy Neutron: Boy
Genius*; seven run on the same lineage, one does not.

## Summary

AWE Games shipped nine PC titles between 2001 and 2006, eight of them on their own layer over Open
Media Toolkit. *Jimmy Neutron: Boy Genius* — the game this repository started from — is the **first**
of them, and the engine visibly evolves across the rest: the container format survives almost
unchanged for four years while the geometry, level and script formats are replaced twice, and then
the container itself is dropped.

The practical finding is that **the tool's four hardest-won readers already work on the other games
with no code changes at all.** The OMT container, the `OmCv` canvas decoder, the `Wave` extractor and
the `.gam` parser were pointed at every disc below and decoded 13,996 canvases, 5,281 sounds and 30
levels without a single modification. What is missing is not decoding — it is the *new* formats the
later games introduced.

## The nine titles

| # | Title | Year | Installer | Engine generation |
|---|---|---|---|---|
| 1 | Jimmy Neutron: Boy Genius | 2001 | IS5 | **Gen 1** — real-time 3D |
| 2 | SpongeBob: Operation Krabby Patty | 2001 | IS5 | *not OMT* |
| 3 | Jimmy Neutron vs. Jimmy Negatron | 2002 | IS5 | **Gen 1** — real-time 3D |
| 4 | SpongeBob: Employee of the Month | 2002 | IS5 | **Gen 2** — pre-rendered |
| 5 | SpongeBob: Battle for Bikini Bottom (PC) | 2003 | IS7 | **Gen 2** — pre-rendered |
| 6 | Scooby-Doo 2: Monsters Unleashed | 2004 | IS7 | **Gen 2** — pre-rendered |
| 7 | The SpongeBob SquarePants Movie | 2004 | IS7 | **Gen 3** — no OMT |
| 8 | SpongeBob: Lights, Camera, Pants! | 2005 | IS7 | **Gen 3** — no OMT |
| 9 | SpongeBob: Nighty Nightmare | 2006 | IS7 | **Gen 4** — plain text |

*Battle for Bikini Bottom* on PC is **not** the Heavy Iron console game of the same name; it is an
unrelated AWE adventure title that reuses the brand. The same is true of *Scooby-Doo 2*.

### Operation Krabby Patty is a different engine

Ships `SpongeBob.exe` with Miles Sound System (`mss32.dll`) and Smacker (`SMACKW32.DLL`), and no OMT
runtime at all. Assets are loose PCX on the disc, plus `.pro` actor files (a small tagged-record
format naming `.BMP` frames), `.wav` and `.smk`. **Out of scope** — nothing in this repository
applies to it, and supporting it would mean starting a second toolchain from zero.

## How the engine evolved

The clearest way to read the family is by what each generation uses for *geometry* and for
*backgrounds*, because that one decision explains every other change.

**Generation 1 — real-time 3D** (Jimmy 1, Jimmy vs. Negatron). The world is OMT `3DSh` geometry with
`3DMa` materials, entities are placed by `.gam`, and character meshes are `.ASE` text files.

**Generation 2 — pre-rendered isometric** (Employee of the Month, Battle for Bikini Bottom,
Scooby-Doo 2). AWE switched to a point-and-click adventure design: each room is **one enormous
pre-rendered canvas** — Scooby-Doo 2's ship deck is a single 2560 × 1920 `Canv` — with animated
characters drawn over it. `3DSh` therefore disappears completely: there is no world geometry left to
store. Characters move to Granny. The `.gam` entity format is replaced by `RMAC` scene files.

**Generation 3 — OMT dropped** (SpongeBob Movie, Lights Camera Pants). Same adventure design, but
`OMT.dll` is gone from the install and the container with it. Every asset is a loose file in a
standard format: JPEG backgrounds, Targa sprites, RIFF WAVE audio, Granny 2 meshes.

**Generation 4 — plain text** (Nighty Nightmare). The endpoint of the trajectory. The disc is an
ordinary InstallShield 7 installer like its three predecessors, but what it installs is almost
entirely legible: *every* format except Granny is either standard media (TGA, JPEG, PNG, DDS, WAV,
Bink) or human-readable text. Entities are `.def` files of `key=value` pairs and scripts are plain
command lines:

```
baseid=3dai                                   zoomto .5
tag=bargnmart                                 var float enemieskilled
file=models\bargnmart\bargnmart_model.gr2     playsound attack\sounds\chopper.wav true chopper
IS_ENEMY=true                                 spawnatobj plankton spotlight.def 0 800 true
```

Note `baseid=3dai`. That is the *same fourCC class scheme* as Jimmy's `.gam` codes (`3AIT` →
`C3DAITrigger`), still in use five years later — which is as direct a statement of lineage as the
corpus offers.

The one binary format left is the level itself: 16 extensionless files under `*/levelfile/`, up to
5.7 MB each, holding the same entity model as a stream of **fixed-width padded key/value records**
(a 32-byte key slot followed by a 97-byte value slot). Entity types appear as reversed fourCCs
matching `baseid` — `RPS2` on disc for `2spr` — and 114 of the 145 property names used by the `.def`
files appear verbatim inside them. Reading it needs no type table: the file names its own fields.

That the container survived generation 2 unchanged is the reason this tool reaches so far: the
canvases and sounds inside are bit-identical in kind to Jimmy's.

## Format inventory

| Concern | Gen 1 | Gen 2 | Gen 3 | Gen 4 |
|---|---|---|---|---|
| Container | `.omt` `0MF2` | `.omt` `0MF2` | *(none)* | *(none)* |
| Textures / backgrounds | `Canv` / `OmCv` | `Canv` / `OmCv` | `.sbg` JPEG, `.sba` Targa | TGA, JPEG, PNG, DDS |
| Audio | `Wave` (RIFF) | `Wave` (RIFF) | `.sbv` RIFF WAVE | `.wav` |
| World geometry | `3DSh` + `3DMa` | *(pre-rendered)* | *(pre-rendered)* | *(pre-rendered)* |
| Character meshes | `.ASE`, `.grn` | `.grn`, `.gr2` | `.gr2` | `.gr2` |
| Level / entities | `.gam` | `RMAC` (`.scn`, `.scn3`, `.stoo`) | `SCEN` (`.sb4`, `.sb5`) | `.def` text |
| Scripts / dialogue | *(in `.gam`)* | `.sb2`, `.sb3`, `.sd2` | `.sbt` | `.txt` plain text |
| Video | — | Bink `.bik` | Bink `.bik` | Bink `.bik` |
| Runtime | `OMT2.dll` | `OMT.dll` + `granny(2).dll` | `granny2.dll` | `granny2.dll` |

Per-disc counts, taken from the extracted installs:

| Title | Files | `.omt` | Canvases | Sounds | `3DSh` | Meshes | Levels | Scripts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Jimmy vs. Negatron | 1,001 | 84 | 2,216 | 1,033 | 4,588 | 295 `.ase` + 389 `.grn` | 30 `.gam` | — |
| Employee of the Month | 1,339 | 315 | 2,808 | 1,906 | 0 | 674 `.grn` | 123 `.scn` | 220 `.sb2` |
| Battle for Bikini Bottom | 1,187 | 355 | 4,153 | 1,281 | 0 | 468 `.gr2` | 115 `.scn3` | 160 `.sb3` |
| Scooby-Doo 2 | 1,665 | 418 | 4,819 | 1,061 | 0 | 571 `.gr2` | 156 `.stoo` | 369 `.sd2` |
| SpongeBob Movie | 6,089 | 0 | — | 2,205 `.sbv` | 0 | 963 `.gr2` | 165 `.sb4` | 247 `.sbt` |
| Lights, Camera, Pants! | 4,629 | 0 | — | 1,844 `.sbv` | 0 | 845 `.gr2` | 278 `.sb5` | 138 `.sbt` |
| Nighty Nightmare | 1,740 | 0 | — | 246 `.wav` | 0 | 296 `.gr2` | 16 levelfile + 269 `.def` | 259 `.txt` |

## What already works

Every result below came from the build as it stood **before** any work on this survey — that is, the
readers written for Jimmy Neutron alone, pointed at the other games with no source edits. Only the
cabinet reader needed extending, and that is now done (item 1 below).

| Reader | Result |
|---|---|
| InstallShield cabinets | **9 / 9** cabinets extract across both major versions — 18,653 entries, zero failures |
| OMT container (`0MF2`) | **1,172 / 1,172** containers parse, directory consumed to the exact byte, every chunk range in range |
| Canvas (`OmCv`) | **13,996 / 13,996** canvases decode to PNG; spot-checked visually at 640×4800 and 2560×1920 |
| Wave | **5,281** sounds extracted, 330 minutes total |
| `.gam` levels | **30 / 30** Jimmy vs. Negatron levels parse exactly — 5,317 objects, 369 property names |
| `3DSh` → glTF | **35** Jimmy vs. Negatron containers exported, 190,971 triangles, with `.gam` entity placement |
| `.ASE` → glTF | **291 / 291** meshes exported, 186 animated, 60,189 triangles |

The canvas header census is the reason this holds: across all four OMT games every canvas is `OmCv`
version 1 with an `OmGW` header, at depth 8, 16 or 32 and pack mode 0, 1 or 2 — exactly the cases the
decoder already covers. Not one new case appears in 13,996 images.

**Jimmy vs. Negatron is effectively already supported.** It is the same engine with the same formats;
the only gap is the class registry (below).

## What would need to be added

Ordered by ratio of value to effort.

### 1. InstallShield 7 cabinets — **done**

Four discs use major version 7, which the old version-5-only reader rejected. The payload codec turns
out to be byte-identical; only the file-descriptor layout changed, to a flat 0x57-byte array instead
of an offset indirection. Documented in [installshield7-cab.md](installshield7-cab.md) and
implemented as `Is7CabArchive`, behind an `InstallShieldCabinet` facade that dispatches on major
version so both eras go through one path.

All nine cabinets in the corpus now extract: 524 / 1,002 / 295 / 1,440 entries at version 5 and
1,202 / 1,680 / 6,109 / 4,658 / 1,743 at version 7, zero failures. The first four version-7 discs
were diffed by MD5 against an independent Python reconstruction — 13,570 payload-bearing files,
every one byte-identical — and *Nighty Nightmare*, found later, then extracted correctly on first
contact with no further changes.

A cabinet's entry count can exceed the files it produces: several declare a path twice (Battle for
Bikini Bottom twice, Nighty Nightmare three times, always installer scaffolding such as a repeated
`setup.inx` or a zero-length entry with a corrupt name), so the later write lands on the earlier
one. The `archive` verb reports entries processed, not files on disk.

### 2. Script and dialogue tables — *solved, trivial to implement*

`.sb2` / `.sb3` / `.sd2` / `.sbt` are the same format in all five games that have them, and it is
fully recovered:

```
u16  lineCount
repeat lineCount:
    u16   byteCount
    byte  line[byteCount]      // XOR 0x30
```

XOR 0x30 yields plain **tab-separated text with newline terminators** — the key maps `)`→TAB,
`*`→LF, `\x10`→space. 1,133 of 1,134 files parse to their exact byte length (the one exception is
`users.sb3`, a save file that merely shares the extension). Decoded, they are directly readable:

```
Scene	Conver.	Thread	Nest	Speaker	Line	Repeat	Condition	Prevent	Povent	Stage Directions
2CBDining01	a	a	a	sb	"Ok, here I am.  Gotta keep my cool. …"	0	0	0	0
```

and for the gameplay scripts, `transition→openhalf`, `setchar→patbowling`, `startanim→dance→2`.
This yields the complete shooting script and every line of dialogue in five games for perhaps a
hundred lines of C#.

### 3. Re-extract the `.gam` class registry from `Neutron2.exe`

Jimmy vs. Negatron's levels parse, but 34 of its 87 class codes have no entry in
`gam-classes.json` — 1,252 of 5,317 objects (`3GRT` ×545, `3ELE` ×142, `3ASE` ×94, `3GRN` ×84 …).
Those objects place with no compiled-in art. `tools/reverse-engineering/extract-gam-classes.py`
should run against `Neutron2.exe` to produce a second registry; the mechanism is identical, only the
addresses move.

### 4. `RMAC` scene files — *tractable, needs RE*

`.scn` (Employee of the Month, v22–23), `.scn3` (Battle for Bikini Bottom, v23–24) and `.stoo`
(Scooby-Doo 2, v27) share the magic `RMAC` — the little-endian FourCC `CAMR` — followed by a `u32`
version. They are fixed-layout binary records with floats and inline fixed-width name fields
(`trafficloop2`, `outside`, `script help`). This is the same kind of problem `.gam` was, with the
advantage of three versions of the same format to diff against each other.

**The walkable-area data is in here somewhere, and finding it is part of the job.** The scripts prove
the system exists — `walkgrid` is used 121 times across the Gen 2 corpus, `block`/`unblock` 74 more —
but the grid itself has not been located. It is *not* a canvas in the scene-art container (those hold
only `background`, the `cut*` cutouts and character frames), and the long runs of `0x00`/`0x01` in the
scene files are not it either: only 8 of 115 Battle for Bikini Bottom scenes carry one, and they read
as record padding and boolean fields rather than a grid. Whoever solves the record layout will get
the walkgrid with it.

### 5. `SCEN` scene files — *tractable, needs RE*

`.sb4` / `.sb5` open with `NECS` (little-endian `SCEN`) and are a chunk stream of reversed FourCCs —
`NAD2` = `2DAN`, `METI` = `ITEM`, `IVOM` = `MOVI`, `BOD2` = `2DOB`, `IVNI` = `INVI`. Asset references
are stored as plain paths, so a great deal is legible before the structure is solved:

```
Elements\Interface\Inventory\slot01.tga
Items\Chapter1\clocka_model.GR2
Sounds\effects\trans1.wav      "Use Alarm Clock"   "Scare Repairman with Alarm Clock"
```

### 6. Gen 3 / Gen 4 loose media — *plumbing, not codecs*

`.sbv` (4,049 files) is RIFF WAVE, `.sbg` (2,113) is JPEG, `.sba` (1,117) is Targa — verified by magic
on every file — and Gen 4 adds loose `.tga` (458), `.png` (108) and `.jpg` (31).

**Almost none of this needs a decoder.** ImageSharp 3.1.12, already referenced, decodes TGA, JPEG,
PNG, BMP, WebP, TIFF, QOI and PBM. The only format in the whole corpus it cannot read is **DDS**, and
that is 5 files in Nighty Nightmare, all with an empty pixel-format FourCC — uncompressed, so no BCn
decompression is involved and a reader is a few dozen lines.

The actual work is *routing*. Every texture path in the tool assumes "a `Canv` chunk inside an OMT
container": `CanvasCatalog`, `GameTextureLibrary` and the thumbnailer all start from a container.
Gen 3 and Gen 4 have no container at all, so what these games need is a texture **source**
abstraction — container chunk or loose file behind one interface — after which the existing decode,
thumbnail and export paths work unchanged.

### 7. A 2D scene viewer — *new UI, unblocked by item 4*

The existing viewer is a three.js 3D scene, which is the right tool for Gen 1 and the wrong one for
everything after it. A Gen 2 room is a **layered 2D composite**, and the scene-art container states
its own structure:

```
bbmga01.omt   Canv/background   6,075,594 bytes   (640 x 4800)
              Canv/cut01 .. cut13                 foreground cutouts
              Canv/guy01 .. guy10, guy101 …       character animation frames
```

The `cut*` canvases are **depth cutouts** — foreground slices the character walks *behind*, which is
how a pre-rendered scene fakes depth. So the viewer is: draw `background`, draw entities at their
scene positions, draw the cutouts over them, and optionally overlay the walk grid. That is a
painter's-algorithm compositor, not a renderer, and it wants its own tab rather than a mode on the
3D one.

Entity positions come from item 4, so this is gated on the `RMAC` layout — but the background and
cutout art already decode today, so a background-plus-cutouts view could ship before the scene format
is solved.

**Gen 1 collision already works** — `mesh --collision` includes the `BLOCKING_*` volumes the engine
never draws. The Gen 2 equivalent is the walk grid, and it is waiting on the same item 4.

### 8. Granny — *the one genuinely hard problem*

| Extension | Magic | Games |
|---|---|---|
| `.grn` | `2a30390418466c66…` (Granny 1) | Jimmy vs. Negatron (389), Employee of the Month (674) |
| `.gr2` | `b867b0caf86db10f…` (Granny 2, little-endian 32) | the other five (3,143) |

Granny is RAD Game Tools' proprietary format: a compressed, self-describing type tree, not a fixed
layout. It carries **every character mesh, skeleton and animation from 2002 onward** — 4,206 files
across seven games — so it is simultaneously the highest-value and highest-cost item on this list.
Third-party readers exist but none is a drop-in. Worth deciding deliberately rather than drifting
into.

It is also now the *only* thing standing between the tool and complete asset coverage of the four
post-OMT games, since everything else they ship is either a standard media format or plain text.

## Copy protection: there is none

Worth stating plainly, because it was the main open risk going in. All six OMT-era game executables
(`Neutron2.exe`, `sb2.exe`, `sb3.exe`, `Scooby.exe`, `sb4.exe`, `sb_lcp.exe`) have ordinary
`.text`/`.rdata`/`.data`/`.rsrc` PE sections with no packer or protector segment; no disc carries
SafeDisc, SecuROM or SafeCast markers; and the Scooby-Doo 2 redump submission records "Copy
Protection: None found". Every cabinet on every disc extracted with nothing in the way.

**No SafeDisc emulation is needed for any of these games**, including the Movie. The only
protection-adjacent code any of them carries is the same `GetDriveTypeA` / `GetLogicalDrives` disc
check Jimmy 1 has, documented in [../re/cd-check.md](../re/cd-check.md).

## Building the Sample corpus

The existing `Sample/Builds/` tree already follows the Neversoft `SampleGenerator` convention —
`Name (YYYY-M-D, PLATFORM - Final)/`, dated from the disc's primary volume descriptor. These slot
straight in beside *Jimmy Neutron*:

```
SpongeBob SquarePants Operation Krabby Patty (2003-3-11, PC - Final)
The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)
SpongeBob SquarePants Employee of the Month (2002-9-3, PC - Final)
SpongeBob SquarePants Battle for Bikini Bottom (2003-9-16, PC - Final)
Scooby-Doo 2 Monsters Unleashed (2004-2-23, PC - Final)
SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)
The SpongeBob SquarePants Movie (2006-5-24, PC - Final)
SpongeBob SquarePants Nighty Nightmare (2006-7-13, PC - Final)
```

*Nighty Nightmare*'s disc dates itself 2007-05-08, but that is a re-press: its `data1.cab` is
2006-07-13, which is the build. The entry above uses the build date and deserves a comment saying so,
exactly as `SampleGenerator` does for the two Tony Hawk discs whose PVD dates are mastered wrong.

**Take the discs, not repacks.** The widely circulating Nighty Nightmare `.zip` is an installed tree
someone re-zipped in 2024 — directory entries stamped with the repack date, files marked read-only.
It turned out faithful (byte-identical game data, nothing missing) but it drops all 32 installer
files, so the corpus would silently lose the installer layer that every other build in the tree
keeps. It is not a substitute for the disc.

What is worth taking from `SampleGenerator` and what is not:

- **Worth porting: the media-root / research-cache / sample-root split**, and the path-safety rules
  around it (`SampleGeneratorPathSafety` — every destination canonicalised and required to be a
  strict descendant of its configured root, reparse points and overlapping roots rejected). That is
  the part that makes a corpus builder safe to run repeatedly.
- **Worth porting: the raw-BIN sector reader.** Scooby-Doo 2 ships as MODE1/2352 `.bin` + `.cue`,
  which is exactly the shape Jimmy's disc has. `DiscImageArchive` in this repository already handles
  it and is simpler than the `SampleGenerator` equivalent — no port needed, just point it at the cue.
- **Not needed: the MSI path.** No AWE disc uses Windows Installer; all eight are InstallShield
  script installers.
- **Not needed: SafeDisc handling.** `SampleGenerator` has none, and per the section above, none of
  these discs requires any.

The one prerequisite this needed — the InstallShield 7 reader — has landed, so a single
recursive-unpack pass over a mirrored disc tree now produces every build in the family, exactly as it
does for Jimmy today.

## Evidence trail

- All eight new discs read directly from their images. Scooby-Doo 2's MODE1/2352 `.bin` was converted
  to a 2048-byte-sector image by taking bytes [16, 2064) of each sector before reading the ISO9660
  tree.
- Installer payloads extracted with a purpose-built Python reader for both cabinet versions —
  16,386 entries across the first seven new discs, zero failures — and the version-7 half then
  reproduced byte-for-byte by this repository's `Is7CabArchive`, which also read the eighth
  (*Nighty Nightmare*, 1,743 entries) unaided.
- *Nighty Nightmare* was first surveyed from a repack and re-done from the retail disc when that was
  noticed. The game data proved byte-identical, so the format findings stand unchanged; the
  correction is that the title has a normal InstallShield 7 installer, not none.
- Format identification is by magic on every file, not by extension: the extension → magic census is
  1:1 in every case reported above.
- Decoding results produced by this tool's readers as they stood before the survey, unmodified, and
  spot-checked by rendering canvases to PNG and inspecting them.

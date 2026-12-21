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
| 9 | SpongeBob: Nighty Nightmare | 2006 | IS7 | **Gen 4** — loose/self-describing |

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

**Generation 4 — loose and self-describing** (Nighty Nightmare). The endpoint of the trajectory. The
disc is an ordinary InstallShield 7 installer like its three predecessors, but what it installs is
almost entirely legible: media uses standard formats (TGA, JPEG, PNG, DDS, WAV, Bink), entities are
`.def` files of `key=value` pairs, scripts are plain command lines, and one compact binary level
stream ties them together:

```
baseid=3dai                                   zoomto .5
tag=bargnmart                                 var float enemieskilled
file=models\bargnmart\bargnmart_model.gr2     playsound attack\sounds\chopper.wav true chopper
IS_ENEMY=true                                 spawnatobj plankton spotlight.def 0 800 true
```

Names such as `baseid=3dai` retain the earlier engine's class vocabulary, but `baseid` is not a
one-to-one copy of the binary record's fourCC and must not be used to size or classify that record.

The one custom binary format left is the level itself: 16 extensionless files under `*/levelfile/`,
up to 7,184,787 bytes (6.85 MiB) each, holding the same entity model as a stream of **fixed-width
padded key/value records** (a 32-byte key slot followed by a 97-byte value slot). Entity types appear
as reversed fourCCs — `RPS2` on disc decodes to `2SPR` — and the property names used by the `.def`
files appear verbatim inside them. The inline full class name provides the tail family, so reading
needs no external class registry. **This is done** — the `entity` verb reads all three formats, every
one of the 16 level files consuming to the exact byte (5,633 objects, 217,998 properties), the `.def`
files last-wins, and the `.txt` scripts split from prose. See
[awe-gen4-entities.md](awe-gen4-entities.md).

That the container survived generation 2 unchanged is the reason this tool reaches so far: the
canvases and sounds inside are bit-identical in kind to Jimmy's.

## Format inventory

| Concern | Gen 1 | Gen 2 | Gen 3 | Gen 4 |
|---|---|---|---|---|
| Container | `.omt` `0MF2` | `.omt` `0MF2` | *(none)* | *(none)* |
| Textures / backgrounds | `Canv` / `OmCv` | `Canv` / `OmCv` | `.sbg` JPEG, `.sba` Targa | TGA, JPEG, PNG, DDS |
| Audio | `Wave` (RIFF) | `Wave` (RIFF) | `.sbv` RIFF WAVE | `.wav` |
| World geometry | `3DSh` + `3DMa` | *(pre-rendered)* | *(pre-rendered)* | `.gr2` real-time 3D |
| Character meshes | `.ASE`, `.grn` | `.grn`, `.gr2` | `.gr2` | `.gr2` |
| Level / entities | `.gam` | scene records (`.scn`, `.scn3`, `.stoo`) | the same, plus `SCEN` preamble (`.sb4`, `.sb5`, `.loc`) | extensionless binary level + `.def` text |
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
| SpongeBob Movie | 6,089 | 0 | — | 2,205 `.sbv` + 1 `.wav` | 0 | 963 `.gr2` | 165 `.sb4` | 247 `.sbt` |
| Lights, Camera, Pants! | 4,629 | 0 | — | 1,844 `.sbv` + 1 `.wav` | 0 | 845 `.gr2` | 278 `.sb5` | 138 `.sbt` |
| Nighty Nightmare | 1,740 | 0 | — | 247 `.wav` | 0 | 296 `.gr2` | 16 levelfile + 269 `.def` | 259 `.txt` |

## What already works

The first seven rows came from the build as it stood **before** any work on this survey — that is,
the readers written for Jimmy Neutron alone, pointed at the other games with no source edits, which
is the striking part. The remaining rows are the readers and viewers this roadmap has added since.

| Reader | Result |
|---|---|
| InstallShield cabinets | **9 / 9** cabinets extract across both major versions — 18,653 entries, zero failures |
| OMT container (`0MF2`) | **1,172 / 1,172** containers parse, directory consumed to the exact byte, every chunk range in range |
| Canvas (`OmCv`) | **13,996 / 13,996** canvases decode to PNG; spot-checked visually at 640×4800 and 2560×1920 |
| Wave | **9,579** sounds routed: 5,281 container chunks plus 4,298 loose RIFF files |
| `.gam` levels | **30 / 30** Jimmy vs. Negatron levels parse exactly — 5,317 objects, 369 property names |
| `3DSh` → glTF | **35** Jimmy vs. Negatron containers exported, 190,971 triangles, with `.gam` entity placement |
| `.ASE` → glTF | **291 / 291** meshes exported, 186 animated, 60,189 triangles |
| Script tables | **1,133 / 1,134** tables decode to their exact byte length, 14,419 lines across five games |
| Scene records | **837 / 837** scenes consume every byte: 394 generation 2 and 443 generation 3 |
| Loose media | 2,170 images in the Movie and 609 in Nighty Nightmare, zero failures |
| Room compositor | **756 rooms** composited across five games, 2,596 layers drawn |
| Gen 4 collision grids | **16 / 16** level files browsed byte-exact; 7 marked 512×512 grids previewed/exported |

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

### 2. Script and dialogue tables — **done**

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

### 4. Scene files — **done**

`.scn` (*Employee of the Month*), `.scn3` (*Battle for Bikini Bottom*), `.stoo` (*Scooby-Doo 2*),
`.sb4` (*The Movie*) and `.sb5` (*Lights, Camera, Pants!*) are **one format, not two**. What looked
like a `RMAC` magic followed by a `u32` version is the first *record* of a flat stream: the code
`CAMR` and its `u16` class version. Generation 3 adds a preamble — the code `SCEN` and a 256-byte
slot holding the scene's own path — and closes the same stream with the four-byte `DONE` sentinel.
Items 4 and 5 of the original roadmap were therefore one reader, and it is implemented in
`Core/Formats/Scene/` behind the `scene` verb.

A record is `code(4) + u16 classVersion + body`, with no length anywhere in the file, so the body
size is a function of `(code, classVersion)` that lives only in the engine's own class layout. It
was recovered from record-boundary agreement and exact walks, and ships as the embedded table
`Assets/scene-records.json`. **All 837 scenes now consume every byte**: 394 generation 2 and 443
generation 3. Correct `DONE` framing, explicit `MUSC`/`MODL` counts, ten engine-derived dynamic-root
layouts, counted `ANIM`/`WALK`/`IDLE`/`EVNT` chunks, and LCP's exact inherited owner chains complete
the corpus. The fallback remains for other block-grown leaves and has multiple closing allocations
in 77 generation-3 scenes, so those individual decompositions are conservative rather than claimed
unique.

**The walkable-area data has been found.** It is the `GRID` record — `DIRG` on disc — and it is a
plain raster: `f32 halfExtent`, `f32 cellSize`, `f32 origin[3]`, then one byte per cell over a
square `2 × halfExtent` a side. Every generation-2 scene carries exactly two of them, 788 in all,
of which 264 are authored and nine scenes author both. Three all-zero 4×4 grids carry nonzero
origins. The original Employee of the Month engine uses independent authored grid elevations, with
temporary occupancy kept in a separate runtime array. Its scripts' `walkgrid`, `block` and
`unblock` operate on the active plane.

The long runs of `0x00`/`0x01` this document previously dismissed as record padding are also a real
structure, just not that one. They are a **minigame tile map** in the camera record, flagged by a
`u16` at a fixed +274, and in nine of the eleven scenes that carry one the map covers the room's
background canvas at exactly ten pixels per cell in both axes — a cross-check against a different
file format entirely, and the strongest evidence in the scene work.

Scene files also name their own art, which is what makes a 2D viewer possible: a `2DOB` record
carries a canvas name (generation 2, resolved in `Sceneart/<scene>.omt`) or a path below the install
(generation 3), with X, Y and a depth key beside it. Record order is not draw order — sort on the
depth.

Generation 3 ships an undocumented chapter index too, `.loc`: a `u16` count and 258-byte entries of
a start flag and a 256-byte path, 38 files and 501 entries, every one accounted for.

Full specification and evidence trail: [awe-scene-files.md](awe-scene-files.md).

### 5. Loose media of the post-container games — **done**

`.sbv` (4,049 files) is RIFF WAVE, `.sbg` (2,113) is JPEG, `.sba` (1,117) is Targa — verified by magic
on every file — and Gen 4 adds loose `.tga` (458), `.png` (108), `.jpg` (31) and `.dds` (5). The two
Gen 3 installs also carry one root `music.wav` apiece, bringing standalone audio to 2,206 Movie,
1,845 LCP, and 247 Nighty files: **4,298 loose RIFF files** in all.

Almost none of it needed a decoder. ImageSharp reads everything in the corpus except DDS, and those
five files are uncompressed, so `DdsFile` covers them in one generic channel-mask path rather than a
BCn decompressor.

The work was *routing*, and it is done: `ITextureSource` puts a container chunk and a loose file
behind one interface, `LooseImageIndex` and `LooseImageFile` find and sniff the files — never by
extension, since `png/yokspy.png` is really a Windows bitmap and Gen 3 renames JPEG and Targa to
`.sbg` and `.sba` — and `canvas --loose` defaults on for any tree holding no container. `CanvasInfo`
was split so a loose file states its real depth instead of faking a container's storage fields as
zeros.

Audio follows the same rule. `AudioFileIndex` considers `.omt`, `.sbv`, and `.wav` names but trusts
only their magic; `AudioCatalog` presents standalone sounds as a `Loose files` source in the GUI,
and the `audio` verb extracts them below `loose/` while preserving their install-relative tree.
That relative path is the identity—dialogue basenames repeat heavily between scenes—and a source
extension suffix keeps the rare `.sbv`/`.wav` collapse from overwriting either file.

One correctness bug fell out of it. `HasTransparency` used to imply the OMT colour key, which implies
alpha testing; a Gen 3 Targa with a soft alpha ramp then got a hard cutoff at 0.5 and every soft edge
turned jagged. `EncodedTexture.HasSoftAlpha` now carries the distinction through to the three
alpha-mode sites, measured in the same pass that measures transparency and free for OMT, which has no
soft alpha by construction.

### 6. A 2D scene viewer — *done*

The existing viewer is a three.js 3D scene, which is the right tool for Gen 1 and the wrong one for
everything after it. A Gen 2 room is a **layered 2D composite**, and the scene-art container states
its own structure:

```
bbmga01.omt   Canv/background   6,075,594 bytes   (640 x 4800)
              Canv/cut01 .. cut13                 foreground cutouts
              Canv/guy01 .. guy10, guy101 …       character animation frames
```

The `cut*` canvases are **depth cutouts** — foreground slices the character walks *behind*, which is
how a pre-rendered scene fakes depth. The viewer draws `background`, then the authored layers in
depth order. That is a painter's-algorithm compositor, not a renderer, and it wants its own tab
rather than a mode on the 3D one.

The compositor and its WinUI Scenes tab are done: `scene --render` and the GUI composite the same
**756 drawable rooms across all five games**. The tab scans the shared game folder and previews each
room with missing-art and layer diagnostics. Export All writes every drawable room without empty
placeholders; selected export writes the exact layer snapshot, including an intentionally transparent
image when every layer is hidden. `docs/formats/awe-scene-files.md` records the two facts the compositor
turned on — a layer's X and Y anchor its top-left corner with Y running down, and the depth key runs
ascending, which generation 3's skies prove and generation 2 cannot settle either way.

The layer pane exposes the background and every individual `2DOB` placement, keyed by record offset
so duplicate art names remain independent. Selected export uses that exact visibility snapshot;
export-all deliberately stays canonical and writes each complete authored room.

**Gen 1 collision already works** — `mesh --collision` includes the `BLOCKING_*` volumes the engine
never draws. `scene --grid` exports each non-default Gen 2 `GRID` raster exactly, preserving
all-zero cells with independently authored geometry. The original Employee of the Month retail
engine establishes the static `CAMR` projection and the common origin of ordinary 640×480 room
art and the perspective viewport. The taller `c1l5s9` room and both `c2l5s4` backdrop states retain
that viewport. The two scrolling inspection rooms contain no character records, so their authored
grids remain available as raw exports. Other Gen 2 engine binaries require separate registration.

**Gen 4 collision now has its own browser.** Every Nighty Nightmare level ends with a fixed 512×512
byte raster whose values 1–4 are script-addressable collision groups. The **Gen 4 grids** tab lists
all 16 level files, previews the seven marked grids, reports their group counts and bounds, optionally
projects authored 3D-object positions, and exports selected or all marked grids. The CLI and GUI share
one row-major renderer; `entity --grid` remains the raw, marker-free export. The retail executable
fixes the transform at 32 world units per cell with world origin at stored cell `(64,64)`; full layout,
coordinate evidence, corpus counts, and marker caveats are in
[awe-gen4-entities.md](awe-gen4-entities.md#walk-grids).

### 7. Granny — *the one genuinely hard problem*

| Extension | Magic | Games |
|---|---|---|
| `.grn` | `2a30390418466c66…` (Granny 1) | Jimmy vs. Negatron (389), Employee of the Month (674) |
| `.gr2` | `b867b0caf86db10f…` (Granny 2, little-endian 32) | the other five (3,143) |

Granny is RAD Game Tools' proprietary format: a compressed, self-describing type tree, not a fixed
layout. It carries **every character mesh, skeleton and animation from 2002 onward** — 4,206 files
across seven games — so it is simultaneously the highest-value and highest-cost item on this list.
Granny 1 mesh/skin/animation export is implemented, including its raw and single-frame BIKi `0303`
textures; [granny1.md](granny1.md) specifies the container and semantic mapping, while
[granny1-binki.md](granny1-binki.md) records that managed decoder's deliberately narrow profile and
LGPL provenance. Granny 2 now has the complete container and both managed legacy Oodle
decoders, logical relocation, reflected type traversal, canonical multi-mesh and material mapping,
skeleton/skin export, explicit exact-name cross-file animation, and managed Raw/S3TC textures.
Granny 2 clips identify both their target skeleton and bones by name, so the anonymous-bone
limitation that prevents Granny 1 cross-file retargeting does not apply. The `granny` command accepts
`--animation <clip.gr2>` for that explicit pairing; Granny 1 keeps its separate boolean
`-a`/`--animate` switch. The strict animation census reads 3,122 of 3,143 files; the 21 exact
rejections are Patbowling's null curve-data pointers and 20 LCP Dutchman clips with non-finite first
controls. The readable files contain 2,198 clips, 2,346 groups, 76,082 tracks, and 228,246 curves.
The biologist integration gate checks 6,110 unique skinned edges with scale-aware metrics
(`S99 = 0.675183`, normalized maximum `= 0.862672`, both capped at `1.0`) and is backed by coherent
first/middle/last-frame Blender renders. Full 3×3 scale/shear now survives in the shared IR, a
versioned GLB sidecar, and the bundled viewer on the same animation clock as ordinary glTF channels;
generic glTF viewers retain the valid bind matrix because core glTF cannot animate an arbitrary
matrix. Its distinct, headerless internal Granny-Bink pixels remain black-box and are verified only
through a developer oracle using a user-supplied shipped runtime; that DLL is not a product
dependency.
[granny2.md](granny2.md) records the exact layout, semantic mapping, fixture gates, and remaining
malformed-curve limitation.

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

The existing `Sample/Builds/` tree already follows the corpus convention shared with NeversoftMultitool
and BethesdaMultitool (since 2026-09-09 all three are built by the sibling CorpusTool repo from each
repo's private profile, `../CorpusTool/profiles/AweMultitool.json`) — `Name (YYYY-M-D, PLATFORM - Final)/`, dated from the disc's primary
volume descriptor in UTC. These slot
straight in beside *Jimmy Neutron*:

```
SpongeBob SquarePants Operation Krabby Patty (2003-3-11, PC - Final)
The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)
SpongeBob SquarePants Employee of the Month (2002-9-4, PC - Final)
SpongeBob SquarePants Battle for Bikini Bottom (2003-9-17, PC - Final)
Scooby-Doo 2 Monsters Unleashed (2004-2-24, PC - Final)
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

What is worth taking from `SampleGenerator` and what is not (resolved 2026-09-09: CorpusTool took the
root split and the path-safety rules, and disc reading goes through each repo's own CLI declared as an
extractor — this list is the reasoning that led there):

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

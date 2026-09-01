# Generation-4 entity files

*Nighty Nightmare* (the fourth generation of the AWE engine) stopped hiding its game data. Where the
earlier games serialised in-memory C++ objects to opaque streams, generation 4 writes its entities as
three legible formats: a binary **level file** per area, a `key=value` **`.def`** per entity class,
and a space-separated **`.txt` script** language. All three are read by
[`Core/Formats/Gen4/`](../../src/AweMultitool/Core/Formats/Gen4).

Everything below was measured against the staged *Nighty Nightmare* build and is pinned in
[`Gen4CorpusTests`](../../tests/AweMultitool.Tests/Core/Formats/Gen4/Gen4CorpusTests.cs).

## Level files

A level file is an **extensionless** binary inside a directory named `Levelfile` — a name the eight
game areas spell four ways (`LEVELFILE`, `Levelfile`, `levelfile`, `LevelFILE`), so it is only ever
matched without regard to case. There are 16, across 8 directories.

```
u32       version = 260                     // identical in all 16
f32[8]    parameters                        // first seven identical: 0.5,0,0.5,0,60,10,500000
u32       objectCount                       // 4 … 1269
repeat objectCount:
    char[4]    code                          // a fourCC, reversed on disc
    char[128]  className   NUL-terminated, 0xCD filler
    char[32]   objectName
    u32, u32   runtime words
    u16        propertyCount
    repeat:    char[32] key + char[97] value // 129 bytes each
    class tail, dispatched on the className PREFIX:
        CGAMEOBJECT_C2DSPRITE*    ->  240
        CGAMEOBJECT_C3DPARTICLES  ->    0
        CGAMEOBJECT_C3DOBJECT*    ->  756 + 68 * animCount,  animCount = u32 at (tail + 712)
u8            trailer = 0x01
byte[262144]  walk grid                      // 512 x 512, one byte per cell; corpus uses {0,1,2,3,4}
```

There is **one** header variant — the first object always begins at offset 40. (An earlier reading of
"records start at 214 vs 1456" was an artefact of scanning for the literal key `TAG`; those files
merely lead with a different key.)

The file states no lengths, so **byte-exact consumption is the only integrity check**: after the last
object the position must land exactly `length − 262145` bytes from the end, on the `0x01` trailer, with
the 262,144-byte walk grid behind it. All 16 files close to the byte.

What makes the object stream walkable is that every object writes its **full C++ inheritance chain**
as its class name, and the bytes after its property list — the *class tail* — are sized by that name's
prefix. This is why the inline name beats a compiled-in registry: an unseen
`CGAMEOBJECT_C2DSPRITE_C2DWhatever` inherits the `C2DSPRITE` tail for free. Only the `C3DOBJECT` tail
grows, in 68-byte steps counted by a word at `tail + 712`; the `animCount` histogram over the 1,125
objects that take it is `{0:259, 1:537, 2:219, 3:68, 4:42}`.

Census: 5,633 objects, 217,998 property records, **14** distinct fourCCs, 171 distinct property keys.
Nine of the sixteen walk grids are entirely zero (the HUD and menu files); the seven gameplay levels
mark theirs. The class census, fourCC → class → count:

```
2SPR 4131 · 3DAI 1117 · 3PAT 145 · 2INT 60 · 2SPO 48 · 2EFF 30 · 3PAR 28 · 2CHK 28
2ITM 26 · 3DSC 8 · 2PIC 7 · 2POW 3 · 2MET 1 · 2MEN 1
```

## Walk grids

The final 262,144 bytes are a fixed **512 × 512 row-major collision-group raster**. Stored byte
`row*512 + column` is displayed at pixel `(column,row)` without a flip. At startup the engine makes
activation slot 0 inactive and slots 1–9 active; the shipped cells use only groups 0–4 and shipped
scripts alter only groups 1–4 through `SETCOLLISIONGRID`. The viewer's green/amber/red/blue palette
is categorical and is not stored by the game; any newly observed nonzero value is deliberately
rendered purple rather than hidden.

The complete 16-file histogram is:

| Value | Cells |
|---:|---:|
| 0 | 4,154,835 |
| 1 | 35,508 |
| 2 | 67 |
| 3 | 71 |
| 4 | 3,823 |

No other byte value occurs. The seven nonempty files have these inclusive stored bounds:

| Level | Columns | Rows |
|---|---:|---:|
| `attack/plankhappy` | 109–266 | 107–294 |
| `jelly/sbbad` | 111–381 | 101–506 |
| `level1/sbhappy` | 62–399 | 51–331 |
| `star1/patfly` | 82–198 | 64–139 |
| `star1/pathappy` | 129–262 | 110–299 |
| `star2/patbad` | 96–458 | 101–352 |
| `whale/plankbad` | 73–285 | 45–246 |

These are bounds around painted collision outlines, not level or entity footprints.

The world transform is recovered from the retail `SB6.exe`, not inferred from those shapes. The grid
constructor around `0x425c19` clears the 512×512-capacity raster; initialization through
`0x425e80`/`0x425eb0` stores a 4,096-unit span and a 32-unit cell; the serializer at `0x426800` reads
exactly `0x40000` bytes. Both
the direct lookup at `0x401de0` and collision traversal at `0x427227` compute:

```
row    = trunc((worldX + 2048) / 32)
column = trunc((2048 - worldY) / 32)
index  = row * 512 + column
```

The shared `__ftol` helper at `0x49e648` temporarily selects x87 chop mode, so `trunc` is toward zero,
not floor. World Z is vertical and does not enter the map. Equivalently, world `(0,0)` lies at stored
`(column,row) = (64,64)`; increasing X moves down the image and increasing Y moves left.

Three scripted barricades in `level1/sbhappy` make an asymmetric corpus oracle for both axes and the
group values: `BLOCKADE` maps to `(134,138)` on group 2, `BLOCKADE2` maps to `(222,67)` beside its
group-3 cells, and `BLOCKADE3` maps to `(184,314)` on group 4. The level script clears groups 2, 3,
and 4 through those named objects. A second-level check comes from `star1/patfly`: its invisible,
collidable checkpoint at world `(492.802734,-1021.735962)` has authored planar scale 250, and the
nearest group-1 cell under this transform is `(89,83)`, 249.874 world units from its centre.

The WinUI **Gen 4 grids** tab scans all level files, previews this raster, reports group counts and
marked bounds, and exports one or all seven nonempty grids as transparent PNGs while retaining their
relative paths. An off-by-default overlay can project `POSITION` from 3D objects through the same
engine transform. Those markers are authored initial positions only: scripts can move objects, and a
marker neither has to touch a marked cell nor implies membership in the group underneath it. CLI
`entity --grid` exports the raw raster without markers through the same renderer.

A candidate extensionless file is sniffed as a level file when its length exceeds the grid-plus-header
minimum, `u32@0 == 260`, the byte at `length − 262145` is `0x01`, `u32@36` is a plausible object count
(1…4096), and the class name at offset 44 begins `CGAMEOBJECT`. Rule one alone rejects the corpus's
only false positives — three zero-byte `'\x92_'` detritus files, the extensionless cousins of the
`.scc` SourceSafe litter on the earlier discs.

## `.def` class descriptions

269 files of plain `key=value` text, one per entity class. Keys are matched without regard to case,
and **a repeated key resolves last-wins** — a deliberate divergence from
[`GamObject`](../../src/AweMultitool/Core/Formats/Level)'s first-wins `TryAdd`. It is load-bearing:
`DEF/menu/button1.def` writes `Condition1=rollover` and then `Condition1=click`, so a first-wins reader
produces a button that cannot be clicked. Forty-two keys repeat across thirty-eight of the files;
4,387 records collapse to their last-wins values, over 145 distinct case-folded keys.

## `.txt` scripts

A **different language** from the generation 2/3 dialogue tables, so it keeps its own reader. Lines are
whitespace-separated (space *or* tab — `CMN/SCR/helpold.txt` separates an `if` condition from its
action with a tab), one command each, with a verb as the head token; a `*`-prefixed line is a label.

The 260 `.txt` split **250 scripts / 7 prose / 3 empty**, and the split turns entirely on the verb
vocabulary. The familiar handful (`if`, `set`, `loadlevel`, …) are only examples; pinning just those
demotes real scripts full of one-off commands — `setmission`, `fireprojectile`, `setcollisiongrid` —
to prose, which is almost certainly why an earlier census over-counted prose. The full set is 73
verbs, listed in [`Gen4ScriptFile.Verbs`](../../src/AweMultitool/Core/Formats/Gen4/Gen4ScriptFile.cs).
A file is a script when every non-blank line is a label or leads with a known verb; the seven prose
files are genuine data (config, THQ legal, readme, dialogue tables, tooltips).

## Reading them

```
AweMultitool entity "<install>/DATA1"                 # census
AweMultitool entity "<install>/DATA1" -o out -j json  # decode to text and JSON
AweMultitool entity "<install>/DATA1" -g grids        # each 512x512 walk grid as a PNG
```

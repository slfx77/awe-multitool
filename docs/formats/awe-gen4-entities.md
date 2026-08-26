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
byte[262144]  walk grid                      // 512 x 512, one byte per cell, values {0,1,2,3,4}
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

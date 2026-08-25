# AWE script and dialogue tables

The obfuscated line tables that carry every gameplay script and every line of dialogue in five AWE
Games titles: `.sb2` (*Employee of the Month*), `.sb3` (*Battle for Bikini Bottom*), `.sd2`
(*Scooby-Doo 2*) and `.sbt` (*The SpongeBob SquarePants Movie* and *Lights, Camera, Pants!*).

Implemented in [`Core/Formats/Script/`](../../src/AweMultitool/Core/Formats/Script/) and exposed by
the `script` verb.

## Layout

```
u16  lineCount
repeat lineCount:
    u16   byteCount
    byte  line[byteCount]      // each byte XOR 0x30
```

**Little-endian**, which is worth stating because everything inside an Open Media Toolkit container
is big-endian. These tables are the first AWE format written for the PC alone.

The obfuscation is a plain exclusive-OR with `0x30` over every payload byte. That key maps `)` to a
tab and `*` to a newline, so the decoded text is tab-separated and newline-terminated. The newline
is a terminator rather than content, so it comes off before the fields are split — otherwise every
last field would carry one.

## Exact consumption is the only check there is

There is no magic, no version and no checksum. Every byte in the file is either one of the two
length words or a payload byte counted by one of them, so a wrong line count, a wrong byte count or
the wrong byte order all land the cursor somewhere other than the end.

Across the five staged builds:

| | |
|---|---:|
| Files with a table extension | 1,235 |
| Parse and consume their bytes exactly | **1,133** |
| …of which declare no lines at all | 5 |
| Rejected as not tables | 102 |
| Lines in total | 14,419 |

That rule doubles as the sniffer, and it is strong. Run over the 13,775 files in the five game trees
that are *not* script tables, it accepts none of them. It also separates the two confusing cases
without a heuristic: the five legitimate empty tables are exactly two bytes long and consume two,
while `users.sb3` is a **save file that shares the extension** — it declares no lines and still has
2,158 bytes after them. The other 101 rejections are *Employee of the Month*'s save slots, which use
`.sb2`.

The plausibility limits in the reader are set against the corpus: the largest real table holds 384
lines and the longest real line is 368 bytes.

Per game:

| Game | Tables | Lines |
|---|---:|---:|
| Employee of the Month | 220 | 3,002 |
| Battle for Bikini Bottom | 159 | 2,229 |
| Scooby-Doo 2 | 369 | 2,421 |
| The SpongeBob SquarePants Movie | 247 | 3,205 |
| Lights, Camera, Pants! | 138 | 3,562 |

## Two kinds of content

The container is one format, but what it holds is two things, and the reader surfaces the
difference.

### Dialogue tables — 258 of them

A dialogue table names its own columns in row zero, and every one of the 258 starts `Scene`, tab,
`Conver.`:

```
Scene	Conver.	Thread	Nest	Speaker	Line	Repeat	Condition	Prevent	Povent	Stage Directions
2CBDining01	a	a	a	sb	"Ok, here I am.  Gotta keep my cool. …"	0	0	0	0
```

Three measurements constrain the reader here, and two of them contradict the obvious design:

* **The schema is not fixed.** There are four distinct header rows across the 258 tables — 247 with
  11 columns, 10 with 10, 1 with 13 — and two spellings of the last column, `Stage Directions` and
  `Stage Direction`. Discover the columns from the header; do not hardcode eleven.
* **Rows are ragged.** 1,650 rows carry a different field count than their own header. A row is the
  fields it actually has, not a fixed-width record.
* **Column names are matched loosely.** `DialogueTable.IndexOf` compares without regard to case and
  treats singular and plural as equal, which is what absorbs the two spellings above.

The classification is advisory and never affects parsing, because it cannot partition the corpus
cleanly: generation 2's 52 dialogue files carry no header at all, and generation 3's string tables
are indistinguishable from its command scripts, both being tab-free plain lines.

### Command scripts — 875 of them

One verb per line, tab-separated in generation 2 and space-separated in generation 3:

```
transition	openhalf
setchar	patbowling
startanim	dance	2
```

Corpus verb frequency: `transition` 517, `caption` 517, `setchar` 392, `walk` 204, `walkgrid` 121,
`block` 43, `unblock` 31. The last three tie the scripts to the `GRID` records described in
[awe-scene-files.md](awe-scene-files.md) — the scripts are what proves that a walkable-area system
exists at all.

## The text is Windows-1252, not Latin-1

650 bytes across the corpus fall in `0x80`–`0x9F`: 330 × `0x92` (a curly apostrophe), 319 × `0x85`
(an ellipsis) and 1 × `0x96` (an en dash). Latin-1 renders all three as C1 control characters, so
the dialogue would come out with control codes in the middle of sentences.

Since `0xA0`–`0xFF` is identical between the two encodings, the fix is a 32-entry lookup over that
one range rather than `Encoding.GetEncoding(1252)`, which needs `CodePagesEncodingProvider`
registration and is awkward under trimming. `Core/BinaryIO/Windows1252.cs` is that lookup, and it is
a deliberate departure from this repository's `Encoding.Latin1` convention.

## Generation 4

*Nighty Nightmare* drops the container entirely: its 229 scripts are plain `.txt`. They are also a
**different language** — space-separated, with `if` (529 uses), `var`, `set`, `setobjvar`, `script`,
`enable`, `playsound`, `spawnatobj`, `loadlevel` and `*`-prefixed lines. They need their own
tokeniser and are not folded into this reader. Its `dialogue.txt` is plain text in the same tabular
shape, which is why `DialogueTable.Parse` takes a string and `FromScript` merely decodes and
delegates.

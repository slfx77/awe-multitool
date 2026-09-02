# tools/reverse-engineering/jn2

Recovers the class tables of **Jimmy Neutron vs. Jimmy Negatron** from `Neutron2.exe`, the way
`../extract-gam-classes.py` does for the first game. The output is
`src/AweMultitool/Assets/gam-classes-jn2.json`, embedded in the assembly and read by
`GamClassTable` whenever a file is opened from a Negatron install.

The extraction chain reads
`Sample/Builds/The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)/DATA1`.
That directory must contain the shipped `Neutron2.exe`, `gam/`, and `omt/` trees. Install the pinned
disassembler dependency from the repository root first:

```powershell
python -m pip install -r tools/requirements.txt
Push-Location tools/reverse-engineering/jn2
```

Run the chain from this directory because its generated intermediates are handed from one stage to
the next here. Those JSON files are ignored; only the final asset is tracked. The comparative
`rt.py`/`sweep.py` probes additionally require `Sample/Backups/Neutron.exe.orig`, and
`spritecensus.py` additionally requires the first game's staged `DATA1/gam` tree. The corpus-only
probes do not require Capstone.

## Why the sequel needs its own pass

The `.gam` format is byte-identical between the two games — 30 files, 5,317 objects, every additive
checksum verifies under the first game's reader — but almost nothing *about* it carries over. Of the
87 classes the sequel places, only 53 share a code with the original, and a shared code can mean
different art. Read with the first game's table, 34 of its classes are unknown and the rest are
liable to be wrong.

The extraction also cannot be a copy of the first game's, because the sequel's factory is shaped
differently:

* **There is no registry to read.** The first game's `.gam` codes come from a `{char[4], char[32]}`
  table at VA `0x4f2928`. The sequel has a similar-looking table at `0x53ca50`, and it is a trap: it
  is one section of a three-section **editor palette** at `0x53c618`, holds 97 of the 162 classes,
  and is missing `3JIM` and `3GRT` — the player character and the sequel's most-placed object.
* **The factory is one function**, `CreateObjectFromCode` at `0x4912d0`–`0x49590a`: a fourCC compare
  tree whose equal edges land on creation blocks. MSVC lowered three sub-ranges of it to **jump
  tables**, which a compare-tree walk alone never follows.
* **Fetch helpers are typed.** `0x4b2860` fetches a `'Canv'` (a sprite) and `0x4b2c80` a `'3DSh'` (a
  mesh). They look alike at the call site and mean opposite things: `sprites.omt` holds 306 canvases
  and no shapes at all, so reading one as the other invents bindings that can never resolve.

## The chain

Run in order. Each stage writes JSON the next one reads.

| Script | Writes | What it recovers |
|---|---|---|
| `s1_survey.py` | `survey.json` | Corpus/palette fourCC immediates across `.text`, with their preceding bytes |
| `s5_factory.py` | `factory_raw.json` | The compare tree and its jump tables: code → creation block → constructor, `sizeof`, class id |
| `s6_rtti.py` | `rtti_check.json` | Constructor → vtable → RTTI type descriptor |
| `s7_art.py` | `art_raw.json` | Per-constructor art: `.omt` container plus chunk id, `.ase`, `.grn`, `.png` |
| `s8_final.py` | `factory.json`, `art.json`, `palette.json` | Merges the three, resolving each class's identity three ways and recording editor-palette names |
| `s9_corpus_art.py` | `corpus_art.json` | Which `.gam` properties name art files, per class — the data-side cross-check |
| `s10_finish.py` | (updates both) | Folds the corpus evidence in and marks the Granny-bound classes |
| `s11_span.py` | (updates `art.json`) | Second art pass by linear span, the way the first game's extractor attributes |
| `s4.py` | `starts.json`, `loaders.json` | Each level class: constructor, vtable, `InitGame`, container and sky |
| `mk.py` | `skies.json` | The per-level sky table and the time-of-day selector's evidence |
| `build-gam-classes-jn2.py` | **the asset** | Shapes all of it into `gam-classes-jn2.json`, applying the corrections below |

`jn2lib.py` is the shared PE/capstone harness; `omtdir.py` reads a container directory, which is how
a claimed chunk id is checked against the container that is supposed to hold it. `rt.py`, `sweep.py`,
`s2.py`, `shapes.py`, `spritecensus.py`, `attr.py` and `wiring.py` are the session's own probes, kept
because each is a worked example of finding one shape in this binary.

The auxiliary probes have deliberately different outputs:

| Probe | Output |
|---|---|
| `rt.py` | Importable interactive PE/disassembly helper; no standalone report |
| `sweep.py` | Instruction counts on stdout and ignored `sweep_jn1.pkl` / `sweep_jn2.pkl` caches |
| `s2.py` | Function-start count on stdout and ignored `starts.json` |
| `shapes.py` | Dangling-link report on stdout and ignored `shapes.json` |
| `attr.py`, `spritecensus.py` | Census reports on stdout only |
| `wiring.py` | Wiring summary on stdout and ignored `propstats.json` |

A complete run currently emits 162 class rows, 15 level-sky rows, and mappings for all 30 shipped
entity files. The canonical asset is byte-for-byte reproducible; its SHA-256 is
`74E67BEBB06D2865056146F65705AA9AE8A81D75327A6CCA318B05A7A0B46E06`.

## Corrections applied on top of the extraction

Every one comes from an adversarial verification pass that re-derived the results independently.
`build-gam-classes-jn2.py` applies them; the reasoning is in its docstring.

1. **`icons.omt` shape 3 is not a binding.** Five classes appeared to fetch it from a shared helper
   at `0x49c6a0`. The site calls a *virtual* (`call [edx+0xc8]`), not the shape fetch, so the `3` is
   a method argument — and `icons.omt` holds no shapes to fetch.
2. **Canvas fetches re-filed as sprites**, and every surviving shape id checked against its
   container's directory. One survivor (`3MIN`, `sprites.omt#88`) is dropped by that check.
3. **Ten compiled-in `SpriteIndex` defaults** the `mov [reg+0x594], imm32` scan attributed to no
   class, each confirmed by every corpus row of that class carrying the same pair.
4. **The editor-only flag**, which is what the engine actually tests before drawing a `.gam` sprite.

## The editor-only flag

`CEditor::ResetLevel` (`0x4a8ad0` here, `0x46e570` in the first game) walks every object the level
created and hides the ones whose class raised the byte at `object+0xd0` in its constructor. The
branch that would spare them needs `CEditor+0x8c`, which is written exactly once in the whole
executable — to 0, at `0x4a4be2` — so in the shipped game they are hidden unconditionally.

This matters because the sequel broke the shortcut the first game allowed. There, every marker class
kept its art in `icons.omt`, so filtering by container name reproduced what the player saw. Here
`C3DCheckPoint` has a canvas in `sprites.omt` — the world database, next to the tree canopies — and
296 checkpoint flags flood a level view that filters by name. Both games are now read by class
instead.

A class that shows itself again afterwards is exempt, and three mechanisms do it. `CreateSprite` is
one — that is why pickups are drawn in both games despite raising the same byte, and `spriteGate`
names the property that decides it. The story gate is another, and `C3DArrow` is its only user: it
overrides slot `0x42c` of its own vtable with `0x420710`, which reads the counter its `RequiredTask`
names and shows itself when `ExactLevel` matches or `RequiredLevel` is reached. Arrows mark the
doors the player can enter, and slot `0x3c0` bobs them with an `fsin`. `selfShows` records which
mechanism applies.

The third is activation, and it is where the two games diverge on the same class. The first game
chains its checkpoints — each hides itself when passed and shows the next — so its 22 flags are
world art. This one dropped the chain: slot `0x40` (`0x426fb0`) logs `Point checked for number %d`
and writes `autosave.tsk`, no slot of the vtable reaches `ShowSprite`, and the canvas its 296 rows
name is a leftover editor icon. Same code, same container, opposite answers — which is the whole
reason the flag has to be recorded per game rather than inferred.

## Known limits

* `3SPH` (`C3DSphere`, 2 rows) reaches a constructor that binds no art anywhere the scan can see.
* Eleven distinct level containers named by the 36 compiled loader classes were never shipped.
  Only four of the 30 shipped entity files map to an absent base container: `Level2.gam` and
  `Template.gam` both require `level2.omt`, `Level3b.gam` requires `level3B.omt`, and
  `Level4C.gam` requires `level4c.omt`.
* Fifteen `.ase` and five `.png` the constructors name are absent from the install, `C3DUltraLord`'s
  eight meshes included. Those classes never appear in the shipped game either.

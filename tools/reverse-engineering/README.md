# tools/reverse-engineering

One-off scripts that read the game's executables directly, to recover data the game keeps in its
code rather than its data files. They are here so the results in `src/AweMultitool/Assets/` and the
notes in `docs/re/` can be re-derived and checked, not because the tool needs them at runtime.

Everything reads `Sample/Builds/Jimmy Neutron Boy Genius (2001-10-2, PC - Final)\DATA1`. Run them
from the repo root with the corpus present; the path is hard-coded at the top of each script.

**Read the pristine copies for analysis.** `Neutron.exe` and `NeutronSW.exe` in the game directory
are patched (see [`docs/re/cd-check.md`](../../docs/re/cd-check.md)); the untouched originals are in
`Sample/Backups/*.orig`. Scripts that key off the original instruction bytes — `probe_gates.py` in
particular — find nothing in the patched files and say so by returning an empty candidate list.

---

## Shared modules

### `pe.py`

Minimal PE reader: `load(path)` returns `(bytes, imagebase, sections)`, and `va2off` / `off2va`
convert between virtual addresses and file offsets. Run directly (`python pe.py <exe> [offset…]`) to
print the section table and resolve file offsets to VAs.

Note that section entries are `(name, rva, vsize, rawptr, rawsize)`, so a VA whose `rva` falls inside
`vsize` but past `rawsize` is **BSS** — uninitialised data with no bytes in the file. That
distinction is what proves the input globals cannot be preset by a static patch.

### `strings.py`

ASCII string scanner returning `(offset, text)` pairs. Run directly with an optional regex to filter:
`python strings.py <exe> "cdrom|insert"`.

Both are imported as siblings by every script here. Do not add a `sys.path` shim — the directory
containing the running script is already first on `sys.path`.

**Do not name a script here after a stdlib module.** The harvested disassembler arrived as `dis.py`
and shadowed the standard `dis`, which CPython imports while rendering the `~~~^~~` markers in a
traceback: any sibling script that raised an exception silently executed the disassembler instead of
printing the error. It is `disasm.py` for that reason.

---

## Asset-table extraction

These produce the JSON tables embedded in the assembly.

### `extract-ase-classes.py`

Recovers which `.ASE` mesh belongs to which engine class, and which PNG that class binds.

Neither fact is in the mesh files. An `.ASE` names its texture with an absolute path into the
artist's machine — every one of the 631 references in this game points at `D:\` or `H:\`, and 595
name `.bmp` files that never shipped — so the string can never resolve. The engine ignores it: each
C++ class carries a PNG filename compiled in, loads it as `png\<name>`, and registers its animation
meshes by name when it is constructed.

The script scans `Neutron.exe`'s `.text` section for the two call shapes that do this registration:

    push <slot> ; push <strAddr> ; call [reg+0xF0]     texture registration
    push <ase>  ; push <tag>     ; call [reg+0xD8]     animation registration

and joins the string addresses against the PE's string table. Output feeds
`src/AweMultitool/Assets/ase-classes.json`, which is embedded in the assembly and read by
`AseClassTable`. The raw grouped call sites are dropped beside the script as `classcalls.json`
(generated, not tracked).

The result was cross-checked against an independent Ghidra decompilation of the same binary; the two
agreed on the file membership of 49 of the 51 classes both passes found, and the differences were
additive rather than contradictory.

### `fix-class-textures.py`

Repairs the per-mesh texture in `ase-classes.json` after the extraction above. A class can register
several skins into numbered slots — slot 0 is what the engine draws by default; higher slots are
swapped in by gameplay (`jimyshock.png` is Jimmy's electrocution-gag X-ray skeleton,
`comandertalk.png` the commander's talking face). Each mesh takes the nearest slot-0 registration by
code address, because adjacent constructors can merge into one proximity group whose first texture
belongs to a neighbour. Three bird meshes are pinned by hand: their `bats.png` binding goes through
a `jmp` into a shared tail (VA `0x44181d`) that the call-shape scan cannot see.

It re-derives the registrations from the executable and rewrites
`src/AweMultitool/Assets/ase-classes.json` in place, so that table must exist first.

### `extract-gam-classes.py`

Recovers the `.gam` entity class tables — the other half of what only the executable knows:

- the class registry at VA `0x4f2928`: `{char[4] code, char[32] name}` records mapping a `.gam`
  fourCC (`3PHO`) to its C++ class (`C3DPhoneBooth`);
- each constructor's compiled-in art, found by walking the entity factory's compare tree
  (`cmp eax, '<code>'`, lowered to `sub eax` deltas for nearby codes) to the constructor and
  scanning it for `push "<name>.omt"` plus the shape-id push, or a registered `.ASE`. Codes the
  tree hides behind deltas are anchored through the constructor's own
  `push '<code>' ; mov ecx, reg` self-registration;
- each level loader's sky container, paired by position: outdoor loaders push a
  night/dusk/day choice beside their own container, `level7` pushes its `space.omt` just after.

Output is `src/AweMultitool/Assets/gam-classes.json`, embedded and read by `GamClassTable`. It is
what places the phone booths, rocks, trash cans and characters when a level is assembled, and what
gives each level its sky.

**Two `levelSkies` entries are hand-maintained on top of the extraction** — re-running the script
must not silently drop them. `level2b` is a three-way sky level the loader-pairing scan misses
(its call site is `0x450f2c`), and `level4c` is recorded as `nightsky.omt` rather than its literal
daytime default because its content is gated to scene 460–480, where only the night arm of the
selector at `0x44df50` can run. Evidence: the time-of-day section of
`docs/formats/awe-game-formats.md`.

**`gam-classes.json` is written in two passes.** Run `mark-editor-classes.py` after this script or
the table ships without the flags the viewer depends on.

### `mark-editor-classes.py`

Second pass over `gam-classes.json`, in the manner of `fix-class-textures.py`: the table must exist
first. Adds the game identity (`game`, `title`, `executable`) that tells an install of this game from
an install of its sequel, and three per-class facts the first pass does not look for:

- `editorOnly` — the class raises the byte at `object+0xd0` in its constructor, so `CEditor::ResetLevel`
  (`0x46e570`) hides every instance at load. Twelve classes do. The container name is *not* what the
  engine tests, which matters because `C3DArrow` and `C3DCheckPoint` keep their art in `sprites.omt`
  beside real world sprites.
- `selfShows` — how the class shows itself again after the loader hides it, so the flag above
  describes how it starts rather than whether the player sees it. `storyGate` for `C3DArrow`, which
  un-hides when the counter its `RequiredTask` names reaches `RequiredLevel` — that is how door
  markers appear at the right moment. `activation` for `C3DCheckPoint`, whose flags chain: each
  hides itself when passed and un-hides the next, so one stands lit at a time.
- `ignoresGamSprite` — the class installs its own canvas and never reads the row's `SpriteDatabase`,
  so the row's value is a stale editor marker. The atoms and the leaves.
- `spriteGate` — a property the class's own `CreateSprite` tests, which exempts it from the flag
  above. `C3DPickupItem` raises the byte and then re-shows itself unless `InitallyActive` is 0.

Reads the pristine `Sample/Backups/Neutron.exe.orig`. Both encodings of the store are matched: the
immediate form, and the `mov [reg+0xd0], al` that `C3DPickupItem` uses with `al` set far above.

---

## The sequel

[`jn2/`](jn2/README.md) recovers the same tables from `Neutron2.exe` for *Jimmy Neutron vs. Jimmy
Negatron*, writing `src/AweMultitool/Assets/gam-classes-jn2.json`. It is a separate chain rather than
a `--build` switch on `extract-gam-classes.py` because the sequel's factory has a different shape:
there is no class registry to read, the compare tree is partly lowered to jump tables, and the
container-fetch helpers are typed by chunk kind. See that README for the details and for the
corrections applied on top of the extraction.

---

## Compatibility work

### `cd-check-patch.py`

The original disc-gate patcher: rewrites the media-presence routine's first three bytes from
`83 EC 28` to `B0 01 C3` in both `Neutron.exe` and `NeutronSW.exe`, refusing to run if the bytes are
not what it expects and reporting cleanly if the patch is already applied.

**Superseded by the `AweMultitool fix` verb**, which does the same edit with backups and verification.
This is kept as the primary source for what the patch actually is — it is the script that produced
the shipped patch, and its byte-level assertions are the executable form of
[`docs/re/cd-check.md`](../../docs/re/cd-check.md). Prefer the tool for anything routine.

Unlike everything else here, this one **writes to the game directory**.

### `disasm.py`

Annotating linear disassembler over `Neutron.exe`, decoding the handful of opcodes that carry the
information worth reading — `push imm32` (resolving the immediate against the string table and
printing the string inline), `push imm8`, `call`/`jmp rel32`, short and near `jcc`,
`mov eax,[imm32]`, and `call [imm32]` — and hex-dumping everything else a byte at a time.

That narrow decoder is enough to read a control-flow skeleton with its string literals attached,
which is how `InitDisplay` was mapped (`python disasm.py init`) and how `main`'s startup gate chain
was found (`python disasm.py start`). `python disasm.py raw <va> <len>` hex-dumps an arbitrary range.

Supports [`docs/re/display-and-windowing.md`](../../docs/re/display-and-windowing.md) and
[`docs/re/cd-check.md`](../../docs/re/cd-check.md).

---

## Executable probes

Single-purpose scans written during the compatibility investigation. Each prints a report and exits;
none takes arguments except where noted. They are kept because they are the evidence behind
`docs/re/`, and because each one is a working example of finding a specific shape in these binaries.

| Script | What it recovered | Supports |
|---|---|---|
| `probe_exe.py` | PE census of all three binaries: subsystem, linker timestamps, section table, and the full import list per DLL with DirectX/registry/drive APIs called out. Establishes that `Neutron.exe` imports 194 symbols from `OMT2.dll` and only four from USER32 | all three notes |
| `probe_strings.py` | Broad string sweep for failure-mode vocabulary (`insert`, `cdrom`, `directdraw`, `fullscreen`, `window`, …) with the VA of each hit. First pass on any new question | all three notes |
| `probe_display.py` | Narrower string sweep aimed at a configuration surface — command-line switches, `.ini`/`.cfg` names, registry paths, resolution words. Found none, which is the finding | display |
| `probe_cdcheck.py` | Cross-references to the disc-gate strings, and the `GetDriveTypeA` import thunk and its call sites | cd-check |
| `probe_check.py` | The disc-gate routine's string operands, plus every `call rel32` that targets `0x45e860`, with surrounding bytes — this is what identified the single call site at `0x46a587` | cd-check |
| `probe_gates.py` | Runs the same identification against **both** executables by instruction signature rather than by address, confirming the routine sits at `0x45e860` in `Neutron.exe` and `0x45e920` in `NeutronSW.exe` | cd-check |
| `probe_initdisplay.py` | Which functions reference the display-init log strings (`InitDisplay()`, `OMediaFullscreenWindow()`, `Window Created`, `OMT SingleWindow`), walking back to each containing function | display |
| `probe_ctor.py` | Resolves IAT slot `0x48d2ac` to its `OMT2.dll` export, finds that export in the DLL, and disassembles it. This is what named `??0OMediaFullscreenWindow@@QAE@PAVOMediaSupervisor@@_N@Z` and showed how it consumes its `bool` argument | display |
| `probe_res.py` | Clusters of `push 640` / `push 480` / depth constants in `.text`, looking for a resolution decision to patch | display |
| `probe_res2.py` | Every occurrence of 640 and 480 in either binary, split by section — the data-side answer to the same question | display |
| `probe_activate.py` | Annotated disassembly of the `OMT2.dll` fullscreen-window and `DefWindowProcA` regions, labelling `SW_*` and `WM_*` immediates | display |
| `probe_wndproc.py` | Import-thunk resolution plus every `call [slot]` site for the window APIs in `OMT2.dll` — `CreateWindowExA`, `RegisterClassA`, `ShowWindow`, `SetWindowLongA` | display, input |
| `probe_imports.py` | The same caller listing driven by an API name list, for either binary. Takes an optional module name argument (default `OMT2.dll`) | display, input |
| `probe_dik.py` | **Input feedstock.** Searches `Neutron.exe` for DirectInput scan codes (`DIK_UP` = `0xC8` …) and tallies the call target that most often follows one. The absence of a dominant key-query call is what redirected the investigation away from DirectInput | input |
| `probe_input.py` | **Input feedstock.** Annotated disassembly of the two `GetAsyncKeyState` call sites in `OMT2.dll` (`0x100f3f12`, `0x100f5337`) with VK constants labelled — the OMT-side input path the game does *not* use | input |

`probe_dik.py` and `probe_input.py` are the pair that established the negative result behind
[`docs/re/input-controls.md`](../../docs/re/input-controls.md): the game reaches neither DirectInput
nor OMT's own key API. Extend those two first when the input hook at `src/native/JimmyHook` needs
more ground truth.

### Known rough edges

The probes are session artefacts, kept as they ran rather than tidied:

- `probe_cdcheck.py` and `probe_gates.py` resolve an import thunk by searching for a dword equal to
  the hint/name **VA**. The import lookup table stores an **RVA**, so that search can come up empty
  and the script prints `?` for the thunk address. `probe_wndproc.py` and `probe_imports.py` walk the
  import directory properly and are the ones to copy from.
- Several scripts hard-code addresses discovered during the session (`probe_activate.py`,
  `probe_input.py`, `probe_initdisplay.py`). They are correct for this build and no other.

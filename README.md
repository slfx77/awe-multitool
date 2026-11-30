# AWE Multitool

Tooling and reverse-engineering notes for the PC games of **AWE Games** — eight titles shipped
between 2001 and 2006 on their own layer over Open Media Toolkit, starting with *Jimmy Neutron: Boy
Genius*.

Two things live here:

- **Asset tooling** — readers for the games' file formats (InstallShield 5 and 7 cabinets, OMT
  containers and canvases, loose images and RIFF/WAVE audio, `.gam` levels, `.ASE`, Granny 1 and
  Granny 2 meshes, the obfuscated script and dialogue tables, and the scene records that describe a
  pre-rendered room), a CLI, and a WinUI viewer that renders supported meshes and levels through
  shared native Direct3D 12 controls, with the existing three.js backend retained for other inputs,
  composites generation-2/3 rooms, and previews generation-4 collision grids.
- **Making the games run on a modern machine** — a documented set of fixes, plus `JimmyHook`, a
  small proxy DLL that adds remappable controls, true widescreen, and survives Alt-Tab.

No game files are included or distributed. Everything here works against your own copy.

## The games

| Title | Year | Engine generation |
|---|---|---|
| Jimmy Neutron: Boy Genius | 2001 | Gen 1 — real-time 3D |
| SpongeBob: Operation Krabby Patty | 2001 | *unrelated engine — out of scope* |
| Jimmy Neutron vs. Jimmy Negatron | 2002 | Gen 1 — real-time 3D |
| SpongeBob: Employee of the Month | 2002 | Gen 2 — pre-rendered |
| SpongeBob: Battle for Bikini Bottom (PC) | 2003 | Gen 2 — pre-rendered |
| Scooby-Doo 2: Monsters Unleashed | 2004 | Gen 2 — pre-rendered |
| The SpongeBob SquarePants Movie | 2004 | Gen 3 — no container |
| SpongeBob: Lights, Camera, Pants! | 2005 | Gen 3 — no container |
| SpongeBob: Nighty Nightmare | 2006 | Gen 4 — loose/self-describing |

All nine ship as InstallShield installers — four at cabinet version 5, five at version 7 — and the
tool reads both through one path.

The *Battle for Bikini Bottom* and *Scooby-Doo 2* PC games are AWE originals, unrelated to the
console games of the same name. See **[docs/formats/awe-engine-family.md](docs/formats/awe-engine-family.md)**
for the full survey: what decodes today, what each generation changed, and what is left to solve.

What AWE supports for each game build and media type, and what remains to reach Supported, is in
**[docs/game-compatibility.md](docs/game-compatibility.md)**.

## Getting started

```
dotnet build
dotnet run --project src/AweMultitool -- --help
```

On Windows, running the executable with no verb opens the GUI; any verb keeps it on the command
line. The portable `net10.0` target runs the CLI on other operating systems.

`AweMultitool capabilities` writes a versioned JSON report of registered executable
operations, with stable identifiers, input kinds, supported platforms and required
dependencies. It performs no source scan and emits no banner. The report describes
processing contracts; it is not a format-revision or native-rendering parity matrix.

Explore opens one source for **Data**, **Maps**, and **Assets**. For a game folder, Data shows scripts, dialogue and
entity records; Maps contains levels, scenes and collision grids; Assets contains models, textures
and audio. The source header refreshes all views, and changing views retains native preview
controls. Settings saves the shared theme and language preferences; the equivalent portable
command is `AweMultitool preferences --theme dark --language en-US`. See
[the modernization milestone](docs/modernization.md) for build instructions, validation and scope.

**Open archive...** browses an InstallShield header/cabinet without extracting the installation.
Data shows every original file-table record; Assets previews standalone images and WAVE audio.
Filter the catalog, check records, and export selected originals while preserving duplicate paths as
distinct identities. Maps and companion-based native previews continue to use game folders.
The portable JSON equivalent requires explicit record IDs for export:

```text
AweMultitool archive-browse data1.hdr
AweMultitool archive-browse data1.hdr --entry records/00000000 records/00000001 -o selected
```

See [archive identities, limits and acceptance evidence](docs/formats/archive-explore.md).

Extraction starts at the installer, and both cabinet versions are handled automatically:

```
AweMultitool archive "D:\data1.hdr" -o extracted
AweMultitool canvas  extracted -o png
AweMultitool audio   extracted -o wav
```

To export one stored image frame or authored DDS mip, select a single loose file:

```text
AweMultitool canvas animation.gif --frame 1 -o png
AweMultitool canvas texture.dds --mip 2 -o png
```

These indices start at zero; the omitted frame or mip is zero. Output names include
`.frame-N.mip-N.png`. Unsupported selections fail instead of substituting base pixels.
Without either option, existing directory and container exports retain their defaults.
The Textures pane's **Export current frame/mip PNG** action exports the same authored
pixels, including their original colors and alpha rather than the selected display channel.

`audio` recognizes both OMT `Wave` chunks and the later games' loose `.sbv`/`.wav` RIFF files by
magic. Directory export keeps standalone sounds below `wav/loose/` in their install-relative tree,
so repeated dialogue basenames do not overwrite one another.

Add `audio --include-encoded` to list or copy the same loose audio filename candidates
as the Audio pane, such as `AweMultitool audio music.mp3 --include-encoded -o originals`.
These candidates retain their original bytes and filename suffix. Their codec, duration
and loops remain explicitly unknown: this option does not decode or transcode them.
Without the option, the existing WAVE/OMT discovery and validation remain unchanged.

The later games add three more verbs. `script` decodes the obfuscated tables that carry every line of
dialogue and every gameplay script, `scene` reads the room descriptions — the layer list, the
walkable-area grid and the chapter index — and `entity` reads the fourth generation's entity data:
binary level files, plain `.def` class descriptions and `.txt` scripts. The GUI's
**Maps → Walk grids** pane previews and exports the level files' 512×512 collision-group rasters:

```
AweMultitool script extracted -o txt --tsv dialogue.tsv
AweMultitool scene  extracted -j json --grid grids --render rooms
AweMultitool entity extracted -o out --json json --grid grids
```

`dialogue-audio` reports exact scene-relative audio matches for the LCP PC SBT/VO layout, including
missing, ambiguous and unsupported rows. Select a source line with `--row` to export its original
WAVE; existing output files are refused. The Scripts details pane can preview uniquely matched
rows. Other games' naming schemes remain unsupported by this adapter.

```text
AweMultitool dialogue-audio DATA1/Dialogue/BM_Front.sbt
AweMultitool dialogue-audio DATA1/Dialogue/BM_Front.sbt --row 1 -o exported
```

See [dialogue/audio identity and corpus evidence](docs/formats/dialogue-audio-binding.md).

The 3D exporters share one glTF path. `mesh` handles OMT props and levels, `ase` handles the first
game's character sources, and `granny` handles both Granny generations. Granny 1 animation is
self-contained and opt-in; Granny 2 animation is always an explicitly named file—no sibling clip is
guessed:

```
AweMultitool mesh    extracted -o glb
AweMultitool ase     character.ASE -o glb
AweMultitool granny  model.grn --animate --textures png -o glb
AweMultitool granny  model.gr2 --animation idle.gr2 --textures png -o glb
```

`mesh convert`, Models and Files all read the original model into the shared
`ModelDocument`. Choose `.blend` to work in Blender or `.glb` to produce a GLB.
Each choice runs its own writer.
It accepts a named model or a folder scanned recursively. Folder batches preserve
relative directories and expand each original OMT shape by its directory ordinal,
so duplicate shape names and IDs remain distinct. Declare source units explicitly:

```text
AweMultitool mesh convert extracted converted --source-meters-per-unit 0.01 --report conversion.json
AweMultitool mesh convert game/models converted --source-root game --source-meters-per-unit 1 --format blend
AweMultitool mesh convert data1.hdr converted --archive --source-meters-per-unit 0.01
```

The optional `--source-root` controls companion resolution; output paths stay
relative to the selected input folder. Existing outputs are skipped unless
`--overwrite` is supplied. Successful outputs survive individual model failures,
which remain in the shared text/JSON report and exit code. `--omt-shape-ordinal`
is for a named container; folder conversion selects all original shapes. Explicit
Granny options apply to Granny entries in mixed batches. File-based commands and
their existing output naming are unchanged.

Use `--archive` explicitly for an OMT container, InstallShield cabinet or supported
disc image. Archive conversion preserves outer record occurrences and expands all
original OMT shapes; safe output names distinguish duplicate archive paths. The
archive supplies companions, so `--source-root` and `--omt-shape-ordinal` cannot
be combined with this mode. In Files, **Convert checked models...** uses checked
entries independently of the focused preview, with format, scale, source units
and overwrite options beside the command. Compressed entries are staged one at a
time when a reader requires seeking.

For inspection, `mesh package` saves the Blender writer's package as a ZIP from
an original ASE, selected OMT shape, or Granny model. It runs without Blender. Declare physical
source units explicitly; `--scale` defaults to one and existing packages are
skipped unless `--overwrite` is supplied:

```text
AweMultitool mesh package character.ASE character.zip --source-meters-per-unit 0.01
AweMultitool mesh package game/models/body.gr2 body.zip --source-root game --source-meters-per-unit 1 --granny-animation-source ./clips/idle.gr2
```

Package creation retains the writer's planned fidelity rows. It does not establish
a completed `.blend` conversion or rendered parity. See the [shared package
workflow](docs/model-package-workflow.md) for source selection and output behavior.

In **Models > Export**, **Prepare Blender package** uses the same operation
for the focused model or OMT shape. Set source meters per unit, output scale and
replacement policy, then choose the destination folder. The action uses the
selected Granny animation options and does not require Blender to be installed.

**Models > Source checks** offers source inspection, structural validation and
selected-writer fidelity assessment through the same operations as the CLI.
Results include source coverage, texture metadata, layers and writer limitations;
these read-only checks do not require a working preview. See
[model source checks](docs/model-source-checks.md) for units and selection behavior.

`mesh dump` streams the normalized document as JSON without decoding texture
pixels or running exporters. Source units remain unknown unless explicitly
provided. Add `--native` to request full reader-retained native payloads:

```text
AweMultitool mesh dump character.ASE > character.json
AweMultitool mesh dump game/models/body.gr2 --source-root game --native > body.json
```

The JSON output uses Shared's versioned document schema; failures go to stderr.
See [model dump behavior](docs/model-dump-workflow.md) for source selection,
ownership and interrupted-output handling.

Recursive Granny export preserves each source's relative directory. Decoded textures carry a stable
one-based export ordinal. Granny 2 raw, S3TC and both Bink texture revisions decode through managed
code, including authored mips; unsupported encodings retain their reflected slots and explicit
diagnostics. No proprietary Granny runtime is required for production decoding. Supported revisions,
limits and validation are documented in [Granny Bink texture support](docs/granny-bink-textures.md).

On Windows, `capture` uses the shared native renderer for supported source models and GLB scenes,
and falls back to the bundled three.js viewer for unsupported presentation features. Use `--renderer native`
or `--renderer web` to require a backend. Its animation clock is absolute, so scripted captures
specify the pose time:

```
AweMultitool capture model.grn --animate --animation-time 0.5 -o pose.png
AweMultitool capture model.glb --animation-time 1.25 -o pose.png
AweMultitool capture props.omt --shape-id 417 -o prop.png
```

Capture writes PNG only and refuses to replace an existing file unless `--force` is supplied.
Direct GLB input must be self-contained; external buffer and image URI files are not staged.

In a native Models or Levels preview, **Save image** saves the displayed frame. Its dropdown's
**Copy capture command** action (also **P** while the viewport has keyboard focus) copies arguments
to run after `AweMultitool`. The command retains source options and adds `--view-state` JSON for
the exact camera, projection, dimensions, lighting, wireframe and selected animation time.
It requires native rendering and cannot be combined with camera, size or animation-time overrides.
Inspector highlights appear in saved images; copied commands reproduce the scene without them.

The GUI's Assets → Meshes pane can browse `.ASE`, `.grn`, `.gr2`, `.glb`, and OMT shape sources; separate
Granny 2 animation remains an explicit file-picker action. See
[granny1.md](docs/formats/granny1.md) and [granny2.md](docs/formats/granny2.md) for the verified
format boundaries.

Files also previews individual shapes inside revision-two `.omt` containers retained in an archive
or folder. Choose a shape in the preview header when several exist; original names and chunk IDs may
repeat, so each choice retains its exact directory ordinal. Checked exports remain independent.
See [archive preview behavior and limits](docs/formats/archive-explore.md#shapes-inside-an-omt-container).

The Maps → 2D scenes pane also exposes the background and every authored `2DOB` placement independently.
Export Selected follows that visibility snapshot; Export All writes canonical complete rooms.

## Playing Jimmy Neutron on Windows 11

Start with **[docs/guides/windows-11.md](docs/guides/windows-11.md)**. It covers installing from
the disc, removing the disc check, configuring the DirectDraw wrapper for a borderless window at
your desktop resolution, and the optional widescreen and control remapping.

Most of it is automated. One command removes the disc check, installs the DirectDraw wrapper and
the `JimmyHook` proxy, and writes the configuration and launcher:

```
powershell -ExecutionPolicy Bypass -File src\native\JimmyHook\build.ps1 -Configuration Release

AweMultitool fix "C:\Games\Jimmy Neutron" ^
    --ddrawcompat DDrawCompat-v0.7.1.zip ^
    --jimmyhook src\native\JimmyHook\bin\Release\dinput8.dll
```

Add `--dry-run` to see what it would do first; `--restore` puts everything back.

The native **Game setup** pane runs the same operation with its own game folder
and supplied component paths. Preview changes before applying or restoring;
completed file actions remain visible if a later step fails or is canceled.
See [game setup behavior](docs/game-setup-workflow.md) for backup and restore rules.

## Layout

| Path | What it holds |
|---|---|
| `src/AweMultitool/` | The .NET app: format readers (`Core/`), CLI verbs (`CLI/`), install fixes (`Core/Install/`), GUI (`App/`) |
| `src/native/JimmyHook/` | The 32-bit proxy `dinput8.dll`: control remapping, widescreen, Alt-Tab survival |
| `docs/formats/` | File-format specifications |
| `docs/re/` | Executable behaviour: the disc check, display and windowing, input |
| `docs/guides/` | The Windows 11 guide |
| `tools/` | Python probes and the headless Ghidra pipeline used to derive the above |
| `../CorpusTool/profiles/AweMultitool.json` | The private test corpus definition: which discs, how each is dated, expanded and stored. Built into the git-ignored `Sample/` by the sibling CorpusTool repository (see `CLAUDE.md`) |
| `tests/` | xUnit tests. Corpus-dependent ones skip when the games are absent, so a bare clone runs green |

## License

AweMultitool is 0BSD-licensed (see [LICENSE](LICENSE)). A few files adapt third-party
open-source code under their own licenses — most notably the Bink texture decoder in
`src/AweMultitool/Core/Formats/Bink/`, which adapts FFmpeg's LGPL-2.1-or-later Bink decoder,
and the Granny 2 Oodle decompressors, which adapt MIT/Boost-licensed implementations. Each
adapted file carries its provenance in its header; the complete inventory lives in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

No game assets, executables, or DLLs are included or distributed. Four small tables of facts recovered from
the games (class names and codes, mesh and texture names, record lengths) are embedded; they are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The format readers exist for
preservation and interoperability with discs you own.

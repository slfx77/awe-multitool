# AWE Multitool

Tooling and reverse-engineering notes for the PC games of **AWE Games** — eight titles shipped
between 2001 and 2006 on their own layer over Open Media Toolkit, starting with *Jimmy Neutron: Boy
Genius*.

Two things live here:

- **Asset tooling** — readers for the games' file formats (InstallShield 5 and 7 cabinets, OMT
  containers and canvases, loose JPEG/Targa/DDS, `.gam` levels, `.ASE` meshes, the obfuscated script
  and dialogue tables, and the scene records that describe a pre-rendered room), a CLI, and a WinUI
  viewer that renders meshes and levels through three.js, composites generation-2/3 rooms, and
  previews generation-4 collision grids.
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

## Getting started

```
dotnet build
dotnet run --project src/AweMultitool -- --help
```

Running the executable with no verb opens the GUI; any verb keeps it on the command line.

Extraction starts at the installer, and both cabinet versions are handled automatically:

```
AweMultitool archive "D:\data1.hdr" -o extracted
AweMultitool canvas  extracted -o png
AweMultitool audio   extracted -o wav
```

The later games add three more verbs. `script` decodes the obfuscated tables that carry every line of
dialogue and every gameplay script, `scene` reads the room descriptions — the layer list, the
walkable-area grid and the chapter index — and `entity` reads the fourth generation's entity data:
binary level files, plain `.def` class descriptions and `.txt` scripts. The GUI's
**Gen 4 grids** tab previews and exports the level files' 512×512 collision-group rasters:

```
AweMultitool script extracted -o txt --tsv dialogue.tsv
AweMultitool scene  extracted -j json --grid grids --render rooms
AweMultitool entity extracted -o out --json json --grid grids
```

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

## Layout

| Path | What it holds |
|---|---|
| `src/AweMultitool/` | The .NET app: format readers (`Core/`), CLI verbs (`CLI/`), install fixes (`Core/Install/`), GUI (`App/`) |
| `src/native/JimmyHook/` | The 32-bit proxy `dinput8.dll`: control remapping, widescreen, Alt-Tab survival |
| `docs/formats/` | File-format specifications |
| `docs/re/` | Executable behaviour: the disc check, display and windowing, input |
| `docs/guides/` | The Windows 11 guide |
| `tools/` | Python probes and the headless Ghidra pipeline used to derive the above |
| `tests/` | xUnit tests. Corpus-dependent ones skip when the games are absent, so a bare clone runs green |

## License

AweMultitool is MIT-licensed (see [LICENSE](LICENSE)). A few files adapt third-party
open-source code under their own licenses — most notably the Bink texture decoder in
`src/AweMultitool/Core/Formats/Bink/`, which adapts FFmpeg's LGPL-2.1-or-later Bink decoder,
and the Granny 2 Oodle decompressors, which adapt MIT/Boost-licensed implementations. Each
adapted file carries its provenance in its header; the complete inventory lives in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

No game assets, executables, or DLLs are included or distributed. The format readers exist for
preservation and interoperability with discs you own.

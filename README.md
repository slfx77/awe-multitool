# AWE Multitool

AWE Multitool (AMT) reads, previews and exports the files of the PC games that AWE Games made between 2001 and 2006, from *Jimmy Neutron: Boy Genius* to *SpongeBob: Nighty Nightmare*. It runs as a Windows app and as a command line for Windows and Linux, and it can make *Jimmy Neutron: Boy Genius* run on Windows 11.

No game files are included: it works with your own copy.

## Features

- **Explore** a game folder, installer or archive: scripts, dialogue and entity records under Data; levels, pre-rendered rooms and walk grids under Maps; models, textures and audio under Assets.
- **Installers and containers**: browse and extract the InstallShield 5 and 7 cabinets every disc ships, and the games' OMT containers, without installing the game.
- **Export** images to PNG, sounds to WAV, and models (OMT shapes, `.ASE`, Granny 1 and 2) with their animation to GLB or Blender.
- **Scripts and dialogue**: decode the obfuscated script and dialogue tables to text, and match dialogue lines to their voice files.
- **Windows 11 fixes** for *Jimmy Neutron: Boy Genius*: disc check, a borderless DirectDraw wrapper, widescreen and remappable controls.

## Game support

<!-- game-compatibility:begin -->

**✓** works · **◐** partly works · **✗** not available · **CLI** command line only · **?** not rated yet · **n/a** the game has no such content.

| Game | Platform | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| [Jimmy Neutron: Boy Genius](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | n/a | ◐ | ? | ◐ | ◐ | ◐ | ◐ |
| [Jimmy Neutron vs. Jimmy Negatron](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | n/a | ◐ | ◐ | ◐ | ◐ | ? | ◐ |
| [SpongeBob: Employee of the Month](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ◐ | ◐ | ◐ | ◐ | ◐ |
| [SpongeBob: Battle for Bikini Bottom](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ◐ | ◐ | ◐ | ◐ | ◐ |
| [Scooby-Doo 2: Monsters Unleashed](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ? | ◐ | ◐ | ◐ | ◐ |
| [The SpongeBob SquarePants Movie](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ? | ◐ | ◐ | ? | ◐ |
| [SpongeBob: Lights, Camera, Pants!](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ◐ | ◐ | ◐ | ? | ◐ |
| [SpongeBob: Nighty Nightmare](docs/game-compatibility.md) | Windows | ◐ | ◐ | ◐ | ? | ◐ | ? | ◐ | ◐ | ◐ | ◐ |

A row covers every build of the game on that platform (demos, prototypes, regional releases and handset packages) and shows the best rating among them. [Game compatibility](docs/game-compatibility.md) rates each build, explains every rating and lists the current work. 1 catalogued build outside the project scope is not shown.

<!-- game-compatibility:end -->

## Download

Get the latest build from [Releases](https://github.com/slfx77/awe-multitool/releases). One ZIP holds every program:

| Folder | Program |
| --- | --- |
| `AweMultitool-GUI/win-x64` | The Windows app (Windows 10 version 1809 or later, x64) |
| `AweMultitool-CLI/win-x64` | The command line for Windows |
| `AweMultitool-CLI/linux-x64` | The command line for Linux (extract with `unzip` to keep the executable bit) |

Each program carries its own .NET runtime.

## Usage

Start `AweMultitool.exe` and open a game folder or its `data1.hdr` installer in **Explore**. On the command line, extraction starts at the installer:

```
AweMultitool archive "D:\data1.hdr" -o extracted
AweMultitool canvas  extracted -o png
AweMultitool audio   extracted -o wav
AweMultitool mesh    extracted -o glb
```

[Using AWE Multitool](docs/usage.md) walks through every command and pane; the [command-line reference](docs/cli-reference.md) lists every command.

## Jimmy Neutron on Windows 11

[The Windows 11 guide](docs/guides/windows-11.md) covers installing from the disc, removing the disc check, the DirectDraw wrapper for a borderless window at your desktop resolution, and the optional widescreen and control remapping. One command, or the **Game setup** pane, applies all of it; `--dry-run` previews and `--restore` undoes it:

```
AweMultitool fix "C:\Games\Jimmy Neutron" --ddrawcompat DDrawCompat-v0.7.1.zip --jimmyhook dinput8.dll
```

## Documentation

- [Game compatibility](docs/game-compatibility.md): every build's ratings and what remains
- [The AWE engine family](docs/formats/awe-engine-family.md): the games, their four engine generations and what each changed
- [Using AWE Multitool](docs/usage.md) and the [command-line reference](docs/cli-reference.md)
- [Building from source](docs/building-from-source.md), including the project layout
- File formats in [docs/formats](docs/formats) and executable behavior in [docs/re](docs/re)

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

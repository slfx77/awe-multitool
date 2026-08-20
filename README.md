# JimmyPCTool

Tooling and reverse-engineering notes for the 2001 THQ PC game *Jimmy Neutron: Boy Genius*.

Two things live here:

- **Asset tooling** — readers for the game's file formats (InstallShield 5 cabinets, OMT
  containers and canvases, `.gam` levels, `.ASE` meshes), a CLI, and a WPF viewer that renders
  meshes and levels through three.js.
- **Making the game run on a modern machine** — a documented set of fixes, plus `JimmyHook`, a
  small proxy DLL that adds remappable controls, true widescreen, and survives Alt-Tab.

No game files are included or distributed. Everything here works against your own copy.

## Getting started

```
dotnet build
dotnet run --project src/JimmyPCTool -- --help
```

Running the executable with no verb opens the GUI; any verb keeps it on the command line.

## Playing the game on Windows 11

Start with **[docs/guides/windows-11.md](docs/guides/windows-11.md)**. It covers installing from
the disc, removing the disc check, configuring the DirectDraw wrapper for a borderless window at
your desktop resolution, and the optional widescreen and control remapping.

Most of it is automated. One command removes the disc check, installs the DirectDraw wrapper and
the `JimmyHook` proxy, and writes the configuration and launcher:

```
powershell -ExecutionPolicy Bypass -File src\native\JimmyHook\build.ps1 -Configuration Release

JimmyPCTool fix "C:\Games\Jimmy Neutron" ^
    --ddrawcompat DDrawCompat-v0.7.1.zip ^
    --jimmyhook src\native\JimmyHook\bin\Release\dinput8.dll
```

Add `--dry-run` to see what it would do first; `--restore` puts everything back.

## Layout

| Path | What it holds |
|---|---|
| `src/JimmyPCTool/` | The .NET app: format readers (`Core/`), CLI verbs (`CLI/`), install fixes (`Core/Install/`), GUI (`App/`) |
| `src/native/JimmyHook/` | The 32-bit proxy `dinput8.dll`: control remapping, widescreen, Alt-Tab survival |
| `docs/formats/` | File-format specifications |
| `docs/re/` | Executable behaviour: the disc check, display and windowing, input |
| `docs/guides/` | The Windows 11 guide |
| `tools/` | Python probes and the headless Ghidra pipeline used to derive the above |
| `tests/` | xUnit tests. Corpus-dependent ones skip when the game is absent, so a bare clone runs green |

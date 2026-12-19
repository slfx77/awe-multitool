# Building from source

Requires the .NET 10 SDK that `global.json` selects and, for the `JimmyHook` proxy DLL, the Visual Studio C++ build tools. Clone with submodules (`git clone --recursive`): Multitool.Shared is a public submodule.

```
dotnet build
dotnet run --project src/AweMultitool -- --help
```

On Windows, running the executable with no command opens the GUI; any command keeps it on the command line. The portable `net10.0` target runs the command line on other operating systems. See [the modernization milestone](modernization.md) for build instructions, validation and scope.

## Project layout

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

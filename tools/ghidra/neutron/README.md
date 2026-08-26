# Jimmy Neutron Ghidra workflow

Headless Ghidra creates the analyzed project; the interactive UI does the renaming, datatype
recovery and subsystem mapping. Modelled on the same-era pipeline at
`OTWINRe/tools/ghidra/otwin32/`.

The import harness is now the generalised [`../run_import.ps1`](../run_import.ps1), which takes
`-Project`, `-Build` and `-Target`; the `run_import.ps1` beside this file is a thin wrapper that
calls it with the three Jimmy binaries. `sync_scripts.ps1` lives at [`../sync_scripts.ps1`](../sync_scripts.ps1)
and copies every `scripts/*.java` under `tools/ghidra/` onto Ghidra's search path.

## Targets

Three binaries, all Win32 PE, all built against Visual C++ 6, all imported into one project so
cross-binary questions can be asked in a single session:

| Binary | Role |
|---|---|
| `Neutron.exe` | The game. 194 of its imports come from `OMT2.dll`; only 4 come from USER32 |
| `NeutronSW.exe` | Software-renderer build. Same size, same layout, addresses offset by `0xC0` in the region of interest |
| `OMT2.dll` | Open Media Toolkit 2 — the engine. Windowing, DirectDraw/Direct3D, the message pump and the input path all live here |

Anything about display or input needs the DLL. `Neutron.exe` alone will not answer those questions,
because the game barely touches Win32 directly.

## First pass

```powershell
powershell -ExecutionPolicy Bypass -File tools\ghidra\neutron\run_import.ps1
```

or, equivalently, straight through the generalised script:

```powershell
powershell -ExecutionPolicy Bypass -File tools\ghidra\run_import.ps1 `
    -Project Neutron -Build "Jimmy Neutron Boy Genius (2001-10-1, PC - Final)" `
    -Target Neutron.exe, NeutronSW.exe, OMT2.dll
```

Ghidra 12.0.2 is expected at `C:\tools\ghidra_12.0.2_PUBLIC`; set `GHIDRA_HOME` to override.
The wrapper's `-ExeOnly` / `-DllOnly` narrow the import.

Pass **`-Pristine`** to import `Sample/Backups/*.orig` instead of the installed copies. The installed
`Neutron.exe` and `NeutronSW.exe` carry the disc-check patch, so their routine at `0x0045E860` /
`0x0045E920` decompiles to `return 1;` — correct for the running game, useless for analysis. See
[`docs/re/cd-check.md`](../../../docs/re/cd-check.md).

Everything generated lands in `tools/ghidra/neutron/output/`, which is **not tracked**: a Ghidra
project embeds a copy of the analyzed program, and these binaries are copyrighted. `.gitignore`
excludes `output/`, plus `*.gpr` / `*.rep/` anywhere in the tree as a backstop.

The script shells out through `cmd.exe /c call` rather than invoking `analyzeHeadless.bat` directly:
started straight from PowerShell the batch file does not set up its own environment correctly. Keep
that indirection.

## Post-scripts

`scripts/` holds the headless post-scripts. Ghidra only finds scripts on its own search path, so
they have to be copied into `%USERPROFILE%\ghidra_scripts` (which is on that path by default) before
a headless run that uses them. `run_import.ps1` calls [`../sync_scripts.ps1`](../sync_scripts.ps1)
for this; run that helper by hand after editing a script:

```powershell
powershell -ExecutionPolicy Bypass -File tools\ghidra\sync_scripts.ps1
```

Then run one against an already-imported program with `-process` and `-noanalysis`:

```powershell
& "$env:GHIDRA_HOME\support\analyzeHeadless.bat" `
    tools\ghidra\neutron\output\ghidra_project Neutron `
    -process Neutron.exe -noanalysis `
    -postScript JimmyDecomp.java out.txt 45e860 46a4a0
```

| Script | Arguments | Output |
|---|---|---|
| `JimmyProbe.java` | `<outFile>` | FourCC immediates, `.ase` string references, RTTI type names and pointer tables, each tagged with the containing function. The wide first look at a fresh program |
| `JimmyProbe2.java` | `<outFile>` | Every defined string with the functions that reference it, plus per-function fourCC immediates and vftable writes. This is what makes the entity class registry readable |
| `JimmyDecomp.java` | `<outFile> <hexAddr>…` | Decompiled C for each named entry point. Addresses are bare hex, no `0x`. The workhorse once a specific routine is in question |

`ghidra_scripts/` is gitignored, so a synced copy in the repo cannot be committed by accident.

## Where to start interactively

The engine boundary is the useful frame. In `OMT2.dll`:

- message pump: `OMediaEventManager::spend_time` at `0x100F0DF0` — `PeekMessageA`, `GetMessageA`,
  the virtual `filter_event` at `0x100F0E3B`, then `TranslateMessage` / `DispatchMessageA`
- windowing: `RegisterClassA` / `CreateWindowExA` at `0x100F3AC9` / `0x100F3B0F` (the
  `"OMT SingleWindow"` class), and the two sibling sites at `0x100F7A19` / `0x100F7A5A`
- display: `DirectDrawCreateEx`, `DirectDrawEnumerateA` — the only two DDRAW imports
- input: the two `GetAsyncKeyState` sites at `0x100F3F12` and `0x100F5337`

In `Neutron.exe`:

- `main` at `0x0046A4A0` — the single-instance `FindWindowA("OMT SingleWindow")` gate and the disc
  gate at `0x0046A587`
- `InitDisplay` at `0x004762B0` — logs its own name, then constructs the OMT window
- the `OMediaApplication::listen_to_message` override ending at `0x0046A2B8`, and the keystate
  setters at `0x0046A360`–`0x0046A3F7`

The findings from those addresses are written up in [`docs/re/`](../../../docs/re/).

## Output layout

- `output/ghidra_project/` — Ghidra project files (never committed)
- `output/import_*.log` — import and analysis log per binary

# AWE Multitool - AI Assistant Instructions

.NET 10 tool for the AWE-engine PC titles (Jimmy Neutron, the SpongeBob games, Scooby-Doo 2, the
SpongeBob Movie). The repo folder and git remote still say `JimmyPCTool` (renamed 2026-08-24).
`README.md` is the overview; `docs/formats/`, `docs/re/` and `docs/guides/` hold the specifications.
This file records only what an assistant needs that the README does not say.

## Sample corpus (private, git-ignored)

`Sample/` is ignored and never committed. Original media lives in the shared sibling
`../Media/<build>/` (since 2026-09-13); extracted builds stay in `Sample/Builds/`.
`mediaPeers` identifies the other projects sharing Media. `claimed` reserves `Media/New`
for intake, `Media/Reference` for supporting material, and `Media/Preservation` for
packages outside the active build corpus. Layout:

```
Sample/
├── Builds/      # 9 unpacked installs, one per disc: `Game Name (yyyy-M-d, PC - Final)/` (8.8 GB)
│   └── …/DATA1/     # the disc's InstallShield cabinet expanded in place (Neutron.exe and friends)
├── Backups/     # pristine `*.orig` copies of patched executables (not media; stays as it is)
├── Catalog/     # CorpusTool output: catalog.json/.md + builds/<name>.json (written by the first generate)
└── omt-sdk/, omt-utilities.zip   # reference material, not corpus
```

**The corpus is defined by `../CorpusTool/profiles/AweMultitool.json` (private, git-ignored) and built by CorpusTool**, a sibling
repo at `..\CorpusTool` shared with NeversoftMultitool and Xbox360MemoryCarver (BethesdaMultitool).
There is no generator in this repo and never was: the nine builds were made by hand with
`AweMultitool archive` before 2026-09-08, and the config reproduces them. Build the exe there with
`pwsh -NoProfile -File tools/scripts/build.ps1` and `dotnet publish src/CorpusTool/CorpusTool.csproj -c Release --no-build -o bin`.

```bash
../CorpusTool/bin/CorpusTool.exe verify   --config ../CorpusTool/profiles/AweMultitool.json   # read-only: config, unclaimed dirs, CHD SHA1s
../CorpusTool/bin/CorpusTool.exe plan     --config ../CorpusTool/profiles/AweMultitool.json   # what generate would do (read-only)
../CorpusTool/bin/CorpusTool.exe generate --config ../CorpusTool/profiles/AweMultitool.json [--build <substr>] [--repopulate]
../CorpusTool/bin/CorpusTool.exe measure  --config ../CorpusTool/profiles/AweMultitool.json [--update-config]   # disc descriptor dates, UTC
```

- Each build declares its disc (`sources[].kind` `mediaFile` or `mediaSet`, looked up under
  `search.media` = `%USERPROFILE%/Downloads/Games` and `D:/PC`), a `media` entry (`iso9660` or
  `cueBin`, `store: chd`, `expectedSha1` once stored) and the cabinet to expand. Extractors:
  `aweArchive` = this repo's `AweMultitool archive {input} -o {output}` (the only InstallShield 7
  reader among the three repos); `bethesdaCli` = the BethesdaMultitool CLI's `archive extract`,
  cross-repo, for the raw 2352-byte `.bin`+`.cue` discs; `sevenZip` for plain ISOs. `extractTo: "DATA1"`
  keeps `tests/AweMultitool.Tests/Helpers/TestPaths.cs`, `tools/ghidra/**/run_import.ps1` and
  `tools/reverse-engineering/extract-gam-classes.py` untouched.
- **Dates are the disc's own, in UTC** (user ruling 2026-09-09): six from the ISO 9660 primary volume
  descriptor (`volumeDescriptor`), three re-presses from the `DATA1.CAB` directory record
  (`directoryRecord` — Nighty Nightmare's disc says 2007-05-08 but its cabinet is 2006-07-13, which is
  the build). Never a release date. `measure --update-config` re-reads them off the stored CHDs.
- Rules the tool enforces: media is declared per file, never sniffed by extension (`LAYOUT.BIN` is not
  a disc); an optical original becomes CHD only after `chdman verify` passes and the SHA1 is pinned;
  an existing `.chd` is never overwritten; nothing under `Sample/Builds` is deleted except
  `--repopulate` of a build whose sources all resolve; `verify` and `plan` write nothing.
- Tests resolve fixtures through `TestPaths.cs` (its `KnownBuilds` table) and skip when the corpus is
  absent, so a bare clone runs green. ⚠⚠ `TestPaths.cs` and `corpus.json` DEFINE the build names —
  exclude both from any repo-wide path sweep.

### State on 2026-09-09 (what the next `generate` will do)

`verify` = 9 builds, 0 problems, **4 renames pending**: the UTC ruling moves four PVD dates by a day
(Jimmy Neutron 2001-10-1 → 10-2, Employee of the Month 2002-9-3 → 9-4, Battle for Bikini Bottom
2003-9-16 → 9-17, Scooby-Doo 2 2004-2-23 → 2-24). `generate` applies them (Builds/, Media/, manifest)
through `previousNames`; `TestPaths.cs` and `docs/formats/awe-engine-family.md` still carry the old
names and must change in the same step. After that: import the originals into `../Media` as CHD
(2 bin+cue on `D:\PC`, 7 iso in `Downloads\Games`, about 4.8 GB); rebuild *Jimmy Neutron* pristine
from `J_NeutronPC.bin` (its `DATA1/Neutron.exe` must SHA-256-match `Backups/Neutron.exe.orig`) and
move the playable patched install to `Sample/Playable/`.
⚠ `Downloads\Games\SpongeBob SquarePants - Nighty Nightmare (USA).zip` is an installed-tree dump,
not media — excluded in the config; `JNvsJN.iso` duplicates the long-named ISO.

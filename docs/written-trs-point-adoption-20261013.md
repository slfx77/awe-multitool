# Written TRS point evidence adoption

AWE advances its exact Shared pin from
`da83f2583700f082e2bc29583fec741c03979aca` to
`c5e1f03797dfad08271d2d121a4618f0b915174b`. Application runtime, tests,
dependency declarations and lock files are unchanged. The preceding adoption
history remains in [shared-adoption-20261013.md](shared-adoption-20261013.md).

Shared retains actual stored written quaternion, translation and scale operands
alongside a single destination factor. Its projected point comparison can retain
quaternion dependence before boxing matrix coefficients, including the existing
matrix/scale construction losses and world rounding. Missing, unsupported or
multi-factor evidence retains the prior proof. The static source-no-track rest
path remains unenriched. No source/written time correlation, tolerance change,
work-limit relaxation or exporter-policy change is introduced. The existing
128 MiB hierarchy allowance remains; its per-written-node reservation increases
from 1,024 to 1,536 bytes for retained evidence.

## Qualification

The build-time application commit is
`908407a0878a70be0c1ded4349e8a6e5fad702fa` with the exact successor submodule.
Both builds used the maintained `tools/scripts/build.ps1` coordinator with
Release, `AnalyzerProfile Full`, `-Isolated`, `-MaxNodes 1` and
`RestoreLockedMode=true`.

| Check | Result |
| --- | --- |
| Portable test/application build, `net10.0` | 550 warnings, zero errors; 3:05.01 |
| Same eight affected model/export cases as the preceding adoption | Eight passed, zero failures or skips |
| Windows application build, `net10.0-windows10.0.26100.0` | 254 warnings, zero errors; 3:04.87 |

The cases cover native exact transforms and seek replay, multiple rig placements,
certified native export, ordinary timeline export/readback and preservation of
existing output on partial native selection. Warning identities match the prior
adoption after ignoring source coordinates: 364 distinct portable and 180
Windows warnings, with no introduced identity and no diagnostic in the eight
changed Shared runtime files. Existing diagnostic and dependency-advisory debt
remains; these are not warning-free builds.

The source and lock checks passed before and between phases. Portable DLL/PDB
hashes were captured after the focused tests and remained unchanged after the
Windows build. No GUI or full animation conversion was run.

The canonical Shared ignored directory
`TestOutput/awe-written-trs-point-adoption-20261013/` retains `source.json`,
`qualify.ps1`, build logs, the actual `tests.json` CTRF report, `payloads.json`,
phase exits and `complete.json`. The portable log is retained for reduced-probe
payload correspondence. Canonical implementation qualification is recorded in
`docs/validation/written-trs-point-evidence-20261013.json`.

## Remaining boundary

The original reduced Reporter window has not yet been rerun on this adopted
payload. Its preceding bound was `0.0005242160845453473` against `0.0005`;
that historical decline is not a result for this successor. Root-owned reduced
qualification is the next step. Native interaction, full animated fidelity,
platform and release acceptance remain open.

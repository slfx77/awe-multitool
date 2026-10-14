# Two-factor written point evidence adoption

AWE advances its exact Shared pin from
`c5e1f03797dfad08271d2d121a4618f0b915174b` to
`ba1944809b0c989d2366c680bd1f48ac44eca81c`. Application runtime, tests,
dependency declarations and lock files are unchanged. Earlier qualification
remains in [written-trs-point-adoption-20261013.md](written-trs-point-adoption-20261013.md).

Shared now retains the two actual immutable written factors in the optional
projected point proof when both have stored TRS evidence. Two complete candidates
preserve factor order and both translations, including each factor's stored
construction error; existing factor/world execution rounding remains charged.
No shared time correlation or intermediate Float32 point store is assumed.
Single-factor arithmetic is unchanged. Missing evidence, more than two factors,
nonfinite or disjoint candidates retain the existing bound. Queries use constant
stack scratch without managed allocation; retained references fit the existing
1,536-byte written-node allowance. Tolerances and work limits are unchanged.

## Qualification

The build-time application commit is
`ec686b7d4088890ef4093bcadf88c104107f36f5` with the exact successor submodule.
Both builds used the maintained `tools/scripts/build.ps1` coordinator with
Release, `AnalyzerProfile Full`, `-Isolated`, `-MaxNodes 1` and
`RestoreLockedMode=true`.

| Check | Result |
| --- | --- |
| Portable test/application build, `net10.0` | 550 warnings, zero errors; 3:05.92 |
| Same eight affected model/export cases | Eight passed, zero failures or skips; 1:22.23 |
| Windows application build, `net10.0-windows10.0.26100.0` | 254 warnings, zero errors; 3:22.00 |

The cases cover native exact transforms and seek replay, multiple rig placements,
certified native export, ordinary timeline export/readback and preservation of
existing output on partial native selection. Warning identities match the prior
adoption after ignoring source coordinates: 364 distinct portable and 180
Windows warnings, with no introduced identity or diagnostic in the three changed
Shared runtime files. Existing diagnostic and dependency-advisory debt remains.

Source and lock guards passed between phases. Portable DLL/PDB hashes captured
after the tests remained unchanged after Windows qualification. The first runner
stopped after the successful portable build on an empty warning-record array;
its failure and original script are preserved. A corrected continuation reused
that successful build and completed tests and Windows; no portable rebuild or
runtime change was needed.

Canonical Shared's ignored directory
`TestOutput/awe-two-factor-point-adoption-20261013/` retains source hashes,
original and continuation runners, phase logs, warning comparisons, the actual
CTRF test report, portable payload hashes and `qualification.json`. The raw
portable build log supplies the later reduced-probe payload correspondence.
Shared's implementation and 75 Core / 48 Media case qualification are recorded
in `docs/validation/written-two-factor-point-evidence-20261013.json`.

## Measurement boundary

The original reduced Reporter window is scheduled after this committed pin. Its
preceding bound was `0.0005242160845453473` against `0.0005`; that historical
result does not qualify this successor. No GUI or full animation conversion was
run. This adoption does not establish complete animated fidelity, native
interaction, platform or release acceptance.

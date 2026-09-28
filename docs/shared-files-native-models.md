# Shared native GLB previews in Files

Runtime checkpoint: `f168087` (implementation `5627cc4`). Exact Shared submodule:
`d2596c5d3ef0ec37dd6a689b326befe1ed9b3d73`. Shared runtime is unchanged.

Files now recognizes self-contained GLB bytes and uses the existing bounded
Shared importer and native scene controls. Original source/occurrence identity,
click inspection, camera controls, source properties and native retirement are
retained. Known oversized GLBs are rejected before materialization; original
Contents/export remain independent. Metadata is bounded only for native models.

Portable Release and 53/53 focused preview cases pass at `5627cc4`, including
15 model cases covering duplicate compressed/uncompressed cabinet records,
geometry, immutable result ownership, malformed input, unsupported DDS
interpretation, byte limits and cancellation. There are 14 unchanged-file warnings.
The subsequent change affects only GUI layout, catalog selection and footer text.
Final Windows Release at `f168087` has zero warnings/errors.

Actual GUI checks confirm loose and archived GLB rendering, rasterized triangle
inspection with distinct same-name occurrence identities, readable source-node
labels, independent export checks, Preview/Contents switching, and clearing then
reopening a model after source refresh. The initial GUI's cramped viewport and
untranslated source labels are recorded and repaired. Current PID62504 remains
open on the second archived model, with zero export checks after refresh.

Receipts in canonical Shared:
`TestOutput/archive-waveform-20260914/ArchiveModelAweBuild01`,
`ArchiveModelAweTests01`, `ArchiveModelAweGui01`, `ArchiveModelAweGui02`.
Launch receipts hash the actual seven-assembly payload; interaction records
separate both tested runtime checkpoints.

Still open: ASE/OMT companion-aware Files previews, model thumbnails, animated
GLB/language/decode-replacement GUI evidence, private-game parity, wider native
fidelity and release/platform gates. Existing Models source-node details also
need their Shared catalog selected; this increment fixes Files only. Full AWE
migration and the six-milestone/TB1–TB6 program remain incomplete.

# Shared native model previews in Files

Initial compact-presentation checkpoint: **0864de2**, exact Shared pin **db89d21**.
The warning InfoBar keeps its summary and count visible while a native **Details**
flyout exposes all selectable, scrollable diagnostic text. Leaving the pane,
replacing/canceling the source or disposing the control dismisses the flyout;
language changes update its retained controls without scene work.

Files properties now use a native Expander with separate session-only choices:
Assets starts collapsed, Data starts expanded, and explicit **Open source** opens
the relevant properties. Collapse does not replace the source, selection, camera
or playback owners. Restarting restores the defaults.

`CompactSceneAweGui01` Windows Release passes with 23 existing warnings and no
errors. The actual GUI exposed centered Data properties and clipped flyout text.
The follow-up stretches the Expander and adopts Shared **47aac1f**, which lets the
root-bounded warning content determine its presenter's width. Final build and GUI
validation remain pending. Earlier results describe their original checkpoints.

## OMT integration checkpoint

Runtime checkpoint: **1511ba7**; exact Shared pin **d2596c5**.
Files now prepares OMT shape occurrences with their container-local material and
canvas companions through the existing Models appearance builder. The portable
`archive.prepare-model-preview` operation borrows the original source and returns
owned Shared geometry/images. Duplicate IDs retain exact directory identity;
ambiguous companions fail explicitly. No container copy or second renderer.

Locked portable Release passes with 14 unchanged-file warnings; all 56 focused
cases pass. Windows Release passes with zero warnings/errors. Actual Files OMT
rendering, separate same-name picks, localized source properties and independent
export checks pass. PID29616 remains open on the second shape, with the first
checked for export. Existing OMT warnings still consume too much viewport space;
responsive layout remains open. The separate Models source-detail catalog fix
compiled but was not exercised in this Files interaction.

Receipts in canonical Shared: `TestOutput/archive-waveform-20260914/`
`ArchiveOmtModelAweBuild01`, `ArchiveOmtModelAweTests01/02` and
`ArchiveOmtModelAweGui01`. The first test invocation rejected an invalid wildcard
filter before execution; the corrected explicit class selection passed.

## Earlier GLB checkpoint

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
untranslated source labels are recorded and repaired. That checkpoint's PID62504
closed normally before the OMT build above.

Receipts in canonical Shared:
`TestOutput/archive-waveform-20260914/ArchiveModelAweBuild01`,
`ArchiveModelAweTests01`, `ArchiveModelAweGui01`, `ArchiveModelAweGui02`.
Launch receipts hash the actual seven-assembly payload; interaction records
separate both tested runtime checkpoints.

Still open: ASE/Granny companion-aware Files previews, model thumbnails, animated
GLB/language/decode-replacement GUI evidence, private-game parity, wider native
fidelity and release/platform gates. Models source-node catalog selection is
repaired at the current checkpoint above. Full AWE
migration and the six-milestone/TB1–TB6 program remain incomplete.

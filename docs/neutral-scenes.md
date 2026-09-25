# Shared prepared-model conversion

AWE consumes Shared through its pinned `shared/Multitool.Shared` project references.
Original-source conversion is documented in [ASE](ase-shared-model-workflow.md)
and [OMT](omt-shared-model-workflow.md); this document covers the prepared-model
compatibility path used by existing previews and exports.

Runtime **7cc86d0** (implementation **492dcc2**) retires the remaining
application-owned rigid GLB graph writer. `GltfModelExporter` retains application
preparation, compatibility validation and aliases, then delegates every successful
graph to Shared. SceneBuilder traversal, mesh/material construction and morph
channel construction are removed. The earlier skinned-writer removal remains.

The existing `AweRigidExportProjection` now has an explicit legacy policy for
custom rigid callers: raw matrices compose in first-visit order, inherited sky
follows the accepted parent, standard skeletal clips and skin rows stay ignored
when no skins exist, and unused malformed data stays inert. Only emitted world
matrices undergo the established construction/schema checks. Empty drawable
geometry returns before metadata/clock validation. Projection provenance retains
original identities, ignored fields and exact float bits where needed.

Existing material/presentation mapping preserves spherical and opaque fallbacks
for unknown custom enums, ignored non-mask cutoffs and raw malformed flipbook tags,
with explicit metadata. Valid effects retain typed presentation. Legacy rigid
morphs keep first-nonempty name-clock lookup; already admitted source/native routes
keep indexed clocks and strict capability admission. No new writer or player was
introduced and Shared remains pinned to **2acb03a**.

Portable Release and **386 tests** pass at **492dcc2**, with three explicit corpus
sweeps excluded. **7cc86d0** removes a redundant null assertion and documents the
narrow S1244 exception for exact authored timestamp identity. Final portable and
Windows GUI Release pass with 25/13 existing warnings, zero errors and no new
changed-file diagnostics. The affected **21/21** final run includes all **254 ASE
files**, **73,447 triangles** and **171 animated files**; counts overlap the first
run. Corpus geometry, targets and animation weights now compare directly against
source data and analytic interpolation, replacing a live Generic-copy comparison
that would otherwise invoke Shared twice. No private assets were copied. The two
other broad corpus sweeps remain unrun. Native interaction, rendered/engine parity,
other platforms and full application/release acceptance remain outstanding.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/RigidRetirement*`.

Runtime **dde84de** (implementation **3e42c73**) removes the application-owned
skinned graph writer. Shared now constructs the skin attributes, skeletal channels
and matrix accessors for these exports, including custom Generic skinned inputs.
Existing adapter helpers retain the historical first-visit hierarchy, four-slot
browser weights, missing-joint omission, invalid-skin rigid attachments, paired
standard keys and emitted-key duration. Inherited sky follows accepted parent
edges. Native/default source admission and generated-file full influences remain
unchanged. Matrix validation preserves the established ArgumentException and
SharpGLTF DataException boundaries without rebuilding a compatibility graph.

`aweSkinnedHierarchyProjection` records original roots/scenes/children, omitted
nodes, binding decisions, ignored skeleton roots and decomposed targets. Source
objects and arrays remain unmodified. Empty drawable geometry retains its prior
no-file ordering before animation validation. Matrix metadata aliases continue to
serve existing readers through the Shared writer.

Portable and Windows GUI Release builds and **333/333** focused cases pass at
**dde84de** / Shared **2acb03a**, with 25 portable / 13 Windows existing warnings,
zero errors/skips and no changed-file diagnostics. The first implementation run
at **3e42c73** passed 330/333; the final correction restores inherited sky and two
matrix-error cases without weakening their tests. Receipts are in canonical Shared
`TestOutput/archive-waveform-20260914/SkinnedRetirementAwtBuild02`,
`SkinnedRetirementAwtTests02` and `SkinnedRetirementWindowsBuild01`.

The independent comparisons use **67 synthetic frozen GLBs totaling 183,332 bytes**,
captured from **66e7c47** before removing the old writer (**261/261** capture cases
passed). The [fixture manifest](../tests/AweMultitool.Tests/Fixtures/LegacyGltf/manifest.json)
records the exact exporter blob and per-file hashes. Capture setup failures remain
in the earlier receipts; the successful run is `SkinnedRetirementBaselineTests04`.
The permanent helper only reads references: no capture mode or test exporter
remains. Checks compare actual exported geometry, weights, material behavior,
animation keys and sampled deformation. These are synthetic compatibility checks;
GUI interaction, native rendering and engine/private-corpus parity remain open.

Runtime **87f4778** (implementation **a45a05f**) routes irregular morph clocks,
missing prepared material references and originally empty producer documents
through Shared. `aweMorphTimingFallback` records the existing first-nonempty
ordinal-name clock lookup, document fallback and missing-pose 30 Hz policy.
This policy applies only to newly migrated fallback routes; already admitted
meshes retain their independent indexed clocks. Clock providers removed by
geometry recovery remain available. Descending keys sort by time, coincident
keys retain the last authored pose, and duration follows the last emitted key.
Surplus timestamps remain in provenance, with nonfinite values stored as exact
uppercase Float32 bit patterns rather than emitted playback keys.

`aweMaterialFallback` records prepared mesh/primitive indices, original material
references and the historical unlit white double-sided surface. Geometry recovery
retains its separate original-index mapping. Source objects, morph buffers and
source/native admission remain unchanged; originally empty models return the
existing no-file result. No new shared writer or rendering backend is introduced.

Portable Release and **144/144** focused cases pass at **a45a05f**. Its two new
analyzer findings are corrected in **87f4778**; portable/Windows GUI Release and
the affected **44/44** cases pass at that source, with 25/13 existing warnings,
zero errors and no changed-file diagnostics. Counts overlap. Tests compare actual
old/new GLB clocks, sampled deformation and material appearance, including removed
clock providers, unknown references, ignored nonfinite timestamps, cancellation
and immutable source input. Shared pin remains **2acb03a**. Receipts: canonical
Shared `TestOutput/archive-waveform-20260914/MorphFallback*`. No GUI interaction,
native-rendered or engine/private-corpus fidelity is claimed by these checks.

Runtime **731276f** also sends prepared Granny models carrying native-preview
limitations through the Shared writer. The opt-in export mode keeps every
already-prepared channel; unsupported producer channels remain absent. It does
not clear the source's limitations or broaden native/default source admission.
`extras.aweExportLimitations` version 1 declares `legacy-prepared-channels`,
`nativeFidelity: false`, and the exact ordered diagnostic strings, including
duplicates. Existing unrelated metadata survives; collisions fail before output.
Browser and CLI exports retain the old component/clip ordering and emitted-key
duration. Generated files retain complete prepared skin influences.

Portable and Windows GUI Release builds and **69/69** focused tests pass at
**731276f** / Shared **2acb03a**, with no skips or new diagnostics (25 portable /
13 Windows warnings, zero errors). The actual-layout Granny 1 degree-2 scale/shear
fixture confirms supported translation/rotation survive, the old emitted-key
clock is retained, unsupported scale/shear is disclosed, and native source
admission still refuses. Other cases compare every deformed vertex between keys,
check matrix channels/full influences, and preserve root-placement failures.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/LimitedExport*`.
No native interaction or engine/private-corpus parity is claimed.

At runtime **776c741**,  `AweExportTextures` removes empty prepared PNG slots before
ASE, OMT and Granny models enter the existing Shared GLB writer. Previously that
condition selected the separate application writer. The derived document keeps
the historical untextured material appearance, preserves valid textures/mips and
remaps their bindings without changing the caller's model or buffers. Material
order, aliases, factors, alpha/cutoff, lighting, sidedness and samplers survive.
The shared writer retains complete skin influences and supported animations.

GLB `extras.aweTextureFallback` version 1 records the explicit
`legacy-empty-png-untextured` policy, original-to-export texture indices, omitted
texture descriptions and changed material bindings. This is a prepared-export
compatibility policy, not a repair for unresolved original-source companions.
Native/source admission remains strict. Nonempty malformed images still fail;
metadata collisions and cancellation do not mutate the original source.

Portable Release and **113/113** focused tests pass at **92c937e**, including
independent legacy-output material comparisons, valid PNG/mip retention,
provenance, skin/matrix animation and unresolved-material regressions. Windows
GUI Release also passes at that source. Test-only **8636fa3** calls the malformed
export directly; portable Release and its **15/15** changed-class rerun pass.
These counts overlap. The first build's two omitted fixture names were corrected;
final builds retain **25 portable / 13 Windows warnings**, zero errors and no
new changed-file diagnostics. Shared runtime pin remains **2acb03a**.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/EmptyTexture*`.

Prepared Generic rigid output also uses Shared at the current checkpoint above.
Actual native interaction, broader private-corpus/rendered fidelity, platforms and
release acceptance remain outstanding.

## Historical ASE package checkpoint

The following measurements describe the earlier package-based source and
execution environment, not the current submodule build or full migration status.

AweMultitool adapts eligible ASE documents to the shared indexed scene contracts after its existing native conversion. Shared package version `0.1.0-preview.20260909.10` supplies the graph builder and existing GLB writer. Package versions are exact and committed locks retain the full target matrix.

The adapter preserves scene hierarchy, exact geometry indices, duplicate labels, encoded images, sampling, materials, and supported source metadata. ASE position-delta targets retain explicit per-mesh times and exact-node animation channels. File parsing preserves an absolute file URI; a text-parser basename is not treated as a unique source identity.

Unsupported skin, skeletal, native matrix, and specialized rendering capabilities retain their complete existing paths until corresponding neutral contracts and fidelity gates are implemented. This is one migration increment; it does not complete shared media consolidation. Eligible malformed data is rejected instead of hidden by a fallback.

The shared program document is `Multitool.Shared/docs/neutral-scenes.md`. Windows portable build has zero warnings or errors. All 62 focused tests pass without skips, including 254 real ASE files, 171 animated scenes, and 73,447 triangles. Coincident keys preserve source timing metadata and the native last-authored-pose rule; zero-deformation targets remain represented. The native Windows `3Darrow.ASE` cursor preview passes with 28 triangles, one texture, three frames, and visible animation after pause/resume; its navigation/preview receipt passed 42 checks. Portable discovery compares ASE suffixes explicitly, indexes companions separately per input directory, preserves the admitted absolute source path, and rejects case-only name collisions deterministically. The seven synthetic cases include physical collisions on case-sensitive filesystems and Windows path aliases. The prior immutable Linux run failed eight discovery cases and is retained. The fresh corrected-source Linux run passes all 62 cases without skips, full locked restore, self-contained publish, semantic CLI export and Khronos validation with zero errors/warnings. A separate fresh-cache Core/Media package-only consumer passes 14 checks after correcting its validation harness. The original combined run remains marked failed at that harness step; acceptance uses the explicit composite receipts in the shared document. This increment does not constitute a stable release or full media consolidation.

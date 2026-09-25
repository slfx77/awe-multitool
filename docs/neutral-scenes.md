# Shared prepared-model conversion

AWE consumes Shared through its pinned `shared/Multitool.Shared` project references.
Original-source conversion is documented in [ASE](ase-shared-model-workflow.md)
and [OMT](omt-shared-model-workflow.md); this document covers the prepared-model
compatibility path used by existing previews and exports.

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

Remaining writer retirement includes Generic/custom prepared callers, missing or
irregular morph clocks, invalid material references, originally empty documents,
and compatibility validation failures currently routed through the old writer.
Existing passing Shared routes must keep their indexed identities; recovering a
legacy fallback must not restore mesh-name ambiguity to already migrated output.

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

Generic and other unsupported compatibility paths still retain the application
writer. Full retirement, actual native interaction, private-corpus/rendered
fidelity, broader platforms and release acceptance remain outstanding.

## Historical ASE package checkpoint

The following measurements describe the earlier package-based source and
execution environment, not the current submodule build or full migration status.

AweMultitool adapts eligible ASE documents to the shared indexed scene contracts after its existing native conversion. Shared package version `0.1.0-preview.20260909.10` supplies the graph builder and existing GLB writer. Package versions are exact and committed locks retain the full target matrix.

The adapter preserves scene hierarchy, exact geometry indices, duplicate labels, encoded images, sampling, materials, and supported source metadata. ASE position-delta targets retain explicit per-mesh times and exact-node animation channels. File parsing preserves an absolute file URI; a text-parser basename is not treated as a unique source identity.

Unsupported skin, skeletal, native matrix, and specialized rendering capabilities retain their complete existing paths until corresponding neutral contracts and fidelity gates are implemented. This is one migration increment; it does not complete shared media consolidation. Eligible malformed data is rejected instead of hidden by a fallback.

The shared program document is `Multitool.Shared/docs/neutral-scenes.md`. Windows portable build has zero warnings or errors. All 62 focused tests pass without skips, including 254 real ASE files, 171 animated scenes, and 73,447 triangles. Coincident keys preserve source timing metadata and the native last-authored-pose rule; zero-deformation targets remain represented. The native Windows `3Darrow.ASE` cursor preview passes with 28 triangles, one texture, three frames, and visible animation after pause/resume; its navigation/preview receipt passed 42 checks. Portable discovery compares ASE suffixes explicitly, indexes companions separately per input directory, preserves the admitted absolute source path, and rejects case-only name collisions deterministically. The seven synthetic cases include physical collisions on case-sensitive filesystems and Windows path aliases. The prior immutable Linux run failed eight discovery cases and is retained. The fresh corrected-source Linux run passes all 62 cases without skips, full locked restore, self-contained publish, semantic CLI export and Khronos validation with zero errors/warnings. A separate fresh-cache Core/Media package-only consumer passes 14 checks after correcting its validation harness. The original combined run remains marked failed at that harness step; acceptance uses the explicit composite receipts in the shared document. This increment does not constitute a stable release or full media consolidation.

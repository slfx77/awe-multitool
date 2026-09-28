# Compressed DDS in native model preparation

AWE's existing GLB Models and model-thumbnail entry points already invoke Shared's
scene importer. The new pin admits embedded BC1–BC5 UNORM and typed BC7 textures,
normalizing all authored mip levels through the shared decoders. No additional
application decoder, timer, source owner or fallback policy is introduced.

The selected DDS image keeps its identity independently of its PNG fallback, and
native admission retains the authored sampler and mip chain. Canonical RGBA8 and
ordinary PNG/JPEG behavior remain. Unsupported DDS semantics keep the existing
explicit native rejection rather than silently selecting another texture.

Portable application checks enter ModelPreviewBuilder through actual files and
thumbnail requests, inspect exact authored mip pixels and native admission, then
replace the source and invoke the registered export operation. AWE's prepared
original GLB remains the export source, retaining all original compressed bytes.
These checks do not claim rendered GPU output or actual window interaction.

AWE source **c291db0** pins exact Shared
`0a5dd2df76e24785d57a9be0c0247df243d5bca8`. Locked portable Release and all
**54/54** selected consumer cases pass, no skips; 36 existing warnings remain,
none in changed files. Receipts `DdsSceneAweBuild01` and `DdsSceneAweTests01` are
under canonical Shared's `TestOutput/archive-waveform-20260914/`. Shared's own
Release and 72 focused import/DDS cases pass at that pin.

The owner subsequently authorized normal closure of the old AWE instance. AWE
`45bd444` / the same Shared pin passes locked Windows Release with zero warnings
and errors and starts from the normal output. Actual Textures mip selection,
GIF/APNG frame choices, keyboard frame selection and live localization retaining
the chosen frame pass. Meshes renders a synthetic compressed BC7 quad through
the native viewer; the distinct green PNG fallback is not substituted. Clicking
the quad highlights it and reports a rasterized triangle hit with source identity.

AWE `0f00a94` also repairs two findings from that interaction: blank Preview /
Contents captions and missing `.apng` thumbnail scheduling. Tested source
`97b1554` passes portable Release, 31/31 focused thumbnail/frame cases and locked
Windows Release with zero warnings/errors. The final GUI starts and its unopened
and opened content-view selector displays the expected captions. It is left
running for owner review. Shared runtime and pin are unchanged.

Canonical Shared's `docs/awt-image-native-gui-20260928.md` records exact scope and
receipts (`DdsSceneAweGui01`, `ArchiveGuiFixAweBuild03/Tests03/Gui01`). The final
APNG gallery tile was not repeated after restart; actual produced pixels pass the
consumer test. Private compressed-DDS models, broader material parity and platform
validation remain open; these checks do not complete the full migration/release.

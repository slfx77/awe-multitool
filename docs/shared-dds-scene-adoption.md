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

Windows output remains locked by running AWE PID 40592. No redundant failed build,
forced closure, alternate payload or desktop interaction was used. Fresh Windows
payload, actual GPU/window checks, private compressed-DDS model fixtures and
Linux/macOS validation remain open. These portable results do not establish those
gates or finish the full AWE migration/release checks.

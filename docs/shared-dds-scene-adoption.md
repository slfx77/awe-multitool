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

Validation and exact checkpoint details are pending execution. Windows output
remains locked by the owner's running AWE instance; no forced closure or alternate
payload is used. The full AWE migration and release gates remain incomplete.

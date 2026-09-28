# Shared BC7 DDS adoption

AWE's DDS adapter now uses Shared for typed BC7_UNORM and BC7_UNORM_SRGB.
Shared owns block decoding, selected-mip reads, cancellation and storage limits;
AWE retains its legacy packed-mask arithmetic, CanvasImage/DdsInfo metadata and
successful stream advancement. No parallel decoder or new preview owner exists.

Actual consumers are ArchivePreviewOperation, LooseImageFile and
TextureThumbnailDecoder, including existing texture PNG preparation. Header probes
read the DX10 extension. A malformed lower chain leaves top pixels available with
the existing mip diagnostic. Original file exports remain unchanged. Existing
CLI names, schemas and defaults are unaffected. Native scene texture admission
is separate; no new GPU support is claimed.

Focused application checks cover header-only metadata, original pixels and bytes,
embedded streams, selected mip advancement, Archive/loose/thumbnail/PNG paths,
top tolerance and explicit rejection of typeless BC7 and BC6 HDR. Execution and
exact pin evidence will be added after validation. GUI build remains blocked by
the running AWE instance's output DLL locks; no forced closure or interaction.

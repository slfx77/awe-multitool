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
top tolerance and explicit rejection of typeless BC7 and BC6 HDR. AWE source `db8983c` (implementation `44a3c10`) pins exact Shared
`7a236d0734e47e464bcf8e8604c721721d4a1862`. Locked portable Release and all
**114/114** selected consumer cases pass with no skips. The build reports 36
existing warnings, none in changed files. Both upstream dependency licenses and
the BC7 notice are present in the built consumer's output. Receipts:
`Bc7AweRestore01`, `Bc7AweBuild01` and `Bc7AweTests01` under canonical Shared's
`TestOutput/archive-waveform-20260914/`.

The earlier Windows build stopped at copy because the still-running AWE PID 40592
locks Shared DLLs. No redundant GUI retry, forced closure or desktop interaction
was performed. A fresh Windows payload and actual previews/mips/export interaction
remain acceptance work; private BC7 game fixtures and Linux/macOS checks are not
claimed. This component does not finish the AWE migration or release gates.

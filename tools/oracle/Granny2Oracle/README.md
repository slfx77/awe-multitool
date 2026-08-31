# Granny2Oracle

A **developer-only** differential oracle that decompresses Granny 2 sections and Encoding=3 texture
mips by driving the game's own `granny2.dll`. The embedded Oodle0/Oodle1 and Granny Bink codecs are
proprietary RAD technology and remain a **black box**: this host only calls the shipped decoders. It
does not reimplement, embed, or redistribute any codec.

## Contract

- **Not part of the shipped tool.** This project is excluded from `AweMultitool.slnx`, has no
  reference from `src/`, and exists only to produce reference bytes while developing the independent
  reader.
- **Bring your own game DLL.** Pass `granny2.dll` from your own game install at run time (or stage it
  under gitignored `tools/vendor/`). Never commit the DLL.
- **Never commit expanded output.** The output is derived game data for preservation/interoperability
  work and should remain under `TestOutput/` or another ignored scratch location.
- All known game DLLs are x86. Build the AnyCPU project normally, then run its DLL with the x86
  .NET host.

## Supported runtimes

The host detects the ABI from its exact stdcall export, not from a filename or an assumed version:

| Runtime family | Section export | Ordinal | Formats | Bink texture path |
|---|---|---:|---|---|
| Granny 2.1.0.5 | `_GrannyDecompressData@28` (7 arguments) | 86 | Oodle0 (`1`) | `GrannyCopyTextureImage` fallback |
| Granny 2.4.0.10 | `_GrannyDecompressData@32` (8 arguments) | 114 | Oodle0/1 (`1`, `2`) | Direct decoder |

Both observed DLLs export `_GrannyGetCompressedBytesPaddingSize@4` (ordinals 160 and 207). The host
queries it for every format, appends that many zero bytes to the compressed buffer, and refuses an
unknown or ambiguous ABI. The eighth 2.4 argument is `FileIsByteReversed`; this tool passes false
because its file mode accepts only the corpus's little-endian Granny 2 magic.

## Build and run

```powershell
dotnet build tools/oracle/Granny2Oracle/Granny2Oracle.csproj

$dotnetX86 = "C:\Program Files (x86)\dotnet\dotnet.exe"
$oracle = "tools/oracle/Granny2Oracle/bin/Debug/net10.0/Granny2Oracle.dll"
$granny = "<game>\DATA1\granny2.dll"

& $dotnetX86 $oracle --dll $granny --padding
& $dotnetX86 $oracle --dll $granny --file input.gr2 --section 0 --output expanded-section-0.bin
& $dotnetX86 $oracle --dll $granny --bink --input mip-pixels.bin `
    --width 256 --height 256 --subformat 5 --output mip-rgba.bin
```

`GRANNY2_DLL` may provide the DLL path. `--padding --format 1` queries one format; with no `--format`,
the command queries every format supported by the detected ABI.

File mode validates the 16-byte little-endian magic, exact declared file size, exact section-table
termination, selected section bounds, compression kind, and monotonic `Stop0/Stop1/Stop2`. It reads
the section record's `first16Bit`, `first8Bit`, and `expandedDataSize` as those three stops. Output is
the exact expanded section byte array plus a SHA-256 printed for differential checks.

## Framed mode

`--framed` keeps one runtime loaded for high-volume corpus gates. Standard input and output are
binary; diagnostics go only to standard error. Every field is little-endian:

```text
request  = u32 format, u32 compressedSize, u32 stop0, u32 stop1, u32 stop2,
           byte compressed[compressedSize]
response = u32 status, u32 expandedSize, byte expanded[expandedSize]
```

`status == 0` means the call completed; `status == 1` means that frame failed validation or dispatch.
The runtime API has no per-call error text, so byte equality and structural validation remain the
actual correctness gates. Frames are limited to 512 MiB per compressed or expanded buffer.

## Granny Bink texture mode

The 2.4.0.10 runtime directly exports the texture ABI needed for a reflected Granny `Texture` whose
`Encoding` is `3`:

```c
void GrannyBinkDecompressTexture(
    int width, int height, uint flags, int sourceSize, void const *source,
    granny_pixel_layout const *destinationLayout, int destinationStride, void *destination);
```

The exact 2.4 x86 stdcall exports are `_GrannyBinkDecompressTexture@32` (observed ordinal 55) and
`_GrannyGetBinkPixelLayout@4` (observed ordinal 198). Granny 2.1.0.5 does not export either one;
`_GrannyBeginBinkTexture@16` is an encoder-builder entry point, while
`_GrannyDecompressIGCTexture@12` is a different texture codec.

The 2.1 fallback is `_GrannyCopyTextureImage@32` (observed ordinal 79; ordinal 101 in 2.4), with the
following eight-argument signature:

```c
bool GrannyCopyTextureImage(
    granny_texture const *texture, int imageIndex, int mipIndex,
    granny_pixel_layout const *destinationLayout,
    int destinationWidth, int destinationHeight, int destinationStride, void *destination);
```

The oracle constructs the minimum tightly sized 32-bit object graph: a 76-byte `granny_texture`,
one 8-byte `granny_texture_image`, and one 12-byte `granny_texture_mip_level`. It fills only checked
metadata, a runtime-owned RGB888/RGBA8888 layout, and pointers to the pinned payload/destination.
The graph and pins remain live for the synchronous call; Granny only borrows them, and the oracle
always frees its graph afterward. The 2.1 and 2.4 paths produce identical bytes on the pinned BFBB
fixture. The 2.1 fallback is deliberately restricted to SubFormat `0` RGB888: all 556 Encoding=3
textures in the 1,039-file BFBB+Scooby corpus have exactly that shape, while a 2.1 runtime cannot
select the newer Bink1 stream used by flag `4`. Newer flags require the direct 2.4 decoder. A
2.4.0.10 DLL can also decode older 2.1-era Encoding=3 payloads. The full old-game differential gate
matched 2.1 fallback output against 2.4 direct output on all 556/556 mips, with zero call failures and
zero byte mismatches.

The fallback obtains its layouts from the exported pointer variables
`GrannyRGB888PixelFormat`/`GrannyRGBA8888PixelFormat` (2.1 ordinals 364/367) and dereferences each
export address once. It validates the resulting 36-byte `granny_pixel_layout` before dispatch.

`--bink` consumes the raw bytes of one reflected mip's `Pixels` array. They are the internal Granny
Bink bitstream, not a `BIKi` container. Pass the parent texture's `Width`, `Height`, and `SubFormat`
for mip zero; for mip `n`, use `max(1, Width >> n)` and `max(1, Height >> n)`. The known SubFormat
bits are alpha (`1`), scaled RGB instead of YUV (`2`), and Bink1 (`4`). Unknown bits are rejected.

The reflected object path is `FileInfo.Textures[]` -> `Texture.Images[]` ->
`Image.MIPLevels[]` -> `MipLevel.Pixels[]`. Read it by member name rather than baking offsets into
production code. In the observed 32-bit schema, `Texture` carries
Width/Height/Encoding/SubFormat at offsets 8/12/16/20 and Images at 60; `Image` carries MIPLevels at
0; `MipLevel` carries Stride at 0 and the Pixels array at 4. The compressed source length is the
Pixels array count. Its stored Stride is zero for compressed mips and is not the destination stride;
the oracle supplies `mipWidth * bytesPerPixel`.

The output contract is always straight RGBA8888, row-major, exactly `width * height * 4` bytes. The
runtime's own `GrannyGetBinkPixelLayout(false)` is RGB888, not RGBA8888, so a stream without the
alpha flag is decoded to three-byte RGB and the oracle appends opaque alpha. This avoids exposing
the runtime's undefined fourth plane for non-alpha streams. Alpha streams are decoded directly with
the runtime's RGBA8888 layout.

`--bink-framed` keeps the 2.4 runtime loaded for corpus tests. Its binary contract is:

```text
request  = u32 width, u32 height, u32 subformat, u32 payloadSize,
           byte payload[payloadSize]
response = u32 status, u32 rgbaSize, byte rgba[rgbaSize]
```

All fields are little-endian. `status == 0` returns the exact RGBA contract; `status == 1` reports a
well-framed request rejected during validation or dispatch. A malformed/truncated byte stream is a
terminal protocol error. The native call is intentionally confined to this developer process: old
proprietary DLL code is not a safe decoder for attacker-controlled input.

Smoke checks against staged, uncommitted game artifacts:

- BFBB `booty01_model.GR2`, 256x256, SubFormat `0`, 13,124-byte payload: both runtime paths agree on
  RGBA SHA-256
  `0b7bafc9b72084288a8b8b77effa38b923974ddcfaf16f53a877a594b364236e`. Its RGB differs from the
  sibling OMT gold-coin image by only 1.21 mean absolute levels (40.23 dB PSNR), as expected for the
  lossy Bink copy.
- LCP `jellyicecream_model.GR2`, 256x256, SubFormat `5`, 18,328-byte payload: RGBA SHA-256
  `ee9579b00905b51197033e46ad14f6ab45d736ec6ead233df84914ce55874c9a` and a populated soft-alpha
  plane.

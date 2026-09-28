# DirectDraw Surface (`.dds`)

Microsoft's texture container, and the one image format in the whole AWE corpus that ImageSharp
cannot read. Five files use it, all in *SpongeBob SquarePants: Nighty Nightmare*.

Implemented in [`Core/Formats/Images/DdsFile.cs`](../../src/AweMultitool/Core/Formats/Images/DdsFile.cs).

## What actually ships

| | |
|---|---|
| Files | 5, all in *Nighty Nightmare* — colored spotlight masks |
| Dimensions | 256 × 220, every one |
| Mip levels | none |
| Pixel-format code | empty in all five, so the layout is described by channel masks |
| Layouts | four at 32 bpp with B, G, R, A masks; one, `LightBlak.dds`, 8 bpp alpha only |

Sizes check out exactly: `128 + 256 × 220 × 4 = 225,408` bytes for the 32-bit files and
`128 + 256 × 220 = 56,448` for the alpha-only one.

The five verified game fixtures are uncompressed. AWE also supports typed DX10
BC7_UNORM (98) and BC7_UNORM_SRGB (99) through Shared's pinned BCnEncoder.Net
2.2.0 adapter. Archive/Files, loose texture previews, thumbnails and PNG export
use this same decoder. sRGB metadata is retained by Shared inspection and stored
sample values are not linearized. Reserved no-mode blocks produce Direct3D's
zero pixels. BC6 HDR, typeless BC7, other compressed layouts, arrays, cube maps
and volumes remain unsupported by this application adapter. BC7 validation uses
independent synthetic blocks; these are not claims of additional shipped assets.

Header-only probes include the 20-byte DX10 extension. Top-level decoding reads
bounded tiles and remains available when lower mip payloads are incomplete;
explicit lower-mip selection requires a valid authored chain. Original exports
still retain the input bytes. Legacy mask scaling and missing channels are
unchanged.

## Layout

```
char[4]   'DDS '
u32       dwSize            = 124
u32       dwFlags
u32       dwHeight
u32       dwWidth
u32       dwPitchOrLinearSize
u32       dwDepth
u32       dwMipMapCount
u32       dwReserved1[11]
                            DDS_PIXELFORMAT, 32 bytes:
u32         dwSize          = 32
u32         dwFlags         0x1 alpha pixels, 0x2 alpha only, 0x4 fourCC, 0x40 RGB
char[4]     dwFourCC
u32         dwRGBBitCount
u32         dwRBitMask, dwGBitMask, dwBBitMask, dwABitMask
u32       dwCaps, dwCaps2, dwCaps3, dwCaps4
u32       dwReserved2
                            legacy pixels start at 128; DX10 extension adds 20 bytes
```

**DDS is little-endian**, unlike every Open Media Toolkit structure in this tool, so nothing in this
reader goes through `BigEndian`.

## Two decisions worth recording

### Channels come out of their masks, not out of a per-layout branch

The shift and the width of each channel are derived from its mask with `TrailingZeroCount` and
`PopCount`, and the value is scaled to eight bits by `value * 255 / maximum`:

```csharp
var shift = BitOperations.TrailingZeroCount(mask);
var width = BitOperations.PopCount(mask);
var value = (raw & mask) >> shift;
var maximum = (1u << width) - 1u;
return (byte)((value * 255u) / maximum);
```

That one path covers both shipped layouts with no byte-swapping branch — a 32-bit surface whose red
sits at bits 16–23 *is* B, G, R, A on disc, and the mask says so — and a 16-bit `R5G6B5` would
decode correctly if one ever appeared, with its 5- and 6-bit channels scaling exactly rather than by
a shift that would never reach 255.

### An alpha-only surface fills RGB with white

`LightBlak.dds` declares coverage and no color. White is the identity for the modulate a
fixed-function pipeline applies, so filling RGB with `0xFF` reproduces what the game draws. A gray
ramp of the alpha would show the mask's shape more legibly in a gallery, but it would bake into the
exported PNG a color the engine never used.

## Row pitch

Packed layouts derive the tight row width from dimensions and bit count. A flagged
pitch is honored when it is at least that width and its complete payload fits the
source; otherwise the existing reader uses tight rows. Row padding is skipped.
For BC7, Shared derives exact 16-byte block rows from dimensions and ignores
unreliable compressed linear-size declarations.

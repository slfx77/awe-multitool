# DirectDraw Surface (`.dds`)

Microsoft's texture container, and the one image format in the whole AWE corpus that ImageSharp
cannot read. Five files use it, all in *SpongeBob SquarePants: Nighty Nightmare*.

Implemented in [`Core/Formats/Images/DdsFile.cs`](../../src/AweMultitool/Core/Formats/Images/DdsFile.cs).

## What actually ships

| | |
|---|---|
| Files | 5, all in *Nighty Nightmare* — coloured spotlight masks |
| Dimensions | 256 × 220, every one |
| Mip levels | none |
| Pixel-format code | empty in all five, so the layout is described by channel masks |
| Layouts | four at 32 bpp with B, G, R, A masks; one, `LightBlak.dds`, 8 bpp alpha only |

Sizes check out exactly: `128 + 256 × 220 × 4 = 225,408` bytes for the 32-bit files and
`128 + 256 × 220 = 56,448` for the alpha-only one.

**No block-compressed file ships.** A `DXT1`/`DXT5`/`BC*` surface, a cube map, a volume texture, a
YUV or a luminance format raises `NotSupportedException` naming its code rather than being guessed
at — the reader covers what the corpus holds and says so plainly for anything else.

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
                            pixels start at 128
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

`LightBlak.dds` declares coverage and no colour. White is the identity for the modulate a
fixed-function pipeline applies, so filling RGB with `0xFF` reproduces what the game draws. A grey
ramp of the alpha would show the mask's shape more legibly in a gallery, but it would bake into the
exported PNG a colour the engine never used.

## `dwPitchOrLinearSize` is recomputed, not trusted

It is optional, frequently wrong in files written by older tools, and cheap to derive from the width
and the bit count. The reader computes it and uses `dwPitchOrLinearSize` for nothing.

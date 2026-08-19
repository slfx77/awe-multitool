# OMT canvas (`Canv` / `OmCv`)

**Status:** Solved. All 1614 canvases in the corpus decode to exactly `width × height` pixels while
consuming their chunk to the exact final byte.

## Summary

A `Canv` chunk holds one bitmap. The payload is a small header followed by scanline-framed
PackBits-style RLE. The RLE operates on *units* of 1, 2, or 4 bytes selected by a header field, which
is what lets the same packer serve 8-bit indexed, 16-bit ARGB1555, and 32-bit XRGB images.

The container (`0MF2`) is big-endian; see [omt-container.md](omt-container.md).

## File identity

The payload begins with `OmCv` or `OmMC`. Both mean the same thing — the OMT canvas reader accepts
either. (The same dispatcher also accepts `GIF8` and `\x89PNG` payloads, so a canvas chunk may in
principle hold a GIF or PNG instead. No chunk in this corpus does.)

## Header

All multi-byte fields are big-endian. **`bool` is stored as a 16-bit integer**, not a byte — this is
the single most important detail for getting the offsets right.

```
char[4]  magic                 // 'OmCv' or 'OmMC'
u32      attr                  // attributes; read and discarded by the reference reader
char[4]  headerType            // must be 'OmGW', else the payload is malformed
i16      width
i16      height
i16      depth                 // 1, 4, 8, 16 or 32
i8       compression           // RLE unit size: 0 => 1 byte, 1 => 2 bytes, 2 => 4 bytes
i8       version
i16      rowBytes              // bytes per unpacked scanline (>= width * depth / 8)
i16      doTransparent         // bool-as-short

if version == 0:
    u16 transparentRed, u16 transparentGreen, u16 transparentBlue
else if doTransparent:
    u32 transparentPacked      // compared against the whole unpacked pixel value

i16      doPalette             // bool-as-short
if doPalette: <palette>

u32      bufferSize
byte     buffer[bufferSize]    // scanline-framed RLE, see below
```

Header length is therefore 30 bytes in the common case (`version > 0`, no transparency, no palette),
34 bytes when a transparent colour is present. `headerLength + bufferSize` equals the chunk size
exactly; this is a useful parse assertion.

For `version == 0` the transparent colour is given as 48-bit RGB and must be resolved to a packed
value: for indexed depths, scan the palette for a matching entry and use its index; for 16- and
32-bit, pack the colour to that depth. When `doTransparent` is false, use a sentinel that cannot
match a real pixel (the reference uses `0xFFFFFFFF`).

### Palette

```
char[4]  paletteMagic          // 'OmPa' (old) or 'OPa2' (new)
OmString description
u32      entryCount
u16      entries[entryCount][3]    // red, green, blue — 16 bits per channel
if paletteMagic == 'OPa2': skip 4096 bytes    // 16*16*16 inverse-lookup cube
```

Channel values are 16-bit; take the high byte for 8-bit-per-channel output. If `entryCount <= 2`, the
reference reader overrides entries 0 and 1 to white and black respectively.

## Pixel buffer

The buffer is a sequence of `height` scanlines:

```
repeat height times:
    i16   packedByteCount      // big-endian, length of this row's RLE data
    byte  rle[packedByteCount] // unpacks to exactly rowBytes bytes
```

### The RLE

Classic PackBits, generalised from bytes to units. Let `unitSize = 1 << compression`.

```
srcUnits = packedByteCount / unitSize
dstUnits = rowBytes        / unitSize

while dstUnits > 0:
    consume one control unit                       // srcUnits -= 1
    n = signed 16-bit value of the control unit    // see below

    if n >= 0:                                     // literal run
        count = n + 1
        copy `count` units verbatim
        srcUnits -= count;  dstUnits -= count

    else if n != -128:                             // repeat run
        count = -n + 1
        read one unit, emit it `count` times
        srcUnits -= 1;      dstUnits -= count

    // n == -128 is a no-op filler
```

Underflow of `srcUnits` or `dstUnits` at any point means the stream is malformed.

**Control-unit endianness is the subtle part.** The unit is read little-endian and truncated to a
signed 16-bit value, regardless of `unitSize`:

- `unitSize == 1` — the byte itself, as a signed 8-bit value.
- `unitSize == 2` — the two bytes as a little-endian `i16`.
- `unitSize == 4` — the **first two bytes** as a little-endian `i16`; the upper two bytes are ignored.

So `F7 FF FF FF` is `-9` (a run of 10), and `06 00 00 00` is `6` (a literal run of 7). This is the one
place in the format where little-endian appears, and reading these words big-endian is the failure
mode that makes the format look unsolvable.

Literal and repeat *payload* units are copied byte-for-byte and are **not** byte-swapped.

### Pixels

After unpacking, each scanline holds `rowBytes` bytes of big-endian pixel data.

| depth | Layout | To RGBA |
|---|---|---|
| 32 | `00 RR GG BB` | red = byte 1, green = byte 2, blue = byte 3 |
| 16 | ARGB1555, big-endian `u16` | r = `(v >> 10) & 31` << 3, g = `(v >> 5) & 31` << 3, b = `(v & 31)` << 3 |
| 8 | one palette index per pixel | look up the palette |
| 4 | two indices per byte, high nibble first | look up the palette |
| 1 | eight indices per byte, MSB first | look up the palette |

Alpha is binary: a pixel is transparent when its whole unpacked value equals `transparentPacked` and
`doTransparent` is set; otherwise it is opaque. When `doTransparent` is false the reference fills the
alpha channel with 0xFF after decoding.

Rows may be padded: `rowBytes` can exceed `width * depth / 8`, so index pixels from the start of each
row rather than treating the buffer as contiguous.

## Corpus statistics

1614 canvases across 58 files:

| depth | count | | pack mode | count |
|---|---:|---|---|---:|
| 16 (ARGB1555) | 866 | | 2-byte units | 866 |
| 32 (XRGB) | 736 | | 4-byte units | 736 |
| 8 (indexed) | 12 | | 1-byte units | 12 |

Common dimensions: 128×128 (550), 64×64 (264), 256×256 (167), 32×32 (130), 8×8 (63), 640×480 (26).

Every canvas is `version` 1; the 12 indexed ones are the only palettised images, and all 12 use the
`OPa2` palette with its 4096-byte inverse-lookup cube. 435 set the transparency flag.

The largest holdings are `screens.omt` (340 canvases — menus and HUD), `sprites.omt` (188 — world
billboards) and `alpha.omt` (131 — the font, below).

## The bitmap font lives in `alpha.omt`

No `Font` chunk appears anywhere in this game, but the font does: `alpha.omt` stores each glyph as its
own canvas, named `<size><character>`.

- Three sizes — `8`, `16`, `32` — each with `a`–`z` and a digit set (`800`–`809`, `1600`–`1609`,
  `3200`–`3209`).
- Two tinted variants: `g32xx` and `t16xx`.
- Explicit spaces, since a blank glyph cannot be inferred: `8x8Space`, `16x16Space`, `32x32Space`.

All are 16-bit with transparency set. Rendering a string means concatenating glyph canvases; there is
no kerning table, and the advance is the glyph width.

`alpha.omt` is the one container outside `omt/`, which is why a census restricted to that directory
misses it — and with it every glyph in the game.

## Open questions

- `attr` is read and discarded by the reference reader; its meaning is unknown. It is constant within
  a given file in this corpus.
- No `GIF8`/PNG-bearing canvas chunk appears here, so those paths are untested against real data.
- Whether `g32xx`/`t16xx` are colour variants or different typefaces; they have not been rendered
  side by side.

## Evidence trail

- Chunk framing, `OmGW` magic, and the 32-bit `00 RR GG BB` pixel layout were recovered from
  `J_NeutronPC.bin` directly; the little-endian control words were observed empirically before the
  reference was available, which is why the initial data-only reconstruction stalled on run-length
  accounting.
- Exact field widths (notably `bool` as a 16-bit value), the three pack modes, the palette block, the
  `-128` filler, and the transparency rules come from the LGPL v2.5.0 sources
  (`OMTClasses/Stream/Converter/OMediaCanvasConverter.cpp`, `OMTClasses/Utility/OMediaRLEPacker.cpp`).
- Validated on 2026-08-14: every canvas decodes with `output == height * rowBytes` and
  `bytesConsumed == chunkSize`, exercising all three depths and all three pack modes. Sample output
  was rendered to PNG and visually confirmed (correct hues and alpha).
- Corrected on 2026-08-18: the census had been taken over `omt/` alone and so reported 1483 canvases
  in 57 files. Scanning the whole install adds `alpha.omt`, giving 1614 in 58. The decoder was never
  wrong — only the count, and the font it silently omitted.

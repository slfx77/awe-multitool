# Granny 1 embedded BIKi textures

Granny 1 `0303` records carry either straight RGBA pixels or a complete, single-frame Bink 1 file.
Jimmy vs. Negatron and Employee of the Month use this compact BIKi form for character texture
atlases whose named `.bmp` source was not shipped. AweMultitool decodes the observed profile in
managed code; it does not load or redistribute a game DLL.

This is deliberately not a general-purpose Bink player. It accepts only the profile established by
the staged Granny 1 corpus: BIKi, one key frame, no audio, even 4:2:0 dimensions, and the optional
alpha flag. A 4096-pixel per-axis / 16-megapixel resource ceiling bounds intermediate plane and RGBA
allocations; the largest staged texture is 512 square. Granny 2's headerless Granny-Bink mip payload
is a different integration and remains outside this decoder.

## `0303` wrapper

The record payload begins with three little-endian words:

| Offset | Type | Meaning |
|---:|---|---|
| `0x00` | `u32` | width |
| `0x04` | `u32` | height |
| `0x08` | `u32` | format: `0` = RGBA8, `4` = opaque BIKi, `5` = alpha BIKi |
| `0x0c` | bytes | pixels or complete `BIKi` container |

For formats 4 and 5, the outer and BIK header dimensions must agree. Format 5 must carry Bink's
`0x00100000` alpha flag; format 4 must not.

## BIKi container and frame

The 44-byte BIK header is followed by two frame-index words for the corpus's one frame. The first
offset has its low key-frame bit set; masking that bit yields the frame start immediately after the
index. The second offset is the exact file end, and `largestFrame` equals that sole frame's length.
The size word at `0x04` excludes the four-byte magic and the size word itself.

Inside the frame, BIKi places a 32-bit byte count before alpha (when present) and before luma. Each
count includes its own four-byte word. The remaining chroma stream contains V followed by U, and
each decoded plane advances to the next 32-bit boundary. Pixel output uses limited-range BT.601,
nearest 2-by-2 chroma samples, top-left orientation, and straight RGBA8 alpha.

The video plane supports all ten Bink 1 block modes: skip, scaled, motion, run, residue, intra DCT,
fill, inter DCT, pattern, and raw. Bundle caches survive row boundaries; a zero bundle count ends
only that source. Fixed Huffman tables, coefficient scans, quantizers, residue reconstruction, and
the integer IDCT are bounds checked before they can index or allocate from encoded values.

## Corpus and differential gates

Across the two staged Granny 1 games there are 235 `0303` records: two raw RGBA records and 233 BIKi
records (231 format 4 and two identical format 5 records). The BIKi set has 166 unique streams, all
single-frame, at 32, 64, 128, 256, or 512 pixels square.

The explicit corpus gate decodes every unique stream in one persistent x86 oracle session and
compares it with the game's shipped Bink runtime. Dimensions and alpha are exact; RGB is held to a
maximum channel delta of 4 and mean absolute error of 0.5 to allow the two integer colour-table
implementations to round differently. A separate FFmpeg gate compares representative decoded
Y/U/V planes byte-for-byte, including the alpha-bearing stream. The oracle and game DLL are
developer-only test inputs and are not product dependencies.

## Provenance

The entropy bundles, Huffman descriptors/tables, coefficient/IDCT routines, and block dispatcher
adapt FFmpeg's LGPL-2.1-or-later Bink decoder at revision
[`818cecc6e1afab932cf4d40ef0d7b8cd40311a17`](https://github.com/FFmpeg/FFmpeg/tree/818cecc6e1afab932cf4d40ef0d7b8cd40311a17/libavcodec).
Modified files retain license headers. See `THIRD-PARTY-NOTICES.md` and
`LICENSES/LGPL-2.1-or-later.txt` at the repository root.

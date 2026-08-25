# OMT formatted stream (`0MF2`)

**Status:** Solved and verified against all 100 `.omt` files shipped with *Jimmy Neutron: Boy Genius* (PC).

## Summary

`.omt` files are Open Media Toolkit "formatted streams" — an object database modelled on the classic
MacOS resource fork: a flat blob of payload chunks plus a trailing directory that indexes them by
4-character type code, numeric id, and name.

OMT is a cross-platform C++ multimedia framework by Yves Schmid (garagecube), commercialised by
Pacific Media WorX and released under LGPL-2.1 in April 2003 (v2.5.0). *Jimmy Neutron* links its
runtime as `OMT2.dll`.

**Everything in this file is big-endian**, a consequence of the format's 68k/PowerPC Macintosh origin.

## File identity

| | |
|---|---|
| Extension | `.omt` |
| Magic (offset 0) | `0MFS` = v1, `0MF2` = v2, `0MF3` = v3 |
| Byte order | Big-endian |
| Version in this game | `0MF2` (v2) — all 100 files |

## File layout

```
offset 0   char[4]  magic            // '0MF2'
offset 4   u32      headerOffset     // absolute offset of the directory
offset 8   ...      payload region   // chunk data, in arbitrary order
           ...      directory        // at headerOffset
```

The directory is itself a chunk, of type `0HDR` and id `0HID`; it appears in its own listing. A
reader should either skip that self-entry or expose it as-is.

## Directory records

```
u32  chunkTypeCount
repeat chunkTypeCount:
    char[4]  type              // 4CC, e.g. 'Canv'
    u32      chunkCount
    repeat chunkCount:
        i32      chunkId       // stable identifier, unique within the type
        u32      offset        // absolute offset of the payload
        u32      size          // payload length in bytes
        OmString name          // v2 and later only
        u8       compression   // v3 and later only; absent in v2, treat as 0
u32  freeBlockCount            // gaps left by deleted/rewritten chunks
repeat freeBlockCount:
    u32  offset
    u32  size
```

**`0MF2` has no per-chunk compression field, so every payload is stored raw.** Chunk compression was
introduced in `0MF3`. Readers must not attempt to inflate v2 payloads.

The free-block list must be parsed to confirm the directory was consumed exactly — and in this corpus
it is worth far more than that. **69 of the 100 containers carry a non-empty list, 978 blocks in
total**, and the released bytes were never cleared: they still hold the payloads that occupied them.
See [omt-carving.md](omt-carving.md).

## OmString

Two encodings share one slot, distinguished by a two-byte sentinel:

```
read u8 c1, u8 c2
if c1 == 0xFF and c2 == 0xFF:      // long form
    i32 length
    char text[length]
else:                              // legacy form
    length   = c1                  // total character count
    text[0]  = c2                  // c2 is already the first character
    read the remaining (length - 1) characters
```

Only the legacy form occurs in this game, but both should be supported. Guard `c1 == 0` and yield the
empty string — the reference implementation reads a negative length in that case.

## Chunk types

Types are the `db_get_type()` value of the OMT class that serialises the payload.

| 4CC | Class | Payload | Count in this game |
|---|---|---|---|
| `Canv` | `OMediaCanvas` | Bitmap — see [omt-canvas.md](omt-canvas.md) | 1614 in 58 files |
| `Wave` | `OMediaSound` | A complete RIFF WAVE file — see [omt-wave.md](omt-wave.md) | 875 in 42 files |
| `3DSh` | `OMedia3DShape` | Mesh, payload magic `3DSP` | 2155 in 49 files |
| `3DMa` | `OMedia3DMaterial` | Material, fixed 52-byte record | 2183 in 49 files |
| `Font` | `OMediaCanvasFont` | Bitmap font | not present |
| `0HDR` | — | The directory itself | 100, one per file |
| `mCTy` | — | **Not an OMT type.** Game-specific — see [awe-game-formats.md](awe-game-formats.md) | 100, one per file |

The game also registers a fifth OMT class, `A3dm` (`OMedia3DMorphAnimDef`), alongside these at its
four `register_object` call sites — but no shipped container holds such a chunk.

`Wave` payloads need no decoding: slice `[offset, offset+size)` and write it out as `.wav`. One entry
in the corpus is MPEG Layer-3 (`wFormatTag` 0x0055) inside a RIFF wrapper and should be routed
accordingly.

**Counting canvases requires scanning the whole install, not just `omt/`.** 99 of the 100 containers
live in `omt/`; `alpha.omt` sits in the payload root and holds 131 canvases — the game's bitmap font.
An earlier census of this corpus reported 1483 canvases in 57 files by missing that one file.

## Open questions

- None on the container itself. The `mCTy` chunk — game-specific, never parsed by any shipped
  binary — is solved in [awe-game-formats.md](awe-game-formats.md), where its one remaining
  unknown (the per-record `flags` word) is recorded. The "8 zero bytes" this section used to ask
  about were a mis-framing of the record layout; there are none.

## Evidence trail

- Structure derived by direct analysis of `J_NeutronPC.bin` (retail CD, ISO9660 volume `J_NEUTRONPC`,
  2001-10-01) before any reference material was consulted; the directory layout, entry shape, and the
  complete type census were recovered from the data alone.
- Confirmed afterwards against the LGPL v2.5.0 sources
  (`OMTClasses/Stream/Formatted/OMediaFormattedStream.{h,cpp}`,
  `OMTClasses/Stream/Core/OMediaStreamOperators.cpp`), which additionally supplied the free-block
  list and the `OmString` long form. Both were absent from the data-only reconstruction.
- Validated: all 100 `.omt` files parse with every chunk range inside the file and the directory
  consumed to its exact end.

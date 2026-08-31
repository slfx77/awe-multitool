# Granny 2 container (`.gr2`)

Status: the container, both legacy Granny Oodle codecs, logical relocation layer, and self-describing
type tree are implemented and corpus-verified. Semantic mesh/material/texture mapping is the active
implementation boundary. Granny 1 (`.grn`) uses a separate older reader.

## File header

All 3,143 staged files use the little-endian 32-bit magic
`b8 67 b0 ca f8 6d b1 0f 84 72 8c 7e 5e 19 00 1e`, header format 0, and file-info version 6.

| Offset | Field |
|---:|---|
| `0x10` | header size |
| `0x14` | header format |
| `0x20` | file-info version |
| `0x24` | total file size |
| `0x28` | CRC |
| `0x2c` | section-array offset, relative to `0x20` |
| `0x30` | section count |
| `0x34/0x38` | root type-definition section / expanded offset |
| `0x3c/0x40` | root object section / expanded offset |
| `0x44` | type tag |
| `0x48..0x54` | four extra tags |

The section-array end is the declared header size. The two corpus shapes are 1,066 files with a
352-byte header and six sections, and 2,077 with a 440-byte header and eight sections.

## Section records and file tiling

Each section record is 44 bytes (11 little-endian `u32` values):

```text
compression, dataOffset, dataSize, expandedDataSize, alignment,
first16Bit, first8Bit,
relocationsOffset, relocationsCount,
marshallingOffset, marshallingCount
```

Compression is 0 = none, 1 = Oodle0, or 2 = Oodle1. `alignment` applies to expanded memory, not the
stored file offset. Relocations are 12-byte `{sourceOffset, targetSection, targetOffset}` records.
Marshalling records are 16-byte `{count, offset, typeSection, typeOffset}` records.

The body has a stronger invariant than non-overlapping bounds. In section-table order it tiles every
byte from `headerSize` to EOF exactly, including empty ranges:

```text
cursor = headerSize
for section in sections:
    relocationsOffset == cursor; cursor += relocationsCount * 12
    marshallingOffset == cursor; cursor += marshallingCount * 16
    dataOffset == cursor;        cursor += dataSize
cursor == fileSize
```

Relocation source slots are four-byte pointers inside their expanded source section. Targets may be
unaligned (strings are common) but must be strictly inside the target section. Relocation records are
not sorted. Marshalling counts are positive and both source and type addresses must be in bounds.

## Corpus census

- 3,143 files and 23,012 section records: 3,143 uncompressed, 7,374 Oodle0, and 12,495 Oodle1.
- Each file has exactly one uncompressed section, always section 5.
- Compression is uniform within a file: 1,358 Oodle0 files and 1,785 Oodle1 files.
- 1,944,928 relocations and 6,605 marshalling records validate in bounds.

## Compression

Both Granny-specific legacy codecs have managed decoders. They do not call or redistribute RAD
code. A developer-only, 32-bit oracle under `tools/oracle/Granny2Oracle` loads a user-supplied shipped
`granny2.dll` and is deliberately excluded from the application dependency graph.

The codec gate was run over all 19,869 compressed corpus sections:

- Oodle0: 7,374/7,374 sections decoded; all 3,734 non-empty outputs were byte-identical to both the
  Granny 2.1.0.5 and 2.4.0.10 runtimes.
- Oodle1: 12,495/12,495 sections decoded; all 5,797 non-empty outputs were byte-identical to the
  Granny 2.4.0.10 runtime.
- The remaining 10,338 compressed section records have zero expanded length and decode to empty
  output.

Both formats require four readable zero-padding bytes beyond the stored stream when passed to the
native runtime. The managed readers enforce bounded input and output sizes and do not depend on that
native read-past-end behavior.

## Expanded addresses and reflected types

Expanded sections remain separate logical address spaces. A file pointer is represented as its
relocation source slot and logical `(targetSection, targetOffset)`; serialized 32-bit values are never
rewritten with native process addresses. Little-endian corpus files need no byte-order transform, so
marshalling records are retained as validated metadata.

A 32-bit type-member record is 32 bytes: member kind, relocated name pointer, optional relocated
static child-type pointer, array width, three custom words, and traversal scratch. The type tree
supports member IDs 0 through 22, computes packed object layouts with overflow/depth/cycle limits,
and exposes lazy checked views of references, direct arrays, pointer arrays, and variants.

Two runtime behaviors matter:

- Only Inline, Reference, ReferenceToArray, and ArrayOfReferences use the record's child-type slot.
  Other records may retain stale non-pointer bytes there and must not be relocation-checked.
- Inline recursively embeds exactly one child object and ignores its raw array width. Both shipped
  runtimes report that behavior directly. SwitchableType, absent from this corpus, has an eight-byte
  unit size and does multiply by normalized width.

The acceptance gate expands and walks the roots of all 3,143 files: 112,390 reachable schema
definitions and 412,204 members, with every root object/member range inside its expanded section.

## Section 5 is not a PNG section

Section 5 is the sole uncompressed section, but it is a packed encoded-pixel arena. It is empty in
2,165 files; the other 978 contain 1,480 payloads totalling 43,415,444 bytes. No PNG signature occurs
in those bytes. The compressed object tree holds the names, dimensions, encodings, layouts, strides,
and payload lengths needed to identify them.

The runtime-backed census is 21 raw textures, six S3TC textures (four DXT3 and two DXT5), and 1,453
proprietary Granny-Bink textures. Therefore texture extraction cannot precede Oodle/type metadata.
After that metadata is available, raw and S3TC can use ordinary decoders; Granny-Bink remains
black-box and gated behind a developer-only oracle using the shipped runtime.

Absolute source-workstation texture paths must never be recreated on extraction. Future output names
must retain a texture ordinal because 17 files contain colliding source basenames.

## Next milestone

Map reflected Granny meshes, skeletons, materials, textures, and track groups onto the existing
`ModelDocument` skinning IR and glTF exporter. Decode Raw and S3TC texture payloads in managed code;
keep proprietary Granny-Bink decoding in a developer-only shipped-runtime oracle.

# Granny 2 (`.gr2`)

Status: the container, both legacy Granny Oodle codecs, logical relocation layer, self-describing
type tree, canonical model/mesh/material/skeleton mapping, open texture decoding, and glTF export
are implemented. Proprietary Granny-Bink texture decoding remains isolated in the developer oracle;
track-group animation mapping is not implemented. Granny 1 (`.grn`) uses a separate older reader.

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

## Semantic model and glTF mapping

The semantic reader starts from `FileInfo.Models[]` and exports only each model's `MeshBindings[]`.
The 8,091 mesh resources reachable elsewhere in file roots are not model instances and must not be
exported independently. Within a bound mesh:

- `PrimaryVertexData.Vertices` is reflected rather than cast to a fixed native structure. The
  audited corpus layouts are a 32-byte rigid row (`Position`, `Normal`, `TextureCoordinates0`) and a
  40-byte skinned row adding four normalized-byte weights and four byte palette indices.
- `PrimaryTopology.Groups[]` supplies mesh-local material slot, first triangle, and triangle count.
  Each group becomes one glTF primitive and resolves its slot through that mesh's own
  `MaterialBindings[]`. Zero-material helper meshes are intentionally not render geometry.
- `BoneBindings[].BoneName` maps the vertex palette to exact, unique skeleton bone names. No ordinal
  fallback is used. Positive weight lanes must resolve, are sorted, and are renormalized.
- Skeleton bind transforms use row-vector `local * parent` composition. A valid stored
  `InverseWorldTransform` is retained; otherwise it is recomputed from the bind hierarchy. Static
  scale/shear lives on a child joint node so future translation/rotation animation can address the
  animated parent without losing the bind matrix.
- A rigid mesh with one bone binding is parented beneath that bone with an inverse-bind local
  transform. This cancels exactly at rest and follows the bone without inventing vertex weights.
- Materials follow a direct `Texture` reference or a cycle-safe base-colour map chain. Both
  `Diffuse Color` and the Maya-exported `color` usage are explicit aliases; opacity, reflection, UV,
  and other map usages are not mistaken for albedo.

The `granny` command sniffs the file magic, accepts `.grn` and mixed-case `.gr2`, and sends both
generations through the existing `ModelDocument`/GLB exporter. Granny 2 deliberately does not use
Granny 1's `--animate` path.

The semantic corpus gate walks all 3,143 files. It produces 958 model documents containing 1,661
meshes, 1,902 material primitives, 715,493 mesh vertices, and 695,051 triangles. Files containing
only animation or non-render helpers correctly produce no document. Seven shipped model files are
strictly rejected rather than repaired: Triviabot and three flashlight variants contain referenced
non-finite UVs, while three Lights, Camera, Pants! Dutchman variants contain non-finite bone
transforms. The gate allowlists the exact file and diagnostic for those seven, so any new malformed
case fails the census.

An independent semantic census found 1,678 canonical bound-mesh candidates: 574 use the rigid
32-byte layout (every one has exactly one bone binding), 1,104 use the skinned 40-byte layout, and
none use another stride. It checked 663,263 emitted skinned vertex instances with no invalid joint
or normalized-weight sum. Of 1,257 unique used root materials, 1,121 resolve through a direct texture
or `Diffuse Color`, 134 through the explicit `color` alias, and two have no base-colour texture. A
generic map fallback would misclassify unrelated map types and is intentionally absent.

## Section 5 is not a PNG section

Section 5 is the sole uncompressed section, but it is a packed encoded-pixel arena. It is empty in
2,165 files; the other 978 contain 1,480 payloads totalling 43,415,444 bytes. No PNG signature occurs
in those bytes. The compressed object tree holds the names, dimensions, encodings, layouts, strides,
and payload lengths needed to identify them.

The runtime-backed census is 21 raw textures, six S3TC textures (four DXT3 and two DXT5), and 1,453
proprietary Granny-Bink textures. The managed reader decodes the reflected raw layouts and S3TC top
mips into PNG. Granny-Bink remains black-box and is exposed only through a callback backed by the
developer-only x86 oracle and a user-supplied shipped runtime; no RAD DLL or codec enters the app's
dependency graph. External loose images and exact-name sibling OMT canvases remain another texture
source when a game shipped them.

Absolute source-workstation texture paths must never be recreated on extraction. Future output names
must retain a texture ordinal because 17 files contain colliding source basenames.

## Remaining boundary

Track groups are reflected but are not yet mapped onto `ModelSkeletalAnimation`; Granny 2 exports are
therefore bind-pose meshes. Shipping a proprietary Granny-Bink decoder is intentionally out of
scope. The developer oracle remains the differential and end-to-end verification path for those
textures, while the production command exports managed Raw/S3TC or externally resolved art.

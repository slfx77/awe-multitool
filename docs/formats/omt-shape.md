# OMT geometry: `3DSh` shapes and `3DMa` materials

**Status:** Solved. All 2155 shapes and 2183 materials in the corpus parse with exact chunk consumption.

## Summary

`3DSh` chunks hold this game's level and prop geometry; `3DMa` chunks hold the materials they
reference, which in turn reference `Canv` bitmaps. Together with the container
([omt-container.md](omt-container.md)) and the canvas codec ([omt-canvas.md](omt-canvas.md)) these are
everything needed to render a textured level.

Big-endian throughout, and **`bool` is stored as a 16-bit value**.

Shapes are stored in **level world coordinates** — `GROUND` in `level1.omt` has a visual sphere
centred near x≈9546 with radius 17749, and every shape has a distinct centre. Assembling a level is
therefore just merging its shapes; there is no scene graph or per-instance transform to recover.

## `3DSh` — shape

```
char[4] '3DSP'
u32     version                       // 2 throughout this game; reject > 5
f32     visualSphere.x, .y, .z, .radius
f32     globalBoundingSphere.x, .y, .z, .radius
if version in 1..2:
    f32 customFarZClip
    i16 doCustomFarZClip
u32     vertexCount;  f32 xyz[vertexCount]
u32     polygonCount; polygon[polygonCount]
u32     boundingSphereCount; f32 xyzr[boundingSphereCount]
u32     normalCount;  f32 xyz[normalCount]
// version > 2 appends vertex colours, > 3 a flags word, > 4 extra texture passes — absent here
```

### Polygon

The polygon record has two layouts, selected by the **shape's** version, not the polygon's. Version 2
takes the legacy branch:

```
i16 twoSided
i16 selected
i16 priorityKey
u32 userId
if version > 0:  f32 correctSorting;  f32 backCorrectSorting
i16 sortReferencePoint
u16 cornerCount
  per corner:
      u32 vertexIndex
      f32 u
      f32 v
      if version > 1:  u32 normalIndex     // before v2 the normal index equals the vertex index
f32 normal.x, .y, .z
i16 loadMaterial
if loadMaterial:  streamLink
```

The later branch (version > 2) instead stores `flags, userId, cornerCount, {vertexIndex, normalIndex,
colorIndex, u, v}…, normal, streamLink`. Reading the wrong branch desyncs immediately.

**Polygons carry UVs.** This is the key difference from the `.ASE` character meshes, which have none,
and it is why level geometry can be rendered textured.

### The V axis is negated and bottom-up

Stored `v` arrives in **[-1, 0]** while `u` is a clean [0, 1]. The authoring pipeline is 3ds Max, whose
V axis points up from the bottom-left, and it writes the value negated. glTF (and most modern
renderers) put the UV origin at the top-left with V pointing down, so the conversion is:

```
vMax   = -vStored          // recover the Max-space coordinate
vGltf  = 1 - vMax          // flip to top-down
       = 1 + vStored       // the two steps collapse to this
```

Plain negation (`vGltf = -vStored`) produces the same clean [0, 1] range and is therefore very easy to
reach for, but it is **upside down**: it uses the bottom-up coordinate as though it were top-down. The
symptoms are distinctive — roof tiles appear on walls and windows on roofs, treeline backdrops render
inverted with sky at the bottom, and atlas-packed sprites sample a neighbouring row and come out with
a completely unrelated texture.

`1 + vStored` is also correct for tiling, since it is exactly `1 - vMax` for any range.

### The coordinate system is left-handed

Positions and normals are **Y-up and left-handed**. The asset chain explains why: 3ds Max is
right-handed Z-up, and Open Media Toolkit stores geometry Y-up by swapping Y and Z — a swap that
flips handedness, which is also why its renderer is DirectX.

Exporting to a right-handed Y-up target such as glTF therefore requires negating one horizontal axis.
Composing Max to glTF gives `(x, y, z) -> (x, z, -y)` in Max terms, which in the engine's
already-swapped axes reduces to:

```
positionGltf = (x, y, -z)
normalGltf   = (nx, ny, -nz)
```

**Do not also reverse the winding.** The stored order is clockwise-front — the DirectX convention
the left-handed engine renders with — and mirroring Z reverses orientation exactly once, which
lands the mirrored polygons counter-clockwise: already glTF's front. Reversing on top of the mirror
faces every polygon backwards. Double-sided rendering hides the mistake completely; the moment back
faces are culled (as the engine culls them — see below), the level is visible only from underneath.

Importing the coordinates unchanged is not obviously wrong — the level still looks like a coherent
level, textures land correctly, and nothing fails validation. It is simply **mirrored**, which only
shows up against knowledge of the real game: buildings sit on the wrong side of the street, and
driveways, mailboxes and signage end up handed the wrong way round.

### Materials do not carry an alpha directly

`alphaChannel` is the **inverse** of opacity: the runtime computes `diffuse.alpha = 1 - alphaChannel`.
Using the field as-is makes almost every surface fully transparent.

The format permits convex n-gons since OMT 2.0, but this game's pipeline emitted **triangles only** —
19,542 sampled polygons, all three corners, pinned by `EveryPolygonIsATriangle`. Parsers should still
fan-triangulate rather than assume.

### Everything is one-sided, and the artists doubled by hand

Every one of the corpus's 66,731 polygons has `twoSided == 0`, so the engine culls back faces on
all of them; the census is pinned in `PolygonsWithAnUnresolvableMaterialAreTheInvisibleLayer`.
Where a surface had to be visible from both sides, the artists built it twice with opposite
winding — `level1C.omt`'s `Stairs01` carries 132 such opposed coplanar edges. This is why an
exporter must not "helpfully" mark materials double-sided: the hand-doubled copies sit at identical
depth, and drawing both sides makes them z-fight speckle that the game never shows.

## `3DMa` — material

Chunk sizes here are 38, 42, or 52 bytes depending on sub-type and whether a texture is bound.

```
i16 version        // 1 in this game; > 1 selects a different, unimplemented layout
i16 materialType   // "mtype": 0 = flat colour, 1 = lit, 2 = lit + optional texture
f32 alphaChannel   // diffuse alpha is 1 - alphaChannel
i16 noFog

if materialType == 0:
    u16 diffuse.r, .g, .b
else:
    u16 emission.r, .g, .b
    u16 diffuse.r,  .g, .b
    u16 specular.r, .g, .b
    u16 ambient.r,  .g, .b
    i16 gouraud
    if materialType == 2:
        i16 shaded
        i16 contain
        if contain == 1:  streamLink       // the texture
i16 trailer        // always present, always 3; see below
```

Colour channels are 16 bits per component with no alpha — divide by 65535.

A `materialType` above 2 makes the reference reader abandon the record without reading further; do the
same rather than guessing.

### The 2-byte trailer

Every material chunk carries two bytes past the end of the record the reference reader consumes.
Universally present across all 2183 materials and always the value 3. It is written by the authoring
tool rather than the runtime, and its meaning is unknown — but accounting for it is what allows a
parser to assert exact chunk consumption, which is the strongest available correctness signal.

## `streamLink`

An `OMediaDBObjectStreamLink` — how one chunk references another:

```
i16 filled
if filled:
    char[4] chunkType     // 'Canv', '3DMa', …
    i32     chunkId
```

**The reference is by chunk id, not array index.** Resolve it against the container directory's `Id`
field, not the position of the entry.

### A null material means "do not draw"

`loadMaterial == 0` leaves the polygon without a material, and the engine skips it — the toolkit's own
header says so directly: *"If material is NULL, polygon is not drawn."*

In this game that flag marks the **collision volumes**. In `level1.omt`, 1018 of 5255 polygons have no
material, and they belong to 54 shapes named `BLOCKING_*` / `BLOCK_*` — invisible boxes around houses,
roads, the phone booth and playground equipment, plus one large box enclosing the whole level.

Renderers must skip these by default. Drawing them produces a solid untextured shell that hides the
entire level from outside, which looks exactly like a missing skybox texture. Corpus-wide, excluding
them takes the drawn triangle count from 66,731 to 60,675, and takes the share of rendered meshes that
carry a texture from 79% to **100%**. Excluding the dangling-material polygons of the next section as
well brings the drawn count to 59,616.

### Dangling links are normal

15 of the 1097 textured materials (1.4%, all in `level5.omt`, `level5a.omt`, `level5b.omt`) point at
canvas ids that are absent from their own container. The engine hits the same case — the link only
binds when the database actually holds the chunk — and renders those surfaces untextured. Consumers
must tolerate an unresolvable id rather than treat it as corruption.

### A dangling *material* link joins the invisible layer

Polygons can also dangle one level up: 1059 polygons across 90 shapes in four containers
(`level1b.omt` 325, `level5b.omt` 334, `level5.omt` 284, `level4.omt` 116) carry
`loadMaterial == 1` and a link to a `3DMa` id their container no longer holds. The unbound link
leaves the polygon's material NULL, which is the "not drawn" case above — these polygons are
invisible in-game, exactly like the `BLOCKING_*` volumes.

The deletion is deliberate, and in two flavours. Most are collision hulls that shared one
placeholder material per level (`blockworld`, `blockcrate12`, `blockfan`, the `cacto` cactus
hit-shapes of `level5.omt` — one missing id per container, everything invisible pointing at it).
The other is a **disabled duplicate**: `level5b.omt` embeds a 258-polygon `phone` shape whose
material (a different id from the level's shared placeholder) was removed because the
`C3DPhoneBooth` entity draws the booth from `phone.omt` instead. Deleting the material was the
pipeline's way of switching a shape off without touching the geometry.

A renderer that substitutes a default material for the unresolvable id puts white shells in four
levels. Skip the polygon instead. Pinned by `PolygonsWithAnUnresolvableMaterialAreTheInvisibleLayer`.

## Corpus statistics

| | |
|---|---:|
| Containers carrying geometry | 49 of 100 |
| Shapes (`3DSh`) | 2155 |
| Materials (`3DMa`) | 2183 |
| Materials with a texture link | 1097 |
| …of which dangling | 15 |
| Shape version | 2 (all) |
| Material version / type | 1 / mtype 1 (1013) or 2 (1170) |

Largest levels: `level4b.omt` (247 shapes), `level1.omt` (195), `level2.omt` (189), `level4c.omt` (175).

## Open questions

- The meaning of the material trailer (always 3).
- `priorityKey`, `sortReferencePoint`, `correctSorting`, `backCorrectSorting` are read and discarded;
  they drive the software renderer's polygon sorting and are not needed for glTF export.
- `globalBoundingSphere` is zero on every shape examined; only `visualSphere` is populated.

## Evidence trail

- Chunk framing, the `3DSP` magic, world-space placement, and the big-endian float vertex layout were
  recovered from `J_NeutronPC.bin` directly.
- Exact field widths and the two polygon branches come from the LGPL Open Media Toolkit v2.5.0 sources
  (`OMTClasses/Graphics/3D/OMedia3DShape.cpp`, `OMedia3DPolygon.cpp`, `OMedia3DMaterial.cpp`,
  `OMTClasses/Stream/Database/OMediaDBObject.cpp`), read as documentation only.
- Validated 2026-08-14: `OmShapeCorpusTests` parses all 2155 shapes and 2183 materials with
  `BytesConsumed == chunkSize`, every polygon corner addressing a valid vertex and normal, every
  polygon a triangle, and exactly 15 dangling texture links.

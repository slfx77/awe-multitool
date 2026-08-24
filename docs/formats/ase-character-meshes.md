# `.ASE` — character and prop meshes

**Status:** Solved. All 254 files parse and export to glTF.

## Summary

The game's characters, doors and animated props are not stored in OMT containers at all. They ship as
**3ds Max ASCII scene exports** (`*3DSMAX_ASCIIEXPORT 200`) in `DATA1/ASE/`, 254 files totalling
60 MB of plain text. The format itself is Autodesk's and is widely documented; what follows is only
what this game does with it, which is unusual in three ways.

---

## 1. Animation is whole-mesh snapshots, not a skeleton

A `*GEOMOBJECT` holds either one `*MESH` (static) or a `*MESH_ANIMATION` block containing several:

```
*GEOMOBJECT {
    *NODE_NAME "cindy01"
    *NODE_TM { … }
    *MESH_ANIMATION {
        *MESH { *TIMEVALUE 0    *MESH_NUMVERTEX 72 … }
        *MESH { *TIMEVALUE 960  *MESH_NUMVERTEX 72 … }
        …
    }
}
```

Each pose repeats the whole vertex list. **A reader that only looks for `*MESH` directly under
`*GEOMOBJECT` finds no geometry at all in the 171 animated files** — they keep every pose, including
the first, inside `*MESH_ANIMATION`.

Every pose of an object shares its vertex and face counts, without exception across the corpus, so
the poses convert cleanly to glTF morph targets.

Frame counts run 1 to 11; 287 geometry objects are animated.

### Timing

`*TIMEVALUE` is in Max ticks. The scene header declares `*SCENE_FRAMESPEED` and
`*SCENE_TICKSPERFRAME`, and across all seven combinations that appear here their product is always
**4,800** — Max's fixed ticks-per-second. Seconds are therefore `TIMEVALUE / 4800` with no inference
needed. (Two files declare a tick value implying a very long hold; that is what they contain.)

---

## 2. Only one file per character carries a surface

This is the part with no analogue in a normal ASE workflow, and the reason characters render as
untextured white if it is missed.

Of the 254 files, **138 carry texture coordinates and a material list, and 113 carry neither**. The
two groups are not different models. Every file belonging to one character has an identical vertex
and face count:

| Character | Textured base | Animation files sharing its topology |
|---|---|---|
| Jimmy | `jimstop.ase` | `jimbackpedal`, `jimjump`, `jimfly`, `jimladder`, … (21 total) |
| Goddard | `godpoint`, `godwag` | `godbark`, `goddead`, `godrun`, `godsit`, … (10 total) |
| Benny | `bennystop` | `bennywalk`, `bennytalk`, `bennyphone`, … |
| Nick | `nickstop` | `nickskate1`, `nickwalk`, `nickwave`, … |

The base mesh — almost always `<name>stop` — holds the UVs, the material and the bitmap reference.
The rest are pure vertex-position streams played against it. **108 of the 116 texture-less files
match a textured sibling by exact topology**; the remaining eight have no counterpart in the corpus.

Those eight are `cindwave`, `godscooter`, `godscooter2`, `jimpickup`, `libywave`, `shenpick`,
`shenwave` and `yokcaplook`, and they cannot be skinned from anything the disc ships. Each is a
pose whose vertex and face counts match no textured file anywhere — Cindy waving is 231 vertices
against her rest pose's 259, and both Goddard scooter meshes are 195 against the rest of Goddard's
222. Grouping them with their character is correct and worth doing, but it buys them nothing: the
coordinates do not exist to borrow. Belonging to a class is not the problem — `cindwave` is
`C3DCindy` in the table, bound to `cindy.png`, and still has nowhere to put it.

`AweMultitool` pairs them automatically (`AseCompanionIndex`), matching geometry objects positionally
and only accepting a donor whose vertex and face counts agree exactly — texture coordinates are
indexed per face, so a near-miss would map the texture onto the wrong geometry rather than merely
looking approximate. Candidates are ranked by engine class first and filename second: several
characters share a vertex count with an unrelated prop, and taking the first match alphabetically
gave `sparrow2` a fish's coordinates.

Topology is a confirmation, not the grouping rule. It cannot see that `cindwave` is Cindy's (a
different mesh from `cindstop`, 231 vertices against 266), and it wrongly unites the twelve doors,
which are all eight-vertex boxes and all separate props. The class table in section 3 is what
actually says which files are one character; topology only decides whether a surface can be
borrowed.

### The 79 files the table cannot name

None of the 79 appear in `Neutron.exe` at all — searched as strings, they are simply absent — so
there is no engine answer for them and a heuristic is the only option. Two rules run after every
class has taken its own rows, so a file the table *does* name is never in play:

- **Name.** A file with no surface whose name extends the character's shared name is an animation
  the table missed: `godbark` and `goddead` are Goddard's, `libywave` is Libby's. Requiring no
  surface is what stops a prop like `doorgrill` being swallowed by a character called "door".
- **Name plus exact topology.** Five characters of shared filename with any *individual* class
  member, and an identical vertex and face signature. Compared against the members rather than the
  name they collapse to, because that name is often too specific to match: Hugh's two files share
  `abductst`, which `abductwave` does not extend even though it is the same 72-vertex mesh.

The second rule adopts nine files and every one is right. Five is where the corpus separates — at
four it starts claiming `waterlevel4` for the hydrant and every `door*` for the one door the table
names, because a door and a water plane are both boxes and topology alone cannot tell them apart.

Two of the nine matter beyond tidiness. `abductwave` carries no material and no texture
coordinates, so it is drawn at all only by borrowing Hugh's; and `plantstop` is Girl Eating
Plant's **only** textured pose, so until it joined, the other three had no surface to borrow and
the whole character rendered white.

A mesh that borrows a surface now also borrows that file's class binding when it has none of its
own, which is the other half of the `abductwave` fix — its own row names no texture, and the
material it inherits from `abductstop` asks for a `hugh.bmp` that never shipped.

---

## 3. The mesh files do not know their own texture

`*MAP_DIFFUSE/*BITMAP` holds the artist's absolute path:

```
*BITMAP "D:\Jimmy (ken)\3D Items (pick up)\3D ARROW\3Darrow.bmp"
```

**Every one of the 631 references in the corpus is a `D:\` or `H:\` path, and 595 of them name
`.bmp` files that never shipped.** The string can never resolve, and the engine never tries: it
contains no `.bmp` string at all.

Instead, each C++ class carries a PNG filename compiled in and loads it as `png\<name>`.
`Anim3D_CreateTexture` inlines `strcpy("png\\")` + `strcat(name)` and streams the result through
`OMediaCanvas`. There is no second search path and no lookup by name into an OMT container — canvas
chunks are only ever addressed by numeric id inside their own container.

So Carl's material asks for `carl3.bmp`; what ships is `png/carl.png`, which `C3DCarl` names
directly. The same correction retires the other names that look missing: `jimmylast` is
`jimycarl.png`, `judy2` is `judy.png`, `libby2` is `libby.png`, `eye` is `eyemap.png`.

### The class table

The same constructors register each class's animation meshes by name, which makes the binary the
only place that knows `bennystop`, `bennywalk` and `bennytalk` are one character. Extracting both
gives a table of 254 rows: 175 meshes claimed by 60 classes, and 79 authoring files nothing loads.

`tools/extract-ase-classes.py` recovers it by scanning `.text` for the two registration call shapes;
the result ships as `src/AweMultitool/Assets/ase-classes.json` and is read by `AseClassTable`. It was
cross-checked against an independent Ghidra decompilation, which agreed on the file membership of 49
of the 51 classes both passes found.

One file is mislabelled: **`png/yokspy.png` is a Windows bitmap**, not a PNG. glTF accepts only a
handful of image formats, so the extension cannot be trusted — sniff the header and re-encode.

---

## Other notes

- **`*MESH_VERTEX` is in world coordinates.** `*NODE_TM` is informational; applying it places the
  object twice. Confirmed by comparing node translations against mesh centroids — a foot bone's
  node sits at z 6.9 and its mesh centroid at z 3.0, so the mesh is already placed.
- **Coordinates convert as `(x, y, z) → (x, z, −y)`.** Max is right-handed Z-up, glTF right-handed
  Y-up. The determinant is +1, so handedness is preserved and triangle winding is left alone —
  unlike the OMT path, which is mirrored, and whose mirror alone already restores glTF's front
  faces (see `omt-shape.md`).
- **The meshes are not watertight, and the game's output hid it.** Fowl's single object has 39
  boundary edges whose rings sit 0.2–2.8 units apart — under 2 cm at world scale — with no two of
  her 222 vertices sharing a position. On the engine's unantialiased 640×480 output a gap that thin
  never landed on a pixel centre; a multisampled renderer integrates the sliver of background and
  draws a dark seam instead. `AseSceneBuilder.WeldOpenBoundaries` pulls near-touching boundary
  vertices together (tolerance 1.5% of the object's radius, applied identically to every animation
  frame) to reproduce what the game showed.
- **Texture atlases have no chart padding, so mipmaps bleed.** Fowl's red skirt chart sits flush
  against her black hair chart; every mip level averages across the border and the chart edges
  darken into seams that grow with distance. A canvas stores a single image and the 2001 renderer
  sampled only that, so the viewer disables mipmap generation outright — which also brings back the
  era's distance shimmer.
- **The characters face −Z once converted**, because they were modelled facing away from Max's front
  viewport (+Y in Max). glTF's de-facto convention is +Z forward, so a viewer that opens an asset
  from the +Z side shows the back of its head. The conversion is left faithful rather than rotating
  the geometry to suit the convention; `AweMultitool` simply frames them from the front instead.
- **The textures are fully opaque.** All 125 loose PNGs are palette images with no transparency of
  any kind. Assuming otherwise costs them alpha testing, which cannot anti-alias and leaves visibly
  jagged edges wherever a mesh crosses itself — the alpha channel has to be read, not guessed.
- **82 of the 254 meshes are made two-sided by duplicating faces with reversed winding**, usually
  with different texture coordinates on each half: `smallcagedoor`'s twelve pairs all differ, which
  is how its label sits on one face and plain metal on the other. Drawn double-sided the halves land
  on the same plane and fight for the depth test, so a mesh with reversed duplicates must be drawn
  single-sided and let backface culling choose.
- **Wrap mode has to follow the coordinates.** Most UV islands sit inside `[0, 1]` and want clamping;
  tiling them bleeds the opposite edge of the sheet in along a border. But some genuinely tile —
  `valve` reaches a `u` of 34.7, `birdhouse` -25.1 — so a blanket clamp is equally wrong.
- **Render them unlit.** These are fixed-function-era surfaces with the shading already painted into
  the texture. Giving them a PBR response adds a specular lobe they never had: even at roughness 1
  the dielectric Fresnel term climbs towards white at grazing angles, so a character seen from below
  washes out as though fogged.
- **Normals are per face-corner**, listed as one `*MESH_FACENORMAL` followed by three
  `*MESH_VERTEXNORMAL` entries. Texture coordinates have their own index space
  (`*MESH_TFACE`), so corners cannot be shared between faces.
- `*MESH_FACE` records are a single line of labelled fields whose tail varies
  (`*MESH_SMOOTHING` may carry a group list or nothing), so they must be read by label.
- Two files — `jimpickup.ASE` and `darwinshrink.ASE` — export Max's Biped rig as geometry, so they
  contain 23 and 27 bone-shaped objects alongside the character. Some Biped nodes carry no mesh.
- 15 objects in the `.gam` entity files name an `.ASE` directly through an `ASEFile` property, all
  of them doors. That is the only direct link from the entity layer to a mesh.

## Evidence trail

Recovered by analysis of the shipped `DATA1/ASE/` directory. The topology pairing was found by
grouping all 254 files on their first object's vertex and face counts and observing that each group
contains exactly one textured member. Verified by a corpus test asserting the resulting counts
(138 textured, 116 not, 108 paired, 8 unmatched) and by rendering the paired result.

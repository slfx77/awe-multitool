# Granny 2 (`.gr2`)

Status: the container, both legacy Granny Oodle codecs, logical relocation layer, self-describing
type tree, canonical model/mesh/material/skeleton mapping, open texture decoding, explicit
exact-name animation binding, and glTF export are implemented. Proprietary Granny-Bink texture
decoding remains isolated in the developer oracle. Granny 1 (`.grn`) uses a separate older reader.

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
  scale/shear lives on a child joint node so translation/rotation animation can address the animated
  parent without losing the bind matrix.
- A rigid mesh with one bone binding is parented beneath that bone with an inverse-bind local
  transform. This cancels exactly at rest and follows the bone without inventing vertex weights.
- Generic materials follow a direct `Texture` reference or a cycle-safe base-color map chain.
  `Diffuse Color` and `color` are explicit aliases at every traversed level. Successful
  cross-material cache reuse retains the existing behavior, including cyclic graphs.
- An exact LCP installation selects its measured type-2 texture lookup instead. It ignores
  a direct root texture, examines top-level maps in source order, and accepts `color`,
  `Diffuse Color`, or `BaseColor` with ASCII case folding. Within each child, the first
  textured descendant wins regardless of nested usage. Descendant lookup precedes the
  top-level usage check. Cycles in this qualified policy have no established engine
  outcome and are refused. This rule concerns texture identity only; it does not establish
  alpha, culling, lighting, or the interpretation of arbitrary extended material fields.

### Material revision selection

Physical loading, native preparation, source inspection and conversion use the same
material selector. LCP qualification requires the nearest installation-local pair:

| File | Bytes | SHA-256 |
| --- | ---: | --- |
| `sb_lcp.exe` | 860160 | `c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742` |
| `granny2.dll` | 369719 | `bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33` |

Names and container revision alone never qualify the rule. Missing, ambiguous or different
evidence preserves generic selection. An incomplete nearer installation prevents borrowing
evidence from an outer installation. Archives retain exact source and occurrence identity;
no external filesystem fallback supplies missing archive evidence. Discovery limits refuse
explicitly. Physical and archive reads contribute to their existing content fingerprints.

Prepared metadata records the selected policy, original material/texture addresses, ordered
map occurrence path, and qualified engine evidence. Inspection still leaves image decoding
and pixel-dependent alpha unresolved. The source graph and original encoded sections remain
separate. The appearance recipe version changes so older thumbnail interpretations are not reused.

The rule uses the retained evidence in canonical Shared
`docs/validation/awe-granny-material-engine-20261005.json`. No new executable analysis is
required by discovery: it reads and hashes bounded evidence files without executing them.
This qualification does not establish other game revisions or complete rendered parity.

### Animation mapping

The mapping below describes the retained compatibility pipeline. The qualified
native path preserves raw source transforms and follows the captured game-DLL
controller behavior instead; in particular, its ordinary control path does not
apply the placement correction below. See [native placement binding](../granny2-native-placement-binding.md)
and [current conversion and reader validation](../shared-granny2-static-export.md)
for the applicable revisions, checkpoints, and outstanding acceptance work.

Direct calls to both Granny 2 DLL revisions recovered the spline weights and quaternion
correction. A saved Reporter idle also shows how accurately stored keys can still
produce a large between-key error. [Playback math and conversion measurements](../granny-playback-validation.md)

Animation is opt-in and may come from the model file itself or a separately parsed Granny 2 file.
The mapping uses the identities stored by Granny: `TrackGroup.Name` must equal the target skeleton
name, and each `TransformTrack.Name` must equal one exact, unique bone name. Matching uses ordinal,
case-sensitive string equality, with no positional, case-folded, or punctuation-insensitive fallback.
This matters in the Lights, Camera, Pants! biologist model, whose skeleton contains both `Bone_28`
and `Bone28`; the idle clip names only `Bone_28`, and only that node receives channels.

The three inline transform curves have the strict reflected shape `Degree`, `Knots`, and `Controls`,
where the referenced arrays contain scalar `Real32` values. Position, orientation, and scale/shear
controls have dimensions 3, 4, and 9 respectively. Curves are absolute bone-local components, not
bind-relative deltas. An empty component therefore retains the corresponding bind value. Position
and orientation degrees 0, 1, and 2 are evaluated with their Granny step, linear, and
quadratic-spline semantics and sampled dense at the owning animation's `TimeStep`, always including
time zero and the exact duration. Quaternions are normalized and made hemisphere-continuous before
entering the model IR. Nonempty scale/shear instead retains its native keys as described below.
`Oversampling` does not divide that time step, and neither accumulation flags nor the optional
`PeriodicLoop` record are treated as a generic instruction to wrap every curve.

Translation and rotation address the animated parent of the skin-joint child. Full scale/shear
matrices address that child directly, which preserves the authored `scaleShear * rotation *
translation` order without forcing a matrix through a `Vector3` scale channel. A root bone also
crosses two authored placement spaces. With row-vector composition its corrected parent-local
matrix is:

```text
correctedRoot = rawBoneLocal * trackGroupInitialPlacement * inverse(modelInitialPlacement)
```

The root is decomposed back to translation and rotation after that correction. Nonempty scale/shear
curves instead become renderer-neutral `ModelMatrixTrack` channels at their original knots. Degree
zero retains Granny's first-knot-strictly-after-time (`StepNext`) convention; degree one interpolates
all matrix elements linearly. Degree two retains its quadratic controls and the source animation
duration as a separate terminal-knot interval. The shared sampler and retained viewer apply the
reader's noncycling quadratic convention, including its final-segment extension; this interval
does not replace the playback clock. Zero retains the reader's final-knot fallback. The recorded
private corpus has no nonempty degree-two scale/shear curve, so this addition has synthetic fixture
coverage rather than a verified game clip. Native knots must be
finite and nondecreasing, but equal knots and knots outside the nominal clip interval remain valid;
the sidecar preserves them because the next-knot evaluator defines their boundary behavior.

[Core glTF 2.0](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html) cannot animate a node
matrix: animation targets are limited to translation, rotation, scale, and morph weights, and an
animated node cannot retain a matrix transform. The exporter therefore carries each matrix track in
versioned root extras named `multitoolMatrixAnimations` with matching `aweMatrixAnimations` viewer
aliases, backed by ordinary binary `FLOAT` `SCALAR` time
accessors and `FLOAT` `MAT4` value accessors. It emits neither a fake glTF animation channel nor a
custom required extension. A clip may identify the matching standard TR clip or remain matrix-only.
Quadratic tracks use `GRANNY2_QUADRATIC` with a required finite nonnegative `curveDuration`; other
interpolation modes omit this field. Canonical and viewer aliases must agree exactly, including
the interval's JSON value. The compatibility writer also retains quadratic tracks in its legacy
sidecar when an existing model uses that path.

The bundled three.js loader plugin validates that sidecar, resolves the otherwise unreferenced
accessors, and adds `NumberKeyframeTrack` matrix channels to the same `AnimationMixer` clip. Its
custom interpolant retains Granny `StepNext`, elementwise linear interpolation, post-final linear
extrapolation and quadratic control evaluation; only the targeted child has `matrixAutoUpdate` disabled. A generic
glTF consumer safely ignores the extras and displays the static child bind matrix. Consequently the
sidecar is exact inside this application but deliberately project-specific: an external optimizer
that does not preserve unknown root extras and their orphan accessors can discard it.
`node tools/verification/verify-matrix-viewer.mjs` extracts the production bridge and exercises it
against the vendored three.js runtime, including clip merging, matrix-only playback, static-parent
world propagation, native knot boundaries, quadratic duration and repeated-knot behavior, backward
sampling, and malformed/duplicate-metadata rejection. `Gr2QuadraticMatrixTests` compares the actual
production binding and shared matrix sampler with `Gr2AnimationCurve.TryEvaluate` across repeated,
negative, coincident and single-control inputs. Shared and compatibility GLB tests preserve those
controls through aliases and compare the reopened model's posed skin geometry.

Focused fixtures pin the integration contract:

- Scooby-Doo 2 `Models/Items/snack_model.GR2`, explicitly paired with itself, produces one
  `ModelBoneTrack`, 101 samples, and one glTF animation channel. The ordinary build remains static.
- Lights, Camera, Pants! `biologist_model.GR2` paired with `biologist_idle1.GR2` produces 33 skin
  joints and 28 sparse bone tracks, each with 121 samples. Twenty-seven translation plus 27 rotation
  components become 54 glTF channels. The cross-file GLB was imported into Blender 5.1 and rendered
  at its first, middle, and last frames beside a bind-pose export; the character remained coherent,
  with articulated arms and legs and no visible tearing. Those local preview artifacts are
  gitignored validation output, not repository fixtures. Snack has structural and glTF-channel
  coverage but was not manually rendered.
- Scooby-Doo 2 `chipblack_model.GR2`, explicitly paired with itself, contains a scale/shear-only
  track. It produces a one-key `StepNext` matrix sidecar channel and is accepted by the CLI even
  though it has no ordinary TR component.
- Lights, Camera, Pants! `biologist_idlet1.GR2` preserves all 175 native degree-one matrices for
  `Bone_13`, including varying shear, and exports them through the `MAT4` accessor path.

The automated deformation gate evaluates the biologist's 6,110 unique skinned edges with
scale-aware normalization. Its `S99` metric is the worst-frame 99th percentile absolute edge-length
change divided by the bind-pose 99th percentile edge length; the measured value is `0.675183`. The
maximum absolute change divided by the longest bind edge is `0.862672`. Both must remain at or below
`1.0`. This replaces per-edge relative ratios dominated by tiny bind edges: that older metric
reported a misleading `13.34×` 99th percentile even though the rendered character remained coherent.

The strict animation-reader census covers all 3,143 Granny 2 files: 3,122 are readable, yielding
2,198 clips, 2,346 track groups, 76,082 transform tracks, and 228,246 component curves. Curve degrees
in the readable files are:

| Component | Degree 0 | Degree 1 | Degree 2 |
|---|---:|---:|---:|
| Position | 67,345 | 0 | 8,737 |
| Orientation | 41,845 | 0 | 34,237 |
| Scale/shear | 74,800 | 1,282 | 0 |

Of 76,082 scale/shear curves, 70,524 are empty and 5,558 carry 37,932 authored 3×3 controls. Every
nonempty degree-zero curve has one key (4,276 curves), while all 1,282 degree-one curves have multiple
keys. At a `1e-6` classification tolerance, 4,135 curves are entirely diagonal and 1,423 contain an
off-diagonal term. More importantly, 664 curves genuinely vary: 413 remain diagonal, while 251
varying matrices also contain shear. Of those 251, 249 vary at least one off-diagonal entry; two vary
only diagonal scale while retaining constant shear. Those varying curves occur in 243 files; 391
files contain some off-diagonal data, and the maximum authored off-diagonal magnitude is
`1.6979111`. This is a pinned format property, not floating-point noise or a theoretical future case.

Inclusive raw totals are 2,219 clips, 2,416 groups, and 78,110 tracks. The strict gate separately
allowlists the exact diagnostics for 21 rejected files: the Patbowling structural defect and 20
Lights, Camera, Pants! Dutchman clips with non-finite controls described below.

The `granny` command sniffs the file magic, accepts `.grn` and mixed-case `.gr2`, and sends both
generations through the existing `ModelDocument`/GLB exporter. `--animation <clip.gr2>` explicitly
pairs one Granny 2 model with one Granny 2 animation file; it does not guess a sibling or apply to a
directory. Granny 1's boolean `-a`/`--animate` remains the separate self-contained-animation path,
and the two options are mutually exclusive.

The same loader feeds the Models tab and headless capture. The tab structurally filters out
animation-only files. Qualified BFBB actors offer Source default, which uses the verified initial
outfit and idle; Bind pose explicitly suppresses the idle while retaining the outfit. Other models
retain their existing bind-pose default and explicit animation choices. Animation captions show
the admitted source filename, with the authored clip basename as fallback. Successful model
thumbnail help shows its source path. Source identities and exported clip names remain unchanged.
Converted exports from
the Models tab follow the successfully prepared appearance; raw source dumps retain the source
and explicit choices. Capture accepts source files or an existing GLB and seeks its shared
animation clock to an absolute time:

```text
AweMultitool granny  model.gr2 --animation idle.gr2 --textures png -o glb
AweMultitool capture model.gr2 --animation idle.gr2 --animation-time 0.5 -o frame.png
```

Directory GLB output preserves the source-relative tree, so duplicate stems in different Granny
directories do not overwrite. `--textures` writes managed raw/S3TC PNGs under that same model
identity with a one-based texture ordinal, reports proprietary Bink slots as skipped, and does not
turn that expected black-box boundary into a command failure.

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

Loose stem lookup excludes Generation 3's `Elements/Interface/Actors/Cutouts` portraits when the
model lives outside that UI directory. Those 15 portrait files collide with 27 reflected 3D texture
names, and all 27 disagree with the declared dimensions; accepting one made an opaque character use
the portrait's soft alpha as its material. The rule is provenance-specific rather than a blanket
dimension check: 56 other external matches also differ in size, but their provenance does not prove
that they are unrelated art.

Absolute source-workstation texture paths are never recreated on extraction. Output retains only the
source leaf plus a one-based texture ordinal, because 17 files contain colliding source basenames.

## Shared model inspection

The registered `mesh info` reader supports inspection without pixel decoding.
It shares geometry, placements, rigs and explicitly selected animation preparation
with conversion. Each reflected texture retains its external candidates separately
from its embedded `Images`/`MIPLevels` constituents. Every embedded part owns the
original payload, image and mip ordinals, reflected addresses, declared encoding,
dimensions, layout and stride. Parts are not presented as complete image files or
interchangeable texture choices. Missing fields and payloads remain explicit;
unknown encodings and malformed pixel bodies do not require a working decoder.
Malformed reflected pointers and tables still fail validation.

Texture groups use section/object addresses, never display names. External inputs
reuse the existing source catalog, occurrence identity, precedence and bounded
read cache. Referenced materials carry `awt.gr2.material-preparation` until actual
texture selection, decoding and alpha interpretation occur. Shared GLB and Blender
writers reject that unresolved requirement explicitly; inspection itself can still
complete and report it without selecting a writer. Conversion retains its existing
pixel path. No new proprietary codec is supplied.

Inspection and conversion share explicit animation options and source ownership:

```text
AweMultitool mesh info game/models/actor.gr2 --source-root game --granny-animation-source ./motions/idle.gr2 --json
```

Without an animation option, inspection uses the rest pose. Use
`--granny-own-animation true` only to select clips authored in the model itself;
it cannot be combined with an external clip. An explicit
`--granny-animation-occurrence` disambiguates a repeated companion identity.
Physical units remain optional for inspection. The selected external clip uses
the same companion memory estimate and retained root as conversion.
Conversion also supports [shared JSON and file reports](../ase-shared-model-workflow.md#conversion-reports).

The material collector bounds retained encoded image data to 512 MiB and 65,536
constituents, with separate 16,777,216-character aggregate budgets for image metadata
and native mapping text. Existing external companion limits also apply. These are retention
bounds, not a hard process-memory cap. Source images and mappings own no decoder,
source tree or callback after preparation returns.

This integration has focused synthetic cases for the original reader and shared
inspection operation, malformed encoded bodies, source retirement, grouped identity,
geometry/rig/animation continuity, bounds and cancellation. Current-source build and
test execution remain pending; the corpus measurements above describe earlier
verified paths and do not establish acceptance for this inspection addition.

## Explicit BFBB outfit selection

The native Models pane has an explicit BFBB outfit selector for a retained Granny
2 model source. Portable and Windows builds and 189 focused cases pass; actual
selector interaction remains open. The same-camera native capture comparison
shows the selected outfit on the original base in its source rest pose.
Its choice flows through shared preview, inspection and selected-source exports;
no default outfit, script choice or neighboring model is selected automatically.
Clearing the choice restores the standalone base. Base and outfit remain separate
original source assets rather than replacing either input.

The common binders for `mesh info`, `dump`, `validate`, `fidelity`, `convert` and
`package` accept `--bfbb-outfit-source` and `--bfbb-outfit-occurrence`. A path with
a separator is relative to the retained source root; `./outfit.gr2` selects an
exact root-level file. A bare name uses the existing companion resolver, not an
arbitrary filesystem lookup. Missing or ambiguous choices fail explicitly; use
the exact occurrence token to distinguish duplicate archive paths. An occurrence
requires an outfit source, and the outfit cannot be the base occurrence. These
options are rejected for other model formats.

For example, with illustrative paths inside a retained folder:

```text
AweMultitool mesh info game/models/actor.gr2 --source-root game --bfbb-outfit-source ./outfits/authored.gr2 --json
AweMultitool mesh convert game/models/actor.gr2 output.glb --source-root game --bfbb-outfit-source ./outfits/authored.gr2 --source-meters-per-unit <meters-per-source-unit>
```

Replace the unit placeholder with a finite positive value established for the
input; this example makes no claim about the game's physical units. Inspection
does not require it. Animation selection remains independent: the base's explicit
own or external animation drives the composed rig, while independent outfit clips
are unsupported.

The implementation reuses retained source ownership, cancellation, bounded read
caches and child-reader retirement. Failed retirement retains the owner for an
explicit retry. Base coverage remains unchanged; outfit coverage and original
source evidence stay independently recorded in the composed document. Appearance
identity includes structured source, path and occurrence fields for both inputs.
The retained native comparison verifies one real explicit outfit in its source
rest pose. It does not establish original-engine animation or writer fidelity.

The supported binding subset rejects ambiguous bone aliases, engine bone-zero
fallback and rigid attachments whose inherited presentation cannot be preserved.
Default-outfit inference is absent. Source-default thumbnails do not become outfit
portraits; explicit-outfit thumbnail requests are rejected. Copied native capture
recipes retain the selected source root, outfit and animation choices. The
`capture` route accepts explicit outfits with the native renderer and retains
source inputs through render retirement; web capture and loose-file occurrence
tokens are rejected explicitly. Actual selector interaction, copied-command GUI
replay, animated deformation and saved GLB/Blender validation remain open. See the
[component evidence](../bfbb-outfit-and-native-capture-20261019.md).

## Remaining boundary

Full-matrix scale/shear is lossless through the renderer-neutral IR, GLB sidecar, bundled viewer, and
deformation verifier. It is not a portable core-glTF animation channel: generic viewers retain the
bind child, and third-party GLB rewrite tools must preserve the versioned root extras plus their
otherwise unreferenced accessors. One shipped Battle for Bikini Bottom clip,
`Models/People/Patbowling/patbowling_Idlet1.GR2`, has a structural defect. Its first failing field is
`Dummy03.PositionCurve.Knots`: it advertises 119 values through a null pointer at address offset 3816.
The same defect affects all 120 curves across its 40 tracks. Twenty Lights, Camera, Pants! clips—15
beneath `Models/dutchman` and five beneath `Models/dutchman_show`—instead corrupt the same active
target: group `Bip01`, exact bone `Bip01 R Calf`, track ordinal 29. Its nonempty position,
orientation, and scale/shear curves contain only NaN controls. Both corresponding model skeletons
contain that exact unique bone, so this is not unused padding. The strict reader rejects all 21 exact
files rather than guessing at absent storage or sanitizing invalid authored values. Explicit CLI
pairing preflights the animation source before model construction and reports the precise indexed and
named clip/group/track/component path, including whether a non-finite value is NaN, +Infinity, or
-Infinity; a zero-clip source is rejected distinctly. Shipping a proprietary Granny-Bink decoder is
also intentionally out of scope. The developer oracle remains the differential and end-to-end
verification path for those textures, while the production command exports managed Raw/S3TC or
externally resolved art.

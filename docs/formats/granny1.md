# Granny 1 (`.grn`)

Status: parsing, multi-mesh geometry, materials, skinning, supported textures, self-contained
animation, explicitly selected external animation, and glTF export are implemented. The reader is independent of the later Granny 2
container and does not load a RAD runtime.

The recorded corpus verification covered 1,063 files: 389 from *Jimmy Neutron vs. Jimmy Negatron*
and 674 from *SpongeBob SquarePants: Employee of the Month*. All files parsed in that run. Of those,
215 carried drawable models comprising 267 meshes and exactly 100,738 triangles. These are
historical corpus results, not a new verification of the current source.

## Container and record tree

Granny 1 is an uncompressed, offset-addressed container. Its header begins at file offset `0x40`:

```text
0x40  u32  0xca5e0000       header magic
0x44  u32  sectionCount
0x60  ...  20-byte section descriptors
```

The file has three section records. The body section is tagged `0xca5e0103`; file metadata and the
coordinate-system declaration live under `0xca5e0102`. Each section points to a table with this
shape:

```text
u32  entryCount
...  12-byte table entries: tag, payloadOffset, descendantCount
...  record payload pool
```

The final table entry is `0xca5effff`. Its offset is the section length; every earlier payload runs
from its entry's offset to the following entry's offset. Rejecting inverted or out-of-file spans and
reaching that terminator exactly are the parser's main integrity checks.

A tag has the form `0xca5eGGNN`. Its low 16 bits are the record code and its `GG` byte groups the
vocabulary into skeleton, mesh, material, and animation subsystems. Records form a preorder tree:
an entry owns the next `descendantCount` entries. That relationship matters because repeated
geometry, palette, and material records belong to a particular model binding rather than to a
global encounter-order slot.

## Geometry, surfaces, and UVs

The model builder joins these record families:

| Code | Meaning |
|---|---|
| `0602` / `0601` | geometry list / geometry |
| `0801` | deformable positions |
| `0802` | render-vertex normals |
| `0803` | texture-coordinate stream |
| `0901` | topology |
| `0c03` | model-to-geometry binding and its bone palette |
| `0d01` / `0d00` | material list / material |
| `0e02` / `0e06` | surface binding / triangle and UV-index stream |

Normals are indexed by render vertex, not by deformable position. A position can be split at a UV
seam or hard edge, and each resulting render vertex reads its own `0802` normal.

Each traversal-ordered `0c03` is one model slot. Its first word is a one-based index into the direct
`0602 -> 0601` geometry array, so binding order and geometry order must not be assumed equal. This is
observable in all 33 multi-mesh files.

`0e02.word0` selects that model slot and `word1 - 1` selects its material. The associated `0e06`
starts with a triangle count and then uses one of three corpus-exact entries:

| Entry size | Contents | Surfaces |
|---:|---|---:|
| 4 bytes | sequence only; no UVs | 32 |
| 16 bytes | sequence plus one `u32[3]` UV-index set | 231 |
| 28 bytes | sequence plus two interleaved `u32[3]` UV-index sets | 4 |

The four dual-stream character bases use the second `0803` stream as normalized `TEXCOORD_0`; the
first contains auxiliary/projected object-scale values. Exported mesh triangle totals are required
to equal the sum of their surfaces' declared `0e06` counts.

The source uses Z up. Export adds a `yup` root with a -90 degree X rotation rather than baking that
correction into vertices or losing it when a model is placed in a larger scene.

## Skeletons and skin palettes

`0506` records describe the anonymous bone array. `0702` holds per-position influence slots and
weights, but its joint values are **not bone indices**. Each `0c03` owns an ordered set of `0c0a`
records; `0c0a.word0` names the real `0506` bone, while the other fields are that palette entry's
radius and bone-local bounds. Transforming influenced bind vertices by the selected bone's inverse
bind reproduces those stored bounds, which independently confirms the indirection.

Export follows these rules:

1. Resolve every `0702` slot through its binding's `0c0a` palette.
2. Combine slots that resolve to the same bone.
3. Retain the four strongest positive finite weights and normalize them for glTF.
4. Bind an empty skin rigidly to its singleton palette bone.
5. Give an explicitly zero-sum vertex the conservative root-bone fallback.

Static full 3x3 scale/shear is preserved with a split joint: translation and rotation live on an
animated parent and the scale/shear matrix lives on its child, which is the actual skin joint. The
one finite bind shear that SharpGLTF cannot serialize (`SBWet_Model.grn`) keeps its diagonal scale
and drops the off-diagonal metadata. The visible bind-pose mesh is unaffected because the current
joint and inverse-bind matrices cancel there.

## Self-contained animation

Animation is opt-in with `granny model.grn --animate`. It is accepted only when one file contains a
mesh, skeleton, and one `1204` track per bone. There are 15 such physical files representing 13
unique binaries.

Tracks are permuted relative to the anonymous bone array. The correspondence is recovered from each
track's first orientation and translation as a bind fingerprint. Quaternion comparison is
sign-agnostic, translation disambiguates identity-rotation helper bones, and a Hungarian assignment
finds the global one-to-one minimum.

Samples are applied bind-relative so a slightly imperfect first key does not introduce a jump:

```text
rotationMatrix(t) = bindMatrix * inverse(trackStartMatrix) * trackMatrix(t)
translation(t)    = bindPosition + trackPosition(t) - trackPosition(0)
```

Scale/shear controls are full row-major 3x3 matrices. `jimmyscratch.grn` carries 29 two-key
scale/shear channels, including reflected scale and small off-diagonal terms; the old unsigned row
lengths remain available for inspection only. Native playback and the retained matrix-animation
GLB sidecars preserve the raw controls on each bone's scale/shear child. Constant controls remain
exact regardless of degree. Varying degree-zero/one controls use the existing next-knot policies.
Degree-two controls use Shared's existing nonuniform quadratic evaluator, retaining the original
knots and the **last-minus-first knot span** as the terminal interval, independently of clip duration.
The existing `GRANNY2_QUADRATIC` serialized identifier denotes that shared interpolation policy;
the source metadata remains Granny1. Varying degrees above two and varying curves with a zero,
negative, nonfinite or overflowing knot span remain explicit limitations.

Header word five's scale-degree interpretation and the degree-two mapping were checked against
a local Granny 1.2b runtime using controlled derivatives with two, three and four controls,
nonuniform intervals, repeated interior knots and a nonzero first knot. A separate track extended
the clip beyond the selected scale channel, confirming extrapolation after its last knot and
distinguishing its terminal interval from clip duration. The two original scale knots in
`jimmyscratch` span its complete playback interval. The default runtime `AddAnimation` controller
retained its previously evaluated pose after the extended clip completed; that observation is
separate from raw curve interpolation. AWE's existing playback-clock policy is unchanged.

The existing RT deformation gate samples authored keys plus 61 uniform times and keeps a dedicated
`jimmyscratch` edge cap. The quadratic tests additionally exercise the production container and
animation readers, normalization, matrix-child skin deformation, exact GLB control retention and
native GLB readback. Captured nine-component matrices are independent expected values, with
layout-specific observed errors through 0.75 seconds ranging up to approximately `5.54e-5` in the
largest extrapolated case. These finite-fixture observations are not a universal error bound,
bit-exact engine-arithmetic claim, RT parity result or portrait acceptance. The private runtime
and source geometry are not distributed; the regular tests contain owned controls and numerical
readbacks, while explicit local tests verify the original input hashes.

[Quadratic source, checks and limits](../granny1-quadratic-scale-shear.md).

### Explicit cross-file animation binding

The `0C02` table maps `0506` bone slots to one-based `0B00` object references. Each object's
`0F04` reference reaches its `0F00.__ObjectName` metadata. Track `1204` header word zero
uses the same file-local object identity. Self-contained animation uses this explicit join,
independent of track order or first-transform similarities. Files without `0C02` retain the
existing first-transform compatibility assignment; malformed present tables are rejected.

Cross-file binding is implemented by `GrnExternalAnimationBinding` and used by
`GrnModelBuilder.PrepareSelectedAnimation`. It validates each file's own object references,
then matches exact, unique authored bone names and compatible parent relationships. File-local
object IDs never cross the file boundary. Unmatched model bones retain their rest transforms;
malformed references, ambiguous names and incompatible hierarchies are rejected. External clips
retain their authored translations rather than receiving the self-contained bind-relative adjustment.

Jimmy and Cindy's executable registrations pair `jimmybase.grn` / `cindybase.grn` with separate
`IDLE` clips containing skeletons and animation without meshes. The model loader, explicit animation
selection and registered thumbnail preparation use those pairs. `GrnPortraitBinding` supplies
authored facial anchors and head-and-shoulders regions for their posed portraits. Automatic idle
selection requires the verified registration; it never substitutes a nearby file. Existing
`GrnExternalAnimationBindingTests`, `GrnExternalAnimationTests`, `GrnPortraitBindingTests` and
`GrannyIdleThumbnailTests` cover identity joins, source retention, repeatable playback and portrait
preparation. Their presence is not a new current-source test run or complete visual acceptance.

The reader retains `1204` header word two as `CurveType` and words three/four as
`PositionDegree`/`OrientationDegree`, including unsupported values and raw quaternion signs and
magnitudes. External type-one position curves now retain their original degree-zero, linear or
quadratic numeric policy through Shared playback and independent GLB/Blender conversion. Their
knots must be finite and strictly increasing; unsupported types, degrees or repeated-knot layouts
produce explicit preparation limitations. Degree zero selects the first equal-or-later control.
Degree two retains the last-minus-first terminal interval, separately from authored clip duration;
a singleton retains its degree and zero interval. Original inspection arrays are unchanged.

This is position integration, not complete RT parity. Self-contained translation retains its
existing bind-relative compatibility policy. Rotation preparation still normalizes controls and
uses Slerp. Native evidence shows separate approximate-normalization stages and scale/shear
adjustments during SRT composition, so substituting a single unit quaternion matrix is insufficient.
Cross-file identity joins and component checks do not establish full native actor/portrait fidelity.

At reader checkpoint `09ca3ef`, the incremental Full-analysis portable application/test
build passes (zero application warnings, fourteen existing test warnings, zero errors).
All 59 affected parser, binding, portrait and scale/shear cases pass without skips in
Shared's `TestOutput/archive-waveform-20260914/GrannyRtDegreesTests02`. This includes
the three degree/raw-control parser cases. The first run omitted the private oracle
path; supplying it resolved five fixture failures without changing source or payload.
Shared pin `3fb93288` is unchanged. These checks do not establish native RT playback
or a new Windows GUI/publish result.

## Materials and textures

Material lookup follows format references rather than the first image-looking string:

```text
0d03.word1 - 1 -> direct 0304/0301 texture
0301 / 0f04    -> direct 0f03/0f00 metadata object
__ObjectName   -> 0f01/0f02 property -> 0200 string pool: runtime material registration
__FileName     -> 0f01/0f02 property -> 0200 string pool: independent artist image filename
```

The `0200` pool is a count, byte length, and zero-based sequence of NUL-terminated CP1252 strings.
External resolution tries the exact sibling OMT canvas and a case-insensitive exact-stem loose image. Multi-texture models
do not use the legacy largest-canvas fallback, because a missing material must not steal another
material's art.

Internal `0303` supports two observed families:

- format 0: top-left-origin straight RGBA;
- formats 4 and 5: a complete, single-frame `BIKi` stream, with the latter carrying alpha.

The managed BIKi decoder covers the bounded profile found here rather than pretending to be a
general video player. The corpus has two raw records and 233 BIKi records (166 unique streams); see
[granny1-binki.md](granny1-binki.md) for the exact profile, differential gate, safety limits, and
LGPL provenance.

### Employee of the Month material registration

The original game loads the same stem as both `.grn` and `.omt`. Granny's texture
registration returns `__ObjectName` separately from `__FileName`; the game looks
up that exact registration in the companion database's named `3DMa` entries and
uses the returned material when drawing. A filename stem, canvas name or largest
image is not a substitute for this material identity.

The application adapter resolves only the model's exact same-directory
OMT occurrence. Original duplicate names or duplicate sibling occurrences are
ambiguous errors. Missing bindings remain explicit. Its admitted context is
`0MF2`, revision-one material types zero through two, with at most 4,096 materials,
1 MiB per payload and 16 MiB aggregate catalog admission. Preparation separately
limits copied native material bytes and native JSON characters to 16 MiB each.
Original fields, payload, range, chunk ID, directory ordinal and payload digest
survive source retirement; archive context also retains its measured container digest.

The proven lighting switch is type zero unlit, type one lit, and type two controlled
by its separate `Shaded` flag. `Gouraud` governs interpolation and does not replace
`Shaded`. For `SB_Model.grn`, registration `sponge` joins `SB_Model.omt` material
`sponge`, whose authored Gouraud and Shaded values are both one. Normals do not
establish these declarations.

The adapter applies that switch to the existing native and compatibility material
surface. Image selection, base color, opacity, sampling and culling retain their
prior compatibility policy, with explicit diagnostics. The engine's RGB16 lighting
kernel has separate base and specular outputs, fixed-point products/clamps and a
sine-table specular response. Limited Lambert presentation does not reproduce that
kernel; actual scene lights, downstream raster combination and shading-error bounds
remain unfinished. This does not establish full game rendering or export parity.

The material adapter's 45 new synthetic cases pass within the unchanged 79-case
focused cohort. Source candidate `0165bc9d` passes portable and Windows builds
(549 and 254 existing warnings, respectively; zero errors and zero diagnostics in
the changed files). It adopts the three-file Shared range-cancellation repair at
`d1f72e69`; canonical Shared contains that repair at `646e7c1c`. All 58 selected
source/PDB occurrences match, including current Shared range-stream deployment.
The test receipt records application and test payload identities; it does not
record the Shared Core hash from the already completed test process.

The UI-only folder-admission correction passes its Windows follow-up (43 existing
warnings, zero errors) and the updated 58-occurrence source/PDB binding. It does
not change the tested portable material code; native picker/replacement/shutdown
interaction remains open.

The production native capture of `SB_Model.grn` with `SB_idle1.grn` at 0.5 seconds
passes using the historical 800-by-600 camera. Its 1264-triangle image has SHA-256
`f775871c7097fe3ac7c394e15077f88ebf52155c5bd1544cbaae72b342a8b6cc`.
Visual inspection finds a subtle appearance change. This is a current partial
lighting-switch projection beside a historical render, not an original-engine
comparison or a controlled isolation of every change since that render.
Full shading and converted-file fidelity remain open. The scoped
[qualification receipt](../validation/granny1-companion-materials-20261019.json)
records source, build, test, deployment and capture identities separately.

Static evidence is tied to the retained EOM Windows binaries:

| Input | SHA-256 | Relevant preferred-image addresses |
| --- | --- | --- |
| `granny.dll` | `d1b4b5912c7e32d354157a0d510a6af0728e7e3e7665bd637e5387d884c9f4dc` | `0x1002BECD`, `0x1002BEE7`, `0x10015C70`, `0x10015C7B`: independent registration and filename |
| `sb2.exe` | `726d7eac5af42d47fb4737e1178264d01795f638bd20db69c772422df7c85120` | `0x403848–0x403884`: same-stem sources; `0x403E63–0x403EBB`: material lookup |
| `OMT.dll` | `1eb51abe5662068425acc31b916822beef14ed06bf4dc2d3aae07b05eb73d78b` | `0x10035213`: Shaded branch; `0x1003523E–0x1003577F`: lit RGB16 kernel |

## EOM initial idle and head-region artwork

The measured EOM SpongeBob profile requires the original `sb2.exe` revision above
and a complete same-installation `scenes/c1l0s1.scn` with one unambiguous `CHAR`
version-32 declaration whose authored prefix is `sb`. The selected source must be
`models/people/SB_Model.grn`; a similarly named file or sibling clip alone does not
establish an idle role. Both loose-file and retained-source thumbnail preparation
include the exact consumed executable and scene bytes in their artwork identity.
Explicit animation selections take precedence, and unavailable automatic clips
retain the original rest model with an explanation.

The engine reader at `0x431BF0` reads the prefix into its component+`0x1E4`, which
is actor+`0x2C4`, and formats `models\people\%s_model` at `0x431FE3`.
The actor vtable at `0x44E358` maps initialization slot `0x118` to `0x431AF0`;
the reader invokes it at `0x4320D8`. That initialization selects `idle1` at
`0x431BDA–0x431BE1`. Loader slot `0xB0` is `0x4041D0`, which combines the same
authored prefix with the selected suffix as `models\people\%s_%s.grn`.
This establishes the initial `SB_idle1.grn`, not later randomized or scripted
gameplay transitions. The original opening scene has SHA-256
`e389ad0389d7543576a0e69f5091705eb21aac56576e18a1c578d71c542a64e5`.

The original model's `Bip01 Head` descends from `Bip01 Neck` and `Bip01 Spine`.
Its head subtree contributes positive weights to 315 of the 641 indexed source
positions; four unreferenced positions do not participate. The source Z-up region
spans X −43.40359 to 43.37362, Y −36.52013 to 34.44965 and Z 65.18706 to
135.47597. This supports a measured head-region crop without humanoid body ratios
or assigning eye/mouth semantics to the numbered `Box` controls. Capture measures
the selected pose through the existing indexed-vertex API, centers those region
bounds, retains the qualified facial-front axes and uses the complete actor for
depth clipping. Geometry and skin weights remain unchanged. This is a head-region
crop, not an eye-gaze or facial-landmark binding.

These changes do not reproduce original game lighting. Native pixel and persistent
thumbnail acceptance remain separate from source interpretation and CPU checks.

## Product paths and verification

The registered `mesh info` reader also has a no-pixel inspection path. It shares
geometry, skinning and explicitly selected animation preparation with conversion,
but retains original embedded texture records and permitted external candidates
in order. Each textured material carries an unresolved preparation requirement;
inspection does not choose a candidate by guessing whether its pixels decode, or
infer opacity from a header. The shared GLB and Blender writers report that
requirement instead of admitting a default material. Granny 2 now has a separate
[encoded inspection path](granny2.md#shared-model-inspection) over its reflected
texture tables.

Candidate metadata preserves original slots, occurrences and names independently
of display labels. Malformed image bodies remain encoded data. External candidates
reuse the retained source's sibling/loose precedence and bounded read cache;
inspection neither opens artist-machine paths nor invokes the image decoders.
Existing conversion still prepares pixels and alpha through its original path.
This source integration has focused synthetic checks but awaits current-source
build/test execution; the corpus figures below describe earlier verified paths.

`mesh info` and `mesh convert` use the same explicit animation options. Omission
keeps the rest pose; `--granny-own-animation true` selects the model's own clips.
`--granny-animation-source` chooses one retained companion, with
`--granny-animation-occurrence` available for an exact repeated-source identity.
Own and external animation cannot both be selected. For example:

```text
AweMultitool mesh info actor.grn --granny-own-animation true --json
AweMultitool mesh info game/models/actor.grn --source-root game --granny-animation-source ./motions/idle.grn --json
```

The explicit source root only sets companion scope. It does not change how the
input path resolves, and animation lookup cannot escape it. Inspection units may
remain unknown. External animation uses the same additional memory allowance as
conversion and remains owned until inspection and cleanup finish.
The same conversion route also supports [shared JSON and file reports](../ase-shared-model-workflow.md#conversion-reports).

The same model loader feeds command-line export, the Models tab, and headless capture:

```text
AweMultitool granny  model.grn -o glb
AweMultitool granny  model.grn -a --textures png -o glb
AweMultitool capture model.grn -a --animation-time 0.5 -o frame.png
```

The Models tab lists model-bearing `.grn` files, leaves them at bind pose by default, and offers the
file's own animation only when the structural precondition above holds. GLB export carries meshes,
materials, textures, skin joints, and the selected clip through the shared `ModelDocument` path.
`--textures` writes each decoded internal or externally resolved texture beneath the model's
root-relative identity as `<decoded-document-ordinal>-<source-stem>.png`; artist workstation directories are never
recreated.

Historical corpus verification covered all 1,063 parses, all 215 model builds, all 267 meshes, all 33 multi-mesh
serializations, exactly 100,738 triangles, every supported internal texture, and all 15 physical
self-contained animations. Proprietary Granny 2 Bink payloads and malformed Granny 2 curves are a
different format boundary; they are not part of this reader.

### Retained position-curve integration

External type-one position curves now reach shared native preparation and both
browser/disk GLB routes without ordinary-linear substitution. The Shared
`BuildWithGrannyAnimation` bridge preserves raw source descriptors, matrix
sidecars, clip indices and scoped conversion bounds. The preparation-only curve
payload is internal; frozen legacy prepared-input fingerprints stay unchanged.

AWE `c0c54e8` (runtime `f553f8a`) with Shared `e3136128` passes all 75 focused
reader, external-binding, matrix, portrait and position-export cases without
skips. Existing assertions and frozen baselines remain intact. AWE `06fcda8`
with analyzer-corrected Shared `eb567b6d` passes locked Full Windows compilation
(758 warnings, zero errors). Shared's 52 affected export checks also pass.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/GrannyTransform*`;
full source, payload identities and limits are in Shared
`docs/granny-numeric-curves.md`.

Full rotation/SRT fidelity still requires integrating the qualified runtime's
scale/shear correction and distinct quaternion normalization stages. These position checks
do not establish complete actor rendering, portrait parity, GUI interaction or
release readiness.

### Original bind-frame retention

AWE `6deebce` retains original 0506 bind values in internal immutable
`GrnRawBindFrame` snapshots: the unsigned parent word, position, unnormalized
quaternion and all signed scale/shear lanes. Record copies share only the owned
read-only snapshot. Existing normalized rest values, split nodes, inverse binds
and legacy public fingerprints remain unchanged. The raw matrix retains source
row-major storage; an adapter must explicitly convert its convention before
calling Shared's row-vector SRT operations.

Test correction `9b3b2b3` propagates cancellation without changing assertions.
Full-analysis incremental portable compilation and all 79 affected reader,
binding, matrix, portrait and export cases pass without skips at unchanged Shared
pin `eb567b6d`. `GrannyRawBindAweBuild01`, `GrannyRawBindAweBuild02` and
`GrannyRawBindAweTests01` retain source and payload identities under canonical
Shared's existing evidence directory. This is source retention for subsequent
SRT integration, not adoption of the newer Shared arithmetic or a new Windows
GUI/actor parity result.

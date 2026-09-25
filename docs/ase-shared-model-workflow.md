# ASE shared model workflow

The new `mesh info` and `mesh convert` routes read ASE 200 directly into Shared
`ModelDocument`. Existing `mesh <input> -o ...` and `ase` workflows retain their
legacy implementation while source and rendered parity remain outstanding.

```text
AweMultitool mesh info model.ase --json
AweMultitool mesh convert model.ase output.glb --source-meters-per-unit 0.01
AweMultitool mesh convert model.ase output.blend --source-meters-per-unit 0.01
```

`0.01` is an example of an explicit assumption, not an established game scale.
Inspection without this option reports unknown units. Conversion requires a
positive finite source factor; `--scale` multiplies the resulting meter-based
output. Blender is optional, discovered through Shared's external-tool policy,
and must satisfy the writer's version requirement. It is not bundled or launched
by `mesh info`.

The application owns ASE parsing, source-unit interpretation and the recovered
class-to-texture table. Shared owns recognition arbitration, writer registration,
inspection formatting, output planning, serial jobs, memory admission and GLB/
Blender writing. The Models Export panel now hosts Shared's native format, scale
and overwrite controls for an ASE selection. Its contextual source-unit field
supplies the same explicit assumption as the CLI. The existing pane job owner
runs both paths, retains the original opened-folder lease across the picker and
conversion, and shows per-item results. The previous prepared-model exports remain
available until parity passes. Source conversion uses the selected original ASE
or animation file independently of preview preparation; a rendering failure does
not disable it. GUI interaction and rendered parity remain acceptance work.

The strict source route preserves original point/object/material order, empty
nodes, UVW, normal identities, material face runs, raw frame ticks and accepted
animation frames. It does not weld vertices or reinterpret reference transforms
as additional vertex transforms. An independent whole-text census includes
unknown declarations; those remain native metadata and do not imply rendered
support. Full native detail additionally retains original source bytes. Original
source SHA-256 and exact asset occurrence are retained.

The strict source reader now attaches `SceneAnimationTiming` only to existing
clips whose independent census proves an authored `*SCENE/*SCENE_FRAMESPEED`
declaration. It retains the numeric FPS, Authored provenance and original field
identity/offset, while preserving the lexical native row. Missing declarations
remain unknown even when the parser supplies a compatibility default; unrelated
nested tags do not count. Static sources gain no invented animation. This metadata
does not add a clip clock or change existing key times, and the legacy/native
appearance paths retain their prior timing.

AWE runtime **5313673** pins Shared **66bf702** for bounded B-spline GLB
conversion. Shared analytically converts vector knot spans and derives spherical
rotation keys under a continuous 0.1-degree error bound. Source controls and their
Float32/Int16 encoding remain unchanged. AWE portable/Windows GUI Release and
69 selected reader/native/GLB tests pass; six explicit Granny corpus cases remain
skipped. Receipts are canonical Shared
`TestOutput/archive-waveform-20260914/BSplineGlbAwtBuild01`,
`BSplineGlbAwtTests01` and `BSplineGlbWindowsBuild01`. This compatibility pin adds
no new reader producer: Granny curves must retain their actual knot/basis semantics,
not be relabeled as the open-uniform NIF contract. Engine, native interaction,
Blender animation and corpus fidelity remain separate gates.

Previous AWE runtime checkpoint **8f05ae0** pins Shared **328608f**, adding Hermite and
explicit-boundary component TBC contracts, actual single/layer sampling, exact
retention and GLB derivative conversion. Portable/Windows GUI Release builds and
69 selected existing reader/native/GLB cases pass; six explicit Granny corpus
cases remain skipped. This is compatibility adoption: ASE/Granny readers do not
yet produce those new source forms. Receipts are canonical Shared
`TestOutput/archive-waveform-20260914/SourceCubicAwtBuild01`,
`SourceCubicAwtTests01` and `SourceCubicWindowsBuild01`. The final builds have no
new changed-file diagnostics. Native interaction, source-specific endpoint/Squad
semantics and new corpus/export fidelity remain open.

The preceding AWE checkpoint **e5e92bb** pins Shared **3e74cb8**, which adds
explicit source channel states and original B-spline controls alongside this
existing timing contract. This pin preserves compatibility; the ASE and Granny
readers do not yet produce those new forms. Portable and Windows GUI Release
builds pass, as do 69 selected reader/native/GLB cases; six explicit Granny corpus
cases were skipped. Receipts are canonical Shared
`TestOutput/archive-waveform-20260914/AnimationSourceAwtBuild01`,
`AnimationSourceAwtTests01` and `AnimationSourceWindowsBuild01`. No interactive
GUI or new corpus acceptance is claimed, and curve/export integration remains open.

The shared GLB writer retains this timing in source-indexed
`extras.multitoolAnimationMetadata`; it reports Metadata fidelity rather than
claiming that standard GLB playback uses FPS. The same Shared contract can retain
ordered text events and explicit controller clocks. Clocked GLB export currently
requires unimplemented lowering and is refused; Blender explicitly reports its
animation declarations as dropped. Full source-curve/export parity remains open.

Source **5f659ba** (implementation **1747cdd**) pins canonical Shared **8286114**.
Portable Release and Windows GUI Release pass; 74 affected source/appearance/
animation/export cases pass at **40b8cf8**, and the 31 ASE reader cases pass again
after final analyzer/formatting corrections at **5f659ba**. This includes actual
GLB metadata readback. Final builds have their prior 25 portable and 13 Windows
warnings, zero errors and no new changed-file diagnostics. The initial test-only
internal-plan reference and new diagnostics were corrected. Receipts are in
canonical Shared `TestOutput/archive-waveform-20260914/AnimationTimingAwt*` and
`AnimationTimingWindowsBuild02`, using default 4 GiB admission, committed source,
locked restore and isolated compilation. Native interaction, private corpus,
Blender conversion, Linux/macOS and publication checks remain separate gaps.

Texture resolution uses the recovered class table first, then material references
for unclaimed meshes. Safe relative paths stay inside the borrowed source; artist
drive paths are names, never authority to open external files. Missing and
ambiguous candidates remain explicit. Encoded companions are retained once per
read without pixel decoding during inspection.

Files without UVs, including clips absent from the engine class table, resolve a
donor suggestion under the same retained source. The existing ordered topology, engine-class, basename-prefix
and area rules are preserved. Searches admit at most 256 sibling ASE entries and
128 MiB of source bytes, retaining only the current best parsed donor and the
candidate being examined. Duplicate occurrences, absence, malformed candidates
and unsupported zero-face reconstruction are explicit. The original typed geometry
is never replaced: `awt.ase.donor-surface` records status, path, occurrence and hash,
with `geometryReconstructed: false`. Applying the donor to a derived appearance
remains separate work. Admission includes an additional 1 GiB estimate for donor
text and parsed geometry for every input. The estimate cannot rely on names or
extensions because the reader is selected by content.

`AseSurfacePreparation` contains the existing preview's boundary welding, donor
object pairing, topology admission, face-visibility and rest-normal rules.
`AseSceneBuilder` delegates to it. The original-source document builder still
preserves authored geometry; the derived appearance builder must copy mutable
positions before using these rules. Donor metadata's area comparison uses original
points and is advisory: preview admission follows welding and retains its existing
rig-object ordinal policy.

GLB intentionally excludes native payloads, source-attribute copies and original
polygon/point domains under the approved design. Those seven dropped rows in the
earlier triangle smoke are expected exclusions. The eighth row, normal provenance,
is now retained as compact typed metadata in `multitoolFidelity`; exact billboard
declarations use `multitoolBillboard`. Retaining declarations does not implement
camera-facing behavior in an ordinary GLB viewer.

Current boundaries are explicit: loose-file CLI input, ASE revision 200, ASCII/
UTF-8 text, dense ordered material domains, complete indexed geometry, stable
topology/UVs and increasing representable frame ticks. Sparse/reordered materials,
malformed input, incompatible animation and exceeded budgets fail before output.
The limits are 64 MiB source text, 65,536 syntax fields, 32 nested blocks, 128 MiB
encoded companions and 512 MiB retained geometry, with Shared's 4 GiB admission
floor and running reserve. Additional writer work is included in the estimate.

Unlit diffuse, repeating samplers and linear frame interpolation are declared
preview assumptions. Donor reconstruction, game-wide texture
sources, advanced source materials, verified physical units, actual Blender
round trips and GUI/rendered parity remain open. Existing commands continue to
provide their existing coverage. This slice does not complete AWE migration or
any release gate.

OMT now has a separately registered source reader and exact directory selection;
its supported profiles and remaining acceptance work are recorded in
[the OMT workflow](omt-shared-model-workflow.md).

## Conversion reports

The shared model route supports `--json` for UTF-8 JSON on standard output and
`--report <file.json>` for a separately published report. Both use Shared's
version-one conversion report, including item identities, outcomes, source
coverage, fidelity and available memory observations. They can be used together:

```text
AweMultitool mesh convert model.ase output.glb --source-meters-per-unit 0.01 --json --report reports/model.json
```

The report filename resolves from the current directory, independently of
`--source-root`. Existing reports are preserved using Shared's timestamped naming;
`--overwrite` applies only to model outputs. Text remains the default. JSON mode
keeps standard output free of text and writes the published report filename and
any report failure to standard error. The borrowed output stream remains open.

Per-item failure or cancellation after planning retains successful model outputs
and terminal report accounting. Errors before a plan exists are reported on
standard error without inventing a completed JSON report. A failed JSON stream
can contain partial JSON; it does not cancel conversion or another report
destination. The returned exit code remains Shared's conversion result.

These switches apply to all registered model readers, including Granny and OMT.
Focused integration cases cover report routing, existing text output, source-relative
identities, report preservation and stream ownership. They do not establish GUI or
corpus acceptance.

## Writer fidelity without model output

`mesh fidelity` prepares the selected original source and resolves one writer's
actual admission rows without writing a model file. The writer and physical
source-unit assumption are required:

```text
AweMultitool mesh fidelity model.ase --format glb --source-meters-per-unit 0.01
AweMultitool mesh fidelity model.ase --format blend --source-meters-per-unit 0.01 --scale 2 --json
```

The route supports `--source-root`, `--omt-shape-ordinal` and the same explicit
Granny own/external animation choices as conversion. It uses conversion source
preparation, including texture decoding when needed, under the existing memory
gate and retained source lifetime. `--scale` defaults to one. It accepts no model
output path or overwrite option.

Text and `--json` use the existing Shared inspection formatters with every
fidelity row included; JSON retains the `multitool.mesh-info/1` schema. Each writer
failure remains explicit. Admission describes the implemented writer's planned
handling of the prepared source; it does not prove a completed file, a Blender
round trip or rendered parity. Blender admission does not launch Blender.
`mesh info` keeps its existing pixel-free
inspection behavior and optional units.

## Normalized model validation

`mesh validate` reads one selected source and validates the normalized document's
structure through Shared's existing read lifetime. It does not select or run a
writer, decode texture pixels, or produce a model file. Units remain optional:

```text
AweMultitool mesh validate model.ase
AweMultitool mesh validate game/models/body.gr2 --source-root game --granny-animation-source ./clips/idle.gr2 --json
```

The route shares inspection's `--source-root`, `--omt-shape-ordinal`, explicit
Granny animation choices and optional `--source-meters-per-unit`. Text and
`--json` use the existing Shared inspection formatters and exit codes; JSON keeps
the `multitool.mesh-info/1` schema with an empty `writers` array. Cancellation,
source and companion errors, and failed cleanup remain explicit.

A successful result establishes structural validity for the normalized document
produced by the reader. It does not establish support for every original source
byte or declaration, successful texture decoding, writer fidelity or rendered
parity. Use `mesh fidelity --format ... --source-meters-per-unit ...` to resolve
a selected writer's admission separately.

## Registered model formats

`mesh formats` lists the readers and writers registered in the shared model route,
their supported source profiles, default unit provenance and conditional admission
rules. It requires no input file:

```text
AweMultitool mesh formats
AweMultitool mesh formats --json
```

JSON uses the `multitool.mesh-formats/1` schema. The catalog covers ASE, OMT,
Granny 1/2, GLB and Blender registrations; it does not include other legacy format
routes. Source units remain unknown until explicitly supplied. Listing metadata
does not open a model, decode pixels, resolve per-model fidelity, check Blender's
installation or launch it. Use `mesh fidelity` for a selected writer's actual
admission of a prepared source.

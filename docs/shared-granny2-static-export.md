# Static Granny 2 conversion and source animation selection

## November 11, 2026: clean normalization-bound adoption

Shared `fee94feb96ec10d26d1966a4dcebf225fa032939` contains the bounded sampler
cubic contraction and common-factor point residual. The four changed Core
production files preserve native rounding/store errors, tolerances and work caps.
The inherited formatter changes and five experimental SSE-product files are not
part of this clean pin.

Clean locked Fast builds pass: Core tests 62 warnings/0 errors (1m09.18),
portable AWE/tests 20/0 (50.60s), Blender tests 0/0 (12.88s). The focused managed
runs pass 258 Core, 40 AWE and 10 Blender cases without skips. PE/PDB/source
checks bind the actual AWE/Core/Blender binaries to this clean checkout; all three
test consumers load the same Core binary. Logs and compact source summary are in
`TestOutput/resume-canonical-pin-20261111/reporter-fee94-r1`.

This is numerical and portable integration acceptance. The unchanged Windows
shell/rendering source is not rebuilt solely for these portable private changes;
current payload/GUI/Linux qualification and independent saved animated exports
remain open. Earlier dirty-graph measurements (0.678mm covering interval versus
0.277mm at its first clock) are diagnostic scope, not proof of a complete clip at
this pin. No full conversion was repeated.


## Preceding November 11 restored runtime adoption

The exact Shared pin is `765d29a9f6d45dc93af05bafb18564c44dba57fb`, including
`bef3846d` qualification of Blender 5.1.1 build `b70da489d7f4`, executable SHA-256
`1a74baefdff10661368a2a544a90a8a41273fea268baccbc7e86c02423501abb`.
Matching version text alone does not qualify another executable. The existing
numerical domain, fidelity tolerances and work limits remain unchanged.

The clean portable application/test build passes with 69 warnings, zero errors
in 1m41.64s. PDB/source checks bind AWE, Core and Blender to this clean consumer
checkout; the three deployed Blender scripts match it. One ordinary CLI Reporter
model plus selected idle conversion, explicitly at one meter per unit, refuses
in 12.63s: `Complete Blender hierarchy preparation exhausted its persistent work
allowance.` It reports Unsupported, 144 pending fidelity rows and zero bytes
written. It did not time out or stop for memory, and published no Blender file.
The existing native Blender executable was selected through the conversion
child's PATH; no application or Windows settings changed.

The earlier passing original-point query (0.205755096mm against 0.500mm) also used
inherited common-normalization changes absent from this clean pin. It does not
qualify the whole clip or explain this preparation failure. The existing reduced
preparation diagnostic now isolates the refusal in 12.82s: GeometryCallback used
706,907 of the unchanged 1,048,576 work units. The final rejected interval was
[2.384186e-9, 2.7815503e-9] seconds, vertex 161, native revision 84, position bound
0.704138202mm against 0.500mm. The first rejected point was vertex 469 at revision
zero; it must not be confused with the earlier vertex-155 query. The next step
is a dependency-preserving reduced bound investigation of this observed case.
Do not increase the allowance or repeat the complete run unchanged.

The affected Windows build passes 52 warnings, zero errors in 2m08.61s against
the application's declared `net10.0-windows10.0.26100.0` target. This is compile
acceptance, not GUI or final platform qualification. Saved-file GLB and Blender
acceptance remain independent and open.

Command, exact inputs, compiled artifacts and terminal result are retained under
`TestOutput/reporter-qualified-runtime-20261111/attempt-r1`; the report SHA-256 is
`cd670faaa0324ba9c6a4ac065bd7f4b620de15a0dd42d921bedba7bd8e166756`.

## Historical conversion checkpoints

At the historical checkpoint, application source was AWE `dc10e59`, with test-comment correction
`330d533`, retaining exact Shared `535f8b87` adopted at `62bb92c`.
The registered GLB and Blender writers have independent tests for the original
Reporter model and external idle clip. The latest original-file check at
`62bb92c` still aborts GLB at two minutes with zero completed cases and no output.
Blender fails its rest-position bound at `0.03386333840846049` meters against
`0.0005`; the normal bound is `0.008861619812132307` degrees against `0.1`.
The small position-bound improvement is not a completed conversion. Neither
writer reached saved-file readback. Both checks retain the original model,
idle clip, explicit scale and assertions. Full Media/Blender/application/test
builds pass with 201/103/0/16 existing warnings and zero errors.

The earlier GLB run cleared affine-factor
continuity checks, then failed its computed rest-position bound:
`0.0005606039184917348` meters against `0.0005`. Blender's earlier computed
rest-position bound was `0.03554255959368865` meters against `0.0005`.
These are bound failures, not measured
displacements in saved files. After adopting the optional rest-position refinement,
the GLB case timed out at two minutes with no completed case or published output.
A bounded fifteen-second profile of the same payload located repeated four-joint
palette preparation in the rest-pose check. This does not establish that rest or
animation conversion passed. Shared `02539b45` adds a bounded 128-entry palette
cache; its six focused cases pass, and it is included in the current consumer pin.
The later timeout does not establish a whole-export speedup or identify the
current bottleneck; the profile predates this cache.

All 43 focused affine-conversion cases and the portable consumer builds pass.
The adopted optional rest-position refinement (`fa4bcfed`, corrected tests
`366e9d79`) has four passing focused tests. The new consumer's Full Media,
application and test builds pass with 201, zero and sixteen existing warnings,
respectively, and zero errors. Independent Blender rest-point refinement
`8020f285`, with analyzer corrections through `a718fc1e`, passes all 21 affected
Blender cases. Full Shared Media/tests and Blender/tests retain their existing
201/254 and 103/112 warnings, zero errors. Both changes are now in AWE's pin.

The corpus check explicitly assumes one meter per source unit; it does not infer
that value from parsing. The original model and idle both carry
`ArtToolInfo.UnitsPerMeter = 39.370079040527344` (`0x421d7af6`), from 3D Studio
MAX 7.0 authoring metadata. Its reciprocal is `0.02539999980621338` meters per
authored unit. AWE now retains this value, its exact Float32 bits and bounded
authoring-tool identity inside each existing container metadata row. Model and
animation metadata remain independent; raw packets and row order/count are
unchanged. All 23 focused metadata cases pass. The first test compilation added
three invalid XML-comment warnings on local functions; `330d533` changes those
comments only. Runtime compilation has zero warnings/errors.
The corrected test build restores the sixteen-warning baseline with zero errors;
the passing behavior tests were not repeated for comment-only changes.

Typed scene units remain unknown until the caller supplies a conversion scale.
Authoring metadata does not qualify game-world physical scale or override an
explicit conversion setting. Invalid/nonpositive values retain their bits without
inventing a valid reciprocal. Omitted conversion units still fail explicitly.
The existing explicit scale and regression assertions were not changed to make
the export pass.

Canonical Shared `0696a733` removes duplicate native position-range calculation
from GLB animation comparison. Its new defined-range API preserves the separate
successful-output API and all original slot/finite checks; source and destination
arithmetic and work limits are unchanged. Twenty-seven Core and fourteen Media
cases pass, with Full Core/tests and Media/tests builds retaining 197/314 and
201/254 warnings, zero errors. This increment is not yet in AWE's pin, and no
whole-export speedup is claimed. The existing rest cache remains independent.

Next: identify the current post-cache GLB phase before further optimization,
close the independent Blender rest bound, and adopt the tested range reuse.
Raw animated source/destination comparisons currently bound independent ranges
over matching time windows; stronger motion correlation needs qualified source
arithmetic. This is a code-level limitation, not the measured cause of the latest
timeout. Saved readback and actual own-animation GUI acceptance remain open.

AWE's actual-reader comparison against the retained original game-DLL capture
now passes: source vertices, normals, ordered skin influences and hierarchy
match, and all 16,704 counted source/frame/matrix lanes match exactly. This
exercises the current registered reader, unlike the earlier comparison built
from captured native values. The qualified Reporter samples are rest, zero and
0.5 seconds, with PC53 binding and PC24 sampling kept explicit. All 1,395 posed
vertices are compared after AWE's Y-up presentation root; the largest diagnostic
position difference is `3.259278772475254e-5` in source coordinate units. That
is not a mesh-parity tolerance or export certificate. The original material is
unlit, so evaluated normals are explicitly unavailable; raw source-normal checks
still pass. Eight rigid attachments and other revisions remain outside this gate.

Native preparation and Models now support explicitly selecting Granny 2 embedded
clips, including source inspection/export, details and copied capture commands.
Every original declared clip must parse and bind; unsupported native preparation
fails explicitly. Capture uses the parsed generation even for a renamed `.grn`
input and cannot fall back to the web renderer for this new path. Legacy Granny
conversion behavior remains unchanged. Sixty focused cases pass, and portable
and Windows Full Release builds have zero warnings/errors (tests retain sixteen
existing warnings). Interactive own-clip playback still needs verification.

These checks do not complete Reporter conversion, own-animation GUI acceptance,
or release acceptance. The existing four Granny 1
corpus cases are preserved. Exact checkpoints and retained failures are in the
[current foundation record](../../Multitool.Shared/WORKING-STATE.md).

The earlier static checkpoint `b3613aa` adopted Shared `056372df`. Eligible static Granny 2 models
now pass through the application CLI to the shared GLB writer. Original raw
transforms, influence bytes and normals remain in bounded source metadata;
the writer checks the prepared output against source-space evaluation.

Rigid attachments retain their original palette binding in the prepared scene.
For eligible static conversion, Shared lowers that binding into the destination
candidate and checks its complete position/normal bounds. Source metadata uses
version 2 when a rigid binding is present, preserving original node, skin,
palette ordinal, joint identity and exact inverse-bind bits. Documents without
rigid bindings retain version 1. The original trashcan corpus writer passes
with the new adapter and verifies this metadata; no source clip is discarded.

The existing animation options retain their defaults. The reader independently
counts original root animation declarations before selection, records each clip
ordinal and distinguishes default bind pose, explicit bind pose, own clips and
external clips. Unselected clips remain native-only; unknown declarations remain
unknown. A rest-only prepared document is not evidence of a static source.

Shared retains at most sixteen bounded reader warnings through terminal results,
with an explicit omitted count. CLI and GUI text summaries use the same formatter;
the existing compact JSON fields and exit codes remain unchanged. This increment
does not constitute GUI interaction or complete localization acceptance.

The original Lights Camera Pants PC `trashcan_model.GR2` is 77,527 bytes,
SHA-256 `1f1f4f2b053f80480b23b5ff71b868269bcc366a997f56ddebc2a113601e24d8`.
Its original root declares zero clips. The corpus test writes and reopens the
GLB, checking 240 vertices, 324 triangles, UVs, embedded texture, unlit material,
original normal bits and bounded positions after input retirement. No clips were
removed. The earlier recorded CLI run bounds position displacement at `3.815846468107123e-6`
against the unchanged `0.0005` allowance and normal direction at
`0.00040615291508183535` degrees against `0.1` degrees. These bounds do not establish
original-game lighting or pixel equivalence. The missing authored network-path
companion is reported; the retained embedded image supplies this presentation.

The first real CLI check exposed reflection-only anonymous metadata serialization
that the test host had allowed. Both calls now use Shared's generated primitive
JSON contracts; tests disable reflection like the portable application. The
bone/clip metadata schema is unchanged. Earlier failures remain in the receipts.

For the earlier `ec771637` / `0478fea3` visual checks, the locked Full portable
build has zero warnings/errors; the test
build has sixteen existing warnings, zero errors, and all 130 selected cases pass
without skips. Windows Release compilation and actual native offscreen capture
of the saved CLI output pass. The capture is not an interactive GUI check.

[Actual capture and review](../../Multitool.Shared/docs/awe-visual-review-20260930.html#static-granny2)
and [source/payload receipts](../../Multitool.Shared/docs/validation/awe-static-granny2-adoption-20261001.json)
identify the separate runs. Historical 129-case and nine-case runs overlap these
cases; their totals are not additive.

The later [native placement-binding correction](granny2-native-placement-binding.md)
admits differing group/model placements on the qualified ordinary control path
and retains source accumulation flags. The later rigid-binding adoption passes
all 154 focused application cases with a full locked portable dependency build;
[exact results](../../Multitool.Shared/docs/validation/rigid-skin-binding-20261001.json)
keep this separate from the earlier rendered output. Animated raw Granny 2
export, independent Blender conversion, other controller modes, original rigid
GPU fidelity and the remaining application/release gates stay open. This static
increment does not complete AWE migration.

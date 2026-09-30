# Shared animation and native rendering adoption

## Native Granny SRT preparation

AWE `ef6a2bc` implements qualified external Granny 1 source preparation;
`b2cc32c` completes mixed-clip GLB retention and pins Shared `a234b63c`.
Original position, nonunit rotation and scale/shear controls remain immutable.
The native projection uses complete raw local transforms at the existing skin
joint indices, preserves full influences and name/parent binding, and declares
static as well as animated world-composition arithmetic. The appearance recipe
advances to v2. Legacy/browser and self-animation preparation remain independent.

Selected clips with no driven channels retain their timing. Unsupported native
binds expose a compatibility-preview diagnostic; direct native preparation still
refuses them. AWE's GLB metadata adapter preserves authored components when a
different clip drives the same node with full matrices, without manufacturing
components for matrix-only targets.

Checks use the normal 4 GiB admission, isolated serial compilers and Full analysis:

- `GrannyNativeRigAwePortable01`: locked full portable build at `ef6a2bc` /
  `a2a85c30`, 570 warnings and zero errors.
- `GrannyNativeRigAwePortable02`: changed Blender/AWE/test compilation at
  `b2cc32c` / `a234b63c`, respectively 109/0/16 warnings and zero errors.
  Unchanged reference hashes match the preceding full dependency build.
- `GrannyNativeRigAweTests02`: **162 passed, zero skipped**, covering retained
  native observations, synthetic raw rigs, absent clips, unsupported fallback,
  source ownership, legacy paths and actual GLB cross-clip replay.
- `GrannyNativeRigAweWindows01`: locked Windows Release, 755 warnings and zero
  errors; clean application source before/after. No changed-component findings.

The initial 126/127 test receipt remains. The original factory-zero fixture
incorrectly requested native admission for its comparison value; the repair
explicitly verifies refusal and compares both independent legacy preparations
through the same disclosed compatibility projection. Source fixtures, frozen
native observations and the geometry/pose assertions were not weakened.

Receipts and payload hashes are in canonical Shared's
`TestOutput/archive-waveform-20260914`. Its `docs/granny-numeric-curves.md`
records the local analytic certificate and native metadata policies. These checks
do not launch the current GUI or establish actor/portrait parity, native inverse
or weighted-vertex arithmetic, source-space/Y-up rounding, or other runtime
revisions. Standard GLB and Blender bounded conversion remains required;
explicit refusal of unbounded export does not complete conversion. Other
applications, platform/publish checks and the six-milestone program remain open.

## Typed Blender facing adoption

Tested adoption **76d1dc2** pins canonical Shared
**c7bb6e9660c2c54d2bd7eb0859ab018959314ad3**. New version-six Blender packages
construct ten typed billboard rules using saved stock constraints and simple
drivers, retaining source animation, pivot/anchor placement, explicit reflection,
cone fallback and near-camera fallback. Earlier package layouts retain their
existing behavior. Shared's native presentation also retains an unchanged
near-camera world and inherited correction exactly.

The shared real Blender 5.1.1 save/reopen check passes 195 matrix/geometry
observations across all ten constructions. Core passes 42 focused cases,
portable Blender 102 and importer Python 96. These are synthetic ideal-contract
checks, separate from game/engine parity and reflected-face culling.

AWE portable Release passes with 37 existing warnings, all **227** selected
model/CLI/Granny cases pass, and Windows GUI Release passes with zero warnings
or errors. The GUI was compiled, not launched. Receipts under canonical Shared
`TestOutput/archive-waveform-20260914/` are `TypedFacingAweBuild01`,
`TypedFacingAweTests01` and `TypedFacingAweGui01`. All checks used the default
4 GiB admission, isolated compilation, one node and existing restore assets.
No clean-publish or full migration claim is made. This adoption changes only
the submodule pin and documentation; application readers and commands remain
unchanged.

## Typed native billboard adoption

AWE now pins canonical Shared **f9b94be92a80929cf5485977395a794198784a3a**.
The existing native scene path applies declared facing after animation and inherited
parent presentation, including pivot/anchor placement and reflected transforms.
Inspection bounds, raster picking and culling use that same presentation. Legacy
billboards keep their existing behavior; camera-affected skins, sampled shear and
explicit authored-front skin culling remain unsupported with diagnostics.

Canonical Shared passes 229 selected Core cases and 109 native portable cases.
Its actual Windows GPU harness passes 15 rendering/inspection cases plus one
mounted lifecycle case, with all sources and graphics leases retired. This is
synthetic Shared renderer evidence, not new AWE reader or private-corpus parity.
Blender extended billboard lowering and game-specific mode adapters remain open.

Tested adoption **761a9a0** passes portable Release (37 existing warnings), all
**227** selected model-operation/CLI/Granny cases, and Windows GUI Release with
zero warnings/errors. The GUI build includes the pinned Direct3D12 project and
copies its renderer into the application output; the AWE GUI was not launched.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/`
`TypedBillboardAweBuild01`, `TypedBillboardAweTests01`, `TypedBillboardAweGui01`.
Default 4 GiB admission, isolated compilation and one node; existing restore
assets, no clean-publish or platform claim. All handles are terminal. No AWE
command, reader or runtime source was changed in this adoption.

## Clock, image alpha and billboard foundation adoption

AWE pins exact canonical Shared **1ce22298fd21420a20c5f2b2a558584d72f5a0af**.
This includes the verified signed-skin allowance, clock Part B, per-use Blender
PREMUL/CHANNEL_PACKED image ownership, and extended billboard declarations with
an ideal Core evaluator. The clock converter merges exactly matching certified
affine continuations, avoiding redundant tiny keys beside authored curve corners
while preserving real loop jumps, perceptible steps and error certificates.

AWE delegates package generation and result formatting to Shared and has no
package-version assumptions or runtime use of retired blend reason codes. Extended
facing declarations use package version 5 with explicit evaluationVersion 2/3/4;
existing declarations retain their existing version. No application adapter or
command contract changed. Actual extended billboard rendering remains incomplete
and its export limitations stay explicit. This is foundation adoption, not new
AWE reader/renderer fidelity.

Shared's focused Core, GLB, Blender and importer checks pass. At AWE **257bd4b**
with the exact pin above, `FacingFoundationAweBuild01` passes portable Release
(37 existing warnings), `FacingFoundationAweTests01` passes all **227** selected
model-operation/CLI/Granny cases without skips, and `FacingFoundationAweGui01`
passes Windows GUI Release. These checks use existing restore assets, default
4 GiB admission, isolated compilation and one node. Receipts are under canonical
Shared `TestOutput/archive-waveform-20260914/`.

All handles are terminal and source is released. The GUI was compiled, not launched;
no new interaction, rendered comparison, clean publish or platform result is claimed.
Bethesda's paused checkout and pin are unchanged. Remaining application migration
and original six-milestone/TB1–TB6 acceptance work continue.


## Scale-relative signed-skin adoption

AWE adopts exact Shared **e50a1d9d827e2a8c036c64dd67c1d6b1973e1c5a**, implemented in canonical Shared.
Both exporters compare animated signed-lane displacement with 2^-11 of the model's
rendered rest extent. GLB uses its default scene and triangle indices; Blender uses
its shown layers and authored polygon corners where present. Hidden geometry and
unused stored positions cannot inflate the allowance. Static displacement rules,
source weights, output geometry, and measured-error reporting remain intact.

Shared checks pass: Core **17**, GLB **25**, and Blender **62** selected cases.
The final Core and Blender builds have no changed-file diagnostics. Prepared
Bethesda source is preserved in **c246bcc**, with compatibility/framing repairs in
**b4f83c8** and test cleanup in **e50a1d9**. D1's confirmed blend policy wording is
also included. The original paused worktrees remain unchanged.

AWE source **f928978** passes portable Release with 14 existing warnings
(`SignedAllowanceAweBuild02`). The first build was interrupted without a result;
its partial log is preserved. `SignedAllowanceAweTests01` timed out before executing
at the default 4 GiB admission floor (about 2.2 GiB free). Model-operation tests and
GUI compilation remain pending. The previous native image-channel GUI build is
scoped to **7575c69 / 35fd68f**; no new GUI interaction, private-corpus, clean-publish
or platform acceptance is claimed. All handles are terminal; no limit was lowered.


## Current takeover adoption and waveform cleanup

AWE **0c6adb7** pins exact Shared
**f5db6e9d75b6d3c8c3f5187ef424847e47c8998f**. This includes Bethesda's coordinated
**9c2e84f** takeover and narrow cancellation/diagnostic fixes. The original
property-animation work is preserved in **c3ffc93**, completed in **add3684**,
and integrated with Squad conversion, clock repairs, native normals/readback,
explicit skin approximations, billboard phase 1 and display-space blending.
Framework changes are in canonical Shared; this checkout consumes its pinned code.

No consumer code used the retired `blend-graph` / `blend-out-of-bound` reasons,
constructed Blender manifests directly, or assumed a fixed package version.
Existing ASE/OMT/Granny readers still call shared operations and writers.
The new `renderState.blend.display` recipe needs no AWE-side schema copy.
These findings establish compatibility; they do not add property/Squad producers
or new game-format fidelity to AWE's readers.

AWE **6d3f5fe** removes its unused byte-array PCM waveform admission/parser.
Production already used the file factory and Shared `PcmWaveReader`. The retained
loop regression now checks the production path's complete sample order, frame
count, EOF and unchanged prepared-file bytes. No playback clock or UI owner changed.

Executed at **0c6adb7 / f5db6e9**, with existing restore assets, default 4 GiB
admission, isolated compilation and one build node:

- `TakeoverAweBuild02`: portable Release passes, 37 recorded warnings and zero errors.
- `TakeoverAweTests02`: **256 focused model/export/CLI/Granny/PCM-file cases pass**,
  zero failures or skips, including the migrated loop regression.
- `TakeoverAweGui01`: Windows GUI Release passes, zero warnings/errors; compiled,
  not launched.

Initial **b19149d / 9c2e84f** passed portable build and 227 model cases. Its four
additional diagnostics were repaired in canonical Shared: XML markup, a small
allocation and cancellation forwarding. At **0e69a1a** (runtime **f5db6e9**),
`TakeoverCleanupBlenderBuild01` passes with eight recorded warnings and
`TakeoverCleanupBlenderTests01` passes **116 affected display/package/clock/property
cases**. Remaining Shared warnings include existing source-generator diagnostics,
two test assertion-order warnings and a cached vulnerability-fetch failure.
Receipts are under canonical Shared `TestOutput/archive-waveform-20260914/`.
No full Shared or Blender integration suite was repeated for these narrow fixes;
Bethesda's earlier evidence retains its original source scope.

The GLB and Blender writers remain independent. Report conversion losses with
bounds, close clip gaps without dropping clips, approximate display-space blending,
retain derived playback windows and near-unit weight handling, and add no feature
flags. Bethesda retains phase-2 billboard work. D1, clock Part B tau, signed-lane
allowance and PREMUL decisions remain with the owner.

Actual new-pin GUI interaction, additional corpus/rendered parity, clean recursive
restore/publish and Linux/macOS acceptance remain open. All six milestones and
TB1–TB6 remain in scope. No other consumer pin, public push, new worktree or backup
was created by this adoption pass.


## Preceding matrix clock adoption

Adoption **05adb60** pins Shared **f94ecde2206fbc866725e934ebba33f175747fad**.
Native Blender export now retains the supported matrix selectors and full affine
components through composed clip/controller clocks and explicit playback windows.
Source conversion, clock error and bounded native tangent conversion share one
precision allowance. Adjacent clock boundary keys and their handles survive
actual Blender save/reopen. Application runtime remains fa19b8b; framework edits
are in canonical Shared, consumed here through the exact submodule commit.

Checks at **05adb60 / f94ecde**, with existing assets/default 4 GiB admission:

- `MatrixClockAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `MatrixClockAweTests01`: **227 focused model/CLI/Granny cases pass**, no failures/skips.
- `MatrixClockAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **541 portable Blender + 57 Core + 688 GLB/glTF cases**.
Actual Blender 5.1 save/reopen checks **30 matrix-clock poses** across clips 0→1→0,
including affine ancestry and rest restoration. Maximum observed local-matrix
error is 0.000000357627869 and source-unit world-vertex distance is
0.000000753945756. Existing saved unclocked-matrix and numeric-clock tests also
pass. Synthetic writer evidence does not establish additional application-reader,
private-corpus or native viewport parity.

Scoped failures and their repairs are retained in canonical Shared's
`docs/blender-native-animation.md`: inaccessible mapped knots, unrepresentable
native ordinates and Blender's destructive curve-update operation. Fidelity
limits and fixture content were not relaxed. Squad/property bindings and broader
native/GUI/platform/publish gates remain open; all six milestones and TB1–TB6
remain active. All handles are terminal, and Bethesda's stopped work is preserved.
No application GUI input, GPU capture, push, new checkout or backup occurred.

## Preceding numeric clock adoption

Adoption **141463a** pins Shared **fa6576ef90c1df4156bfc4479d4d41a559fe402f**,
including implementation **1f8a898** and argument-guard correction **5235a18**.
GLB and Blender execute one Core clock kernel; Blender now supports numeric
transform/Euler/morph clocks over explicit playback durations, retaining nested
Float32 mapping, raw quaternion components and source clock metadata. Prior
interpolation conversion and clock errors share one declared allowance.
Framework edits are in canonical Shared; application runtime remains fa19b8b.

Checks at **141463a / fa6576e**, with existing assets/default 4 GiB admission:

- `SharedClockAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `SharedClockAweTests01`: **227 focused model/CLI/Granny cases pass**, no failures/skips.
- `SharedClockAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **514 portable Blender + 39 Core + 688 GLB/glTF cases**.
Actual Blender 5.1 save/reopen checks **36 poses** across clips 0→1→0.
Maximum observed errors: 0.000062038274 degrees, 0.00000101327896 local-matrix
components, 0.0000011920929 source-unit world-vertex components. Certificates
and native fixture observations are separately scoped. Shared synthetic evidence
does not establish additional application-reader/private-corpus coverage.

Matrix clocks, Squad and property bindings remain outstanding, as do broader
native/GUI/platform/release gates. Missing clock durations and unsupported matrix
clocks retain established whole-clip omission for legacy clips and refusal for
unsupported typed collections. Two new tests initially assumed exceptions and
then an empty array; they now assert the established omitted animation field and
Dropped rows. Production omission policy is unchanged. Full receipts and limits
are in canonical Shared's `docs/blender-native-animation.md`.

All handles are terminal. Bethesda's paused checkout and other application pins
are preserved. No application GUI input, GPU capture, push or backup occurred.

## Preceding Gamebryo rotation adoption

Adoption **554299e** pins Shared **3fd9525faff9585dce74c4f3ed2374caa21ab9d1**,
including runtime **230fd5f**. Native Blender actions now retain source-signed
Gamebryo counter-warp through analytic component cubics, using Shared's measured
source controls and bounded normalization certificate. Authored signs, unit keys,
irregular times and nonunit keyed fallbacks remain unchanged. Framework changes
are only in canonical Shared; application runtime remains fa19b8b.

Checks at **554299e / 3fd9525**, with existing restore assets/default 4 GiB admission:

- `BlenderGamebryoAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderGamebryoAweTests01`: **227 model/CLI/Granny cases pass**, no failures/skips.
- `BlenderGamebryoAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **504 portable Blender cases** and **70 Core cases**. At unchanged
runtime **230fd5f**, actual Blender save/reopen compares **36 poses** across clips
0→1→0. Measured maxima: 0.0000879013769 degrees and 0.00000208616257 for both
local-matrix and source-unit world-vertex components. The analytic certificate
includes source Float32 sampling separately from stored-coefficient error; native
runtime arithmetic and geometry amplification require separate qualification.
This shared fixture is not additional application-reader/private-corpus coverage.

Squad, clock retiming, property channels and broader migration/release acceptance
remain open. All handles are terminal. Bethesda's paused worktree and other pins
are preserved. No application GUI input, GPU capture, public push or new backup.
Detailed scope and the test-only diagnostic-count correction are in canonical
Shared's `docs/blender-native-animation.md`.

## Preceding cubic and Hermite rotation adoption

Adoption **873b8c7** pins Shared **4aac8752519837883d8b54edac5c7121b124493b**,
including initial implementation **9358706**. Native Blender actions now preserve
cubic/Hermite quaternion coefficients and signs, using shared bounded norm
admission and the existing tangent conversion. Existing unit-key validation,
minimum cubic key count and component-TBC rotation rejection remain unchanged.
Framework changes are in canonical Shared; application runtime remains fa19b8b.

Checks at **873b8c7 / 4aac875**, using existing restore assets/default 4 GiB admission:

- `BlenderPolynomialAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderPolynomialAweTests01`: **227 model/CLI/Granny cases pass**, no failures/skips.
- `BlenderPolynomialAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **499 portable Blender and 65 focused Core cases**. Actual Blender
5.1 save/reopen passes **36 poses** across clips 0→1→0; measured maxima are
0.0000606600017 degrees, 0.0000012665987 local-matrix components and
0.00000166893005 source-unit vertex components. Coefficient certificates exclude
native evaluation/handle arithmetic and world-space amplification; measured
fixture qualification is separate. This adoption does not claim new reader or
private-corpus coverage. First-run fixture/contract corrections remain documented
in canonical Shared's `docs/blender-native-animation.md`.

Gamebryo/Squad, clocks, property channels and broader migration/release acceptance
remain open. All handles are terminal. Bethesda's paused worktree/pin remain
preserved. No application GUI input, GPU capture, public push or new backup.

## Preceding animated point-skin adoption

Adoption **f74b871** pins Shared **c0925319135b23c496436410eecaac6485c6da1c**,
including **9e3153f**. Animated point-indexed skins now preserve exact source point
correspondence, complete ordered skin lanes, morph positions and independent
corner seams. Sparse/unused point identities do not cause dense range allocations;
conflicting deformation refuses before legacy clip classification. Shared's format
catalog now describes native animation rather than its obsolete static-only state.
Framework edits occurred only in canonical Shared. Application runtime remains fa19b8b.

Checks at **f74b871 / c092531**, using existing restore assets/default 4 GiB admission:

- `BlenderPointAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderPointAweTests01`: **227 model/CLI/Granny cases pass**, no failures/skips.
- `BlenderPointAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **480 portable Blender and 37 Python importer cases**. Actual Blender
5.1 save/reopen preserves five used source points from seven split vertices, UV and
typed corner seams, exact skin-group correspondence, independent morph instances,
and **42 mesh pose observations** across clip order 0→1→0 within 0.003 source units.
The measured fixture includes affine binds and six positive influence lanes plus a
zero lane. It does not qualify arbitrary skin weights, renderer behavior or private
corpora. ASE/OMT readers retain point identity, but this shared synthetic skin fixture
does not claim application-reader coverage of point-indexed animated skins.

Ordinary quaternion cubic/Gamebryo/Squad, clocks, property tracks and broader reader,
renderer, platform and release work remain open. All six milestones and TB1–TB6
remain active. All handles are terminal. No application GUI input, GPU capture,
public push, backup or new checkout occurred. Bethesda's paused worktree/pin remain
preserved. Exact scope and historical failed receipts are in canonical Shared's
`docs/blender-native-animation.md`.

## Preceding shared B-spline writer adoption

Adoption **5b5997b** pins Shared **a2f28c114e13a164034a4f5d1161296ef39bc2f8**,
including runtime **7a366a9**. Core now owns the numeric B-spline component and
timeline conversion used by GLB and Blender. Native Blender supports transform,
Euler-axis and morph splines, retaining raw quaternion amplitudes/signs under
bounded normalization admission. Source descriptors and aggregate payload limits
remain enforced. Framework edits occurred only in canonical Shared; this main
application checkout adopts the exact commit. Application runtime remains fa19b8b.

Checks at **5b5997b / a2f28c1**, using existing restore assets/default 4 GiB admission:

- `BlenderSplineAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderSplineAweTests01`: **227 model/CLI/Granny cases pass**, no failures/skips.
- `BlenderSplineAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes **471 portable Blender, 30 Python importer, eight Core quaternion
admission and 299 affected Media regression cases**. Actual Blender 5.1 save/reopen
passes parented spline translation/scale/raw quaternion playback and clip order
1→2→1, with 21 pose samples compared against Core. Coefficient bounds exclude
native handle/evaluation arithmetic and world-space amplification; the saved-file
fixture supplies measured qualification within its explicit tolerances.

AWE's current Granny reader does not produce B-spline channels. This is writer
adoption and compatibility evidence, not new reader/corpus coverage. The preceding
registered Granny save/reopen test remains valid for its own TRS/affine fixture;
it was not rerun or relabeled as a spline-reader check. Ordinary quaternion
cubic/Gamebryo/Squad, clocks, point welding, property channels and broader native
reader/rendering fidelity remain open. All six milestones and TB1–TB6 remain active.
No application GUI input, GPU capture, public push, backup or new checkout occurred;
Bethesda's paused worktree/pin remain preserved. All handles are terminal.

## Preceding affine skin and matrix animation adoption

Adoption **d8e51d3** pins Shared **7f0ad6d858fe14994d8479c2ddeb5c43dacbabea**,
including runtime **5cce42f**. Native Blender actions now retain full affine binds,
nonuniform/negative/zero joint scale, matrix-only joints, local-matrix curves,
post-transform bases and explicit rest restoration across clips. A discovered
linked-mesh vertex-group duplication is repaired in Shared. All framework edits
occurred in canonical Shared; this main application checkout adopts the exact pin.
Application runtime source remains **fa19b8b**.

Checks at **d8e51d3 / 7f0ad6d**, using existing restore assets and default 4 GiB admission:

- `BlenderAffineAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderAffineAweTests01`: **227 model/CLI/Granny cases pass**, zero failures/skips.
- `BlenderAffineAweHeadless01`: actual registered `awt.gr2` reader plus registered
  conversion operation saves and reopens a Blender file. Seven time samples match
  Core deformation, including backward sampling; source/companion occurrence,
  provenance and borrowed-input ownership are checked.
- `BlenderAffineAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

The new reader integration case is committed as **d14be8a**. It contains a matrix-only
scale/shear child and affine inverse bind with ordinary TRS animation; it does not
claim full animated-matrix Granny corpus coverage. Shared separately passes 456
portable Blender, 27 Python and 12 Core matrix cases. Actual saved-file checks cover
matrix RNA indexing/composition and three full-affine skin fixtures, plus preceding
numeric/quaternion checks. The matrix coefficient certificate qualifies storage,
not arbitrary engine arithmetic or world-position error. See canonical
`docs/blender-native-animation.md` for exact bounds, preserved failures and receipts.

Quaternion cubic/Gamebryo/Squad, B-spline, controller clocks, point welding,
property tracks and broader native viewport/reader/corpus fidelity remain open.
All six milestones and TB1–TB6 remain active. All build/test handles are terminal.
No application GUI input, GPU capture, clean publish, public push, backup or new
checkout occurred. Bethesda's paused worktree and pin remain preserved.

## Preceding native Blender quaternion and skin adoption

Adoption **9184a68** pins Shared **9d1b9f00cf3852f207ed713b4172cbc49401da8f**,
including runtime **005a4a8**. Ordinary quaternion animation now becomes editable
native Blender component curves with the documented 0.1-degree certificate.
The qualified skin profile includes rigid inverse binds and joint-local identity,
complete normalized lanes, independent morph placements and unit-scale joint
ancestry. Shared source was edited only in its canonical repository; application
runtime remains **fa19b8b**.

Checks at **9184a68 / 9d1b9f0**, using existing restore assets and default 4 GiB admission:

- `BlenderQuaternionAweBuild01`: portable Release passes (47 existing warnings, zero errors).
- `BlenderQuaternionAweTests01`: **207 focused model/CLI cases pass**, zero failures/skips.
- `BlenderQuaternionAweGui01`: Windows GUI Release passes (zero warnings/errors), compiled but not launched.

Shared passes 443 portable Blender, 12 Python importer and 11 Core conversion
cases. Actual Blender 5.1 background save/reopen compares 30 evaluated meshes
for each of the two bind modes; the preceding numeric case also passes. A test
oracle correction for joint-local identity preserves the exported source. See
canonical `docs/blender-native-animation.md` for the exact profile and receipts.

This does not qualify arbitrary AWE reader/corpus skins or complete migration.
Quaternion cubic/Gamebryo/Squad, B-splines, clocks, animated inherited scale,
nonrigid binds, point welding and other outstanding source behavior remain open.
All handles are terminal. No application GUI input, GPU capture, clean publish,
public push, backup or new checkout. Bethesda's paused worktree/pin remains intact.

## Preceding native Blender numeric animation adoption

Adoption **406e2df** pins Shared **80f3a8cb9e3d1191d77a13acdf33e843c96a2e17**.
The independent Blender writer now imports complete unclocked rigid translation,
scale, independent XYZ Euler and morph clips as native editable actions. Source
track identity, inactive clips, rest components and independent mesh-instance morph
weights survive. GLB reuses the new Core Hermite/TBC conversion. Shared code was
edited only in its canonical repository; application runtime remains **fa19b8b**.

Checks at **406e2df / 80f3a8c**, using existing restore assets and the default 4 GiB gate:

- `BlenderNumericAweBuild01`: portable Release passes (47 warnings, zero errors).
- `BlenderNumericAweTests01`: **207 focused model/CLI cases pass**, zero failures/skips.
- `BlenderNumericAweGui01`: Windows GUI Release passes (zero warnings/errors).

Shared separately passes 431 Blender, seven Python importer, 11 Core and 71 affected
GLB cases. An explicit Blender 5.1 background save/reopen test checks 24 evaluated
observations, eight persistent actions, Euler winding, clip switching and independent
morph instances. This is synthetic writer evidence and consumer compatibility,
not complete AWE reader/corpus or rendered fidelity. Quaternion/Squad, B-spline,
controller clocks, matrix/property and posed-skin Blender paths remain outstanding.
See canonical `docs/blender-native-animation.md` for exact supported scope.

All handles are terminal. No application GUI launch/input, GPU capture, clean
restore/publish, public push, backup or new checkout occurred. Bethesda's paused
worktree/pin and the other consumers remain preserved.

## Preceding Euler rotation export adoption

Main AWE **0dec9df** pins Shared **52aa148223b604d74a52434406400b51e7435f46**,
including Euler runtime **c2910b7** and the signed-source-time repair. The shared
GLB writer now retains independent XYZ curves, complete windings, source metadata
and controller clocks through bounded quaternion output. Existing material/scalar
and native property implementations remain included. Application runtime remains
**fa19b8b**; Shared implementation was edited in its canonical repository.

Checks at **0dec9df / 52aa148**, using existing restore assets and the default 4 GiB gate:

- `EulerExportAweBuild01`: portable Release passes, 47 warnings, zero errors.
- `EulerExportAweTests01`: **1,567 selected cases pass**, zero failures;
  132 explicit corpus cases excluded.
- `EulerExportAweGui01`: Windows GUI Release passes, zero warnings/errors.

Shared separately passes **635 Models/SharpGLTF cases**. All handles are terminal.
No GUI launch/input, GPU capture, clean restore/publish or platform-release check
occurred. The angular certificate states its MathF runtime premise explicitly;
this pin does not establish every reader or every platform's fidelity. See
canonical `docs/scene-euler-export.md`. Other consumers and Bethesda's preserved
checkout/pin remain unchanged. Squad and Blender writer integration remain open.

## Preceding source-material and texture-transform export adoption

Main AWE **f8a3f03** pins Shared **cb02e3b7f2f87537afcdc0fc044f150d8bc9288e**,
including runtime **bc54406**. Shared GLB export now includes independently timed
emission color/strength, specular color and exact source-layer UV transforms.
Admitted source factors preserve texture tints and replacement equations. Static
material conversion, source occurrence identities, rest values, clocks and explicit
refusals remain intact. Native admission reuses the extracted equation parser with
its existing narrower guards. This does not claim every AWE reader supplies all tracks.

Checks at **f8a3f03 / cb02e3b**, using existing restore assets and the default 4 GiB gate:

- `ExtendedPropertiesAweBuild01`: portable Release passes, 47 warnings, zero errors.
- `ExtendedPropertiesAweTests01`: **1,567 selected cases pass**, zero failures;
  132 explicit corpus cases excluded.
- `ExtendedPropertiesAweGui01`: Windows GUI Release passes, zero warnings/errors.
- Portable output's `notices/SharpGLTF.Core/PATCH.json` matches the pinned manifest,
  SHA256 `68d999a0148facc0e623a92fc0058c56f3779714c4469c94f830eed35f3f9ddf`.

Shared separately passes 618 Models/SharpGLTF, 21 Core material and 92 native
material cases. All handles are terminal. No GUI launch/input, GPU capture, clean
restore/publish or platform-release check occurred. Other application pins and the
paused Bethesda worktree remain unchanged. Implementation was edited in canonical
Shared, then adopted by exact gitlink; application runtime remains **fa19b8b**.

See canonical `docs/scene-material-property-export.md` for bounded numeric
conversion, source-layer/lighting admission and outstanding writer/visual fidelity.

## Preceding ordinary color/alpha export adoption

Main AWE **2e691c9** pins Shared **ba8c92f32978cc0d426abe66b171b7fa0c9ee190**,
including runtime **e30f175**. The shared GLB writer now exports independently timed
ordinary material color and alpha through required `KHR_animation_pointer` channels.
It reuses numeric curve/clock lowering and the same packing implementation as scalar
morph export. Source-backed/baked material factors and unsupported property kinds
still refuse; this pin does not imply that every AWE reader produces these tracks.
Application runtime source remains **fa19b8b**; implementation was edited in canonical
Shared and adopted by exact gitlink.

Checks at **2e691c9 / ba8c92f**, using existing restore assets and the default 4 GiB gate:

- `MaterialPointersAweBuild01`: portable Release passes, 47 warnings, zero errors.
- `MaterialPointersAweTests01`: **1,567 selected cases pass**, zero failures;
  132 explicit corpus cases excluded.
- `MaterialPointersAweGui01`: Windows GUI Release passes, zero warnings/errors.
- Portable build output contains the updated SharpGLTF notice and combined patch;
  its `PATCH.json` SHA256 matches the pinned source manifest.

Shared separately passes **572 Models/SharpGLTF cases**. All run handles are terminal.
No GUI launch/input, GPU pixel capture, clean restore/publish or platform-release
check was performed. The canonical `docs/scene-material-property-export.md` records
source, range, clock, allocation and unsupported-feature boundaries. Earlier native
and scalar-export receipts below retain their original source scope.

## Preceding native property adoption

Main AWE **6e0f9e6** pins Shared **bdefa6072a9f82d25d6ccb57b0c678052a76100d**,
including native property runtime **633e89f** and its lighting-admission repair.
The actual shared renderer consumes sampled base color, alpha, lit emission,
PBR specular color, admitted texture-layer transforms and inherited visibility.
Source occurrence identities and current pose-pair ownership remain intact.
Unsupported ambient, source shading/layer programs and raster state still refuse.
Application runtime source remains **fa19b8b**; no submodule implementation was edited.

Checks at **6e0f9e6 / bdefa60**, using existing restore assets and the default 4 GiB gate:

- `NativePropertiesAweBuild02`: portable Release passes, 24 warnings, zero errors.
- `NativePropertiesAweTests02`: **1,567 selected cases pass**, zero failures;
  132 explicit corpus cases excluded.
- `NativePropertiesAweGui01`: Windows GUI Release passes, 22 dependency warnings,
  zero errors. This compiles the production `SceneRenderer` and geometry-upload path.

No changed-file warning was emitted. Warning totals reflect different incremental
rebuild scopes; they are not comparative censuses. The preceding **6219679 / 633e89f**
also passed portable Release and the same selected tests (`NativePropertiesAweBuild01`
and `NativePropertiesAweTests01`). GUI input and GPU pixel capture were not performed;
rendered fidelity, reader coverage and release/platform acceptance remain open.
Exact implementation and source-admission limits are in canonical Shared's
`docs/native-animated-properties.md`. Other application pins remain unchanged.

## Preceding numeric spline adoption

Main AWE **03fb56d** pins Shared **0d3a9a52d3398f69e3c1f736b9f9ae1f96d312df**,
including numeric B-spline runtime **02be711**. The shared GLB writer now converts
independent scalar morph B-splines of degrees zero through three, including compact
controls and original controller clocks. Analytic conversion bounds and existing
packing/allocation limits apply; unsupported precision still refuses publication.
AWE application implementation remains **fa19b8b**. This changes the exact pinned
dependency and does not claim that all AWE readers emit every new track type.

Checks at **03fb56d / 0d3a9a5**, through the unchanged 4 GiB coordinator:

- `NumericSplineAweBuild01`: portable Release passes, 46 warnings and zero errors.
- `NumericSplineAweTests01`: **1,567 passed**, zero failures; 132 explicit corpus
  cases excluded. Mesh, Granny, scene/map, model operation and CLI classes retain
  the same selected coverage as the previous adoption below.
- `NumericSplineAweGui01`: Windows GUI Release passes, zero warnings and errors.

These used existing restore assets; the GUI was compiled, not launched. Native
property updates, Euler/property/Squad writer integration, excluded corpus checks,
clean restore/publish and platform acceptance remain open. Other application pins
and Bethesda's preserved worktree were not changed.

## Previous scalar-target adoption

September 26, 2026. Previous AWE adoption **65c071d** pins Shared
**b68090126a053c10fb61e21f09f2b572ad3be60a**, superseding `b288b59`.
Application implementation remains **fa19b8b**; this adoption changes the exact
Shared dependency, without editing the submodule's source.

The pin includes numeric curve contracts, Euler/individual-morph and typed property
pose outputs, PC Float32 Gamebryo Squad sampling and independent scalar morph GLB
lowering. Existing AWE scene readers and operations continue using the same shared
services. It does not claim that AWE readers emit all new track types or that the
native renderer consumes animated material properties.

Checks at **65c071d / b680901**, through the unchanged 4 GiB coordinator:

- `MorphTargetAweBuild01`: portable Release passes, 46 warnings and zero errors.
  No changed Shared morph/clock-file diagnostic was emitted.
- `MorphTargetAweTests01`: **1,567 passed**, zero failures; 132 explicit corpus
  cases excluded. The selected mesh, Granny, scene/map, model operation and CLI
  classes exercise existing animation, export and inspection behavior.
- `MorphTargetAweGui01`: Windows GUI Release passes, zero warnings and errors.

Receipts are in canonical Shared's `TestOutput/archive-waveform-20260914`.
The checks used existing restore assets and did not launch the application.
Native interaction, clean recursive restore/publish, excluded fixtures and platform
acceptance remain open. Other application pins were not changed.

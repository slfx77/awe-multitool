# Repairing Granny animation conversion to glTF and Blender in AWE Multitool

**Start with the saved-file fidelity row.** On the *Lights, Camera, Pants!* Reporter idle,
the AWE reader follows the game DLL closely. The GLB writer loses the curvature of
the right forearm's motion between two keys. At the midpoint the saved GLB puts a vertex
**943.849 mm** from the DLL reference at the export's assumed scale. The direct Blender
writer already passes the sampled animation-position test for this clip. Its worst
distance from the AWE source was **0.148083 mm**, within the **0.5 mm** limit.

This guide covers the three Granny DLL revisions found in seven AWE PC builds on
2026-11-24. Use the [report rows](#reading-a-degraded-report) to identify the failing
feature, the [repair and regression tests](#repairing-the-writers) to change the
appropriate writer, and the [reproduction commands](#reproduction-and-evidence) to
check a candidate against the recorded case.

## Reading a Degraded report

`mesh convert` can successfully publish a file with a `Degraded` feature. Open the
external JSON report and inspect `items[].fidelity.rows[]`. Each row gives a target,
feature, outcome, reason and explanation. In a GLB the embedded fidelity metadata
contains the plan written before readback. The external report contains the measured
result. The Reporter model and clip produced these rows.

| Output and reason code | Reporter result | What to investigate |
| --- | --- | --- |
| GLB · `animation.saved-pose-exceeded` | **Degraded.** Vertex 387 exceeds 0.5 mm at 1.4229493 s. | Compare the saved standard animation channels with the source at the neighboring keys and inside that interval. |
| GLB · `granny2.static-normal-length` | **Degraded.** The bound for the change from raw normal length to unit length is about 3.32 × 10⁻⁷ against a zero allowance. | Treat normal amplitude as its own feature. Adding animation keys cannot preserve raw normal length in a consumer that normalizes normals. |
| Blender · `direct-geometry-position-sampled` | **Approximated, within limit.** The largest animated-position error is at vertex 111, 0.5082914 s. | Use the direct `.blend` as a positive regression case and retain Blender's independent saved-file readback. |
| Blender · `direct-geometry-rest-position-unmeasured` | **Degraded**, one rest row. | Measure the true rest mesh with clip playback disabled. Frame zero can already be animated. |
| Blender · `direct-geometry-normal-unmeasured` and `direct-geometry-normal-amplitude-unmeasured` | **Degraded**, two rows each, for rest and clip. | Measure normal direction and raw length separately for both phases. Define how zero-length normals are counted before computing angles. |

Those are the two GLB and five Blender `Degraded` rows for this model. Other assets
can report different reasons. Record the model, selected clip, format, scale, target
and reason code before grouping failures. [Reporter GLB report](../TestOutput/foundation-reporter-20261124/reporter-glb.json)
and [Reporter Blender report](../TestOutput/foundation-reporter-20261124/reporter-blend.json).

## Runtime identity

| Runtime | PC games with byte-identical DLLs | SHA-256 |
| --- | --- | --- |
| Granny 1.2b | Jimmy Neutron vs. Jimmy Negatron, Employee of the Month | `d1b4b5912c7e32d354157a0d510a6af0728e7e3e7665bd637e5387d884c9f4dc` |
| Granny 2.1.0.5 | Battle for Bikini Bottom, Scooby-Doo 2 | `befa33fb43f03c6d0b9cbb302bfd7eb7efa2ba8ec682f75f63ac5cd03653570d` |
| Granny 2.4.0.10 | The SpongeBob SquarePants Movie, Lights Camera Pants, Nighty Nightmare | `bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33` |

All five Granny 2 game executables import controlled playback, model clock setting,
local pose sampling, world pose building, composite palette access and vertex deformation.
Those imports identify where to take measurements. Each game's choices of clip, speed,
looping and transitions still require evidence from that game.

## What the samplers compute

For the inspected Granny 2 degree-zero kernel, the output is the selected control. The
degree-one kernel linearly blends two controls component by component. The degree-two
kernel blends three controls with weights derived from the surrounding four knot times.
For strictly increasing interior knots, let `i` be the selected upper knot, `t` the
sample time, `k` the knot times and `P` the controls. The following is the real-number
form of the recovered arithmetic. Exact emulation also depends on instruction order,
x87 precision and the points where intermediate values are stored.

```text
u = (t - k[i-1]) / (k[i]   - k[i-1])
v = (t - k[i-2]) / (k[i]   - k[i-2])
w = (t - k[i-1]) / (k[i+1] - k[i-1])
s = (u + v) - v*u
P(t) = (1-s)*P[i-2] + (s-w*u)*P[i-1] + (w*u)*P[i]
```

The normalized four-component kernels (`1x4n`, `2x4n`) apply one correction to the
blended quaternion, `q' = q * (3 - dot(q,q)) / 2`. The result can have nonunit length.
For the degree-one probe, the two controls were `(0,0,0,1)` and
`(0,0,sqrt(3)/2,0.5)`. Both DLLs returned `(0,0,0.236803815,0.95703125)` at one
quarter of the interval. Core glTF recommends spherical interpolation for a LINEAR
rotation channel. Simply copying Granny keys can therefore change between-key motion.
[glTF animation sampler specification](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html#animation-sampler-interpolation)

An independent x86 probe supplied three Cartesian basis controls and the knots
`[0, .25, 1, 2]`. At `t=.5`, both DLLs returned quadratic weights within
`2.28e-8` of `[1/3, 13/21, 1/21]`. On the same interval, a signed 3×3 scale/shear
fixture matched all nine weighted components within `7.10e-8` in each DLL.
On a strictly increasing test array,
the public knot search returned the index of the equal interior knot at both
`.25` and `1`, and advanced immediately after each. These probes exercise
individual exports. Boundary padding, sign alignment, missing tracks, controller
finalization, hierarchy and skinning also affect the pose seen by the game.
[Qualified LCP quaternion implementation](../shared/Multitool.Shared/src/Slfx77.Multitool.Core/Models/SceneGranny2QuaternionSampler.cs)

For Granny 1.2b, REA recovered the raw component sampler, transform composition and
world construction. Quaternion correction occurs at distinct stages. A direct native
probe compared the type-one track sampler to the compiled Shared evaluator under
x87 PC53. All 624 Float32 components matched bit for bit across degrees 0–2 and 13
clocks per degree, including exact knots and signed scale/shear. On three shipped
clips (`jimmyidle.grn`, `jimmyscratch.grn`, `SB_Idle1.grn`), the same comparison
matched all 34,432 components at 2,152 track/time pairs across 124 tracks. It used
the union of the component knot times and within-channel midpoints on each track.
These runs exercised the component sampler before binding and skinning.
Earlier public bone-state tests separately
cover selected world transforms and quadratic scale/shear, including its terminal
interval of last knot minus first knot.
[Granny 1 arithmetic](../shared/Multitool.Shared/docs/granny-numeric-curves.md)
and [public scale/shear measurements](granny1-quadratic-scale-shear.md).

## Battle for Bikini Bottom against the original 2.1 DLL

The replay bound `SB_Idle1.GR2` to `SB_Model.GR2` using the BFBB DLL's public
controlled-animation API. The DLL's own type descriptors and member-size API
established the model, animation and bone layout for the probe. The selected
control used a loop count of one, identity actor placement, PC53 binding and PC24
sampling. The DLL confirmed unit weight and speed at each clock. It was sampled
at 0, 0.125, 0.5, 1, 1.5 and 1.9 seconds and then
sought back to 0.5 and 0. Both repeated poses matched the earlier samples.

The AWE reader uses a source policy qualified against 2.4. Comparing its
world and skin-composite matrices to the original 2.1 matrices after applying
AWE's outer presentation transform covered 59 bones and 15,104 Float32 matrix
entries including the repeats. The largest world bone-origin distance was
0.00001723 source units. The largest difference in a composite's translation
was approximately 0.000052265 source units. The maximum absolute difference in a 3×3 linear
coefficient was 0.000000358. These are pose measurements for one BFBB idle.
Deformation of a saved BFBB export and Scooby-Doo's controller choices remain
unmeasured. [Existing BFBB binding evidence](granny2-idle-evidence.md).

## Reporter idle against the original 2.4 DLL

The replay bound `reporter_idle1.GR2` to `reporter_model.GR2` with PC53 binding,
PC24 sampling, a single noncycling control and identity actor placement. It read
the DLL's world and skin-composite matrices for all 42 bones. An independent
reader evaluated the saved GLB's standard animation channels. Both palettes were
applied to the same 1,395 emitted vertex positions and weights, in the same output
basis, isolating the error due to the pose. This comparison used the DLL's
composite matrices and an independent vertex calculation. The native mesh
deformer and animated normals remain outside this measurement.

| Clock (seconds) | Location in the saved GLB | Maximum vertex distance, GLB vs. DLL, in output units |
| ---: | --- | ---: |
| 1.407331 | Key before | 0.000022930 |
| 1.4229493 | Midpoint | 0.943848773 |
| 1.4385678 | Key after | 0.000030079 |

Vertex 387 is fully weighted to the right forearm. Its source rotation has degree
two and 130 controls. The saved GLB's arm and forearm transform nodes (78 and 79)
use LINEAR interpolation for rotation, scale and translation. The maximum measured
distance between the managed GR2 reader and the DLL was about 0.000043747 units
at the middle clock and 0.000060017 across all 12 distinct clocks. The large
error appears in playback of the saved GLB between the keys. The GLB SHA-256 was
`7e6b9ab89d4658d9ad1839d02060bd8bc7552636d1d1e0dd141bc88771b25c1a`.

The existing writer report independently marked that GLB **Degraded** at the same
vertex and clock, with 943.850 mm against a 0.5 mm threshold over 5,759,955 sampled
vertex positions. Its unit setting was one meter per output unit. That setting
determines the millimeter figures and does not establish the character's physical
size in the game. The saved Blender file's own readback measured 0.148083 mm worst
animated-position error against the managed source at the keys and 32 equal steps
between adjacent keys. Both are sampled measurements for the identified files.

## Repairing the writers

### glTF and GLB animation

In the inspected Shared checkout (`29b7c147`), `ModelGltfGrannySrtAnimation.Plan`
calls `ModelGltfGranny2AnimationInput.Prepare` with `null` for additional sample times.
That path samples the ends of the native knot-selection windows. Its channel builder
then emits ordinary rotation, translation and scale for the joint and its transform
helper. On Reporter, those keys reproduce the end poses closely, but the player's
interpolation crosses the inside of the source curve. The writer's saved-pose check
detects the resulting vertex error before publication. [Plan and emitted channels](../shared/Multitool.Shared/src/Slfx77.Multitool.Media/Models/ModelGltfGrannySrtAnimation.cs),
[candidate sample times](../shared/Multitool.Shared/src/Slfx77.Multitool.Media/Models/ModelGltfGranny2AnimationInput.cs)
and [saved GLB readback](../shared/Multitool.Shared/src/Slfx77.Multitool.Media/Models/ModelGlbSavedPoseAcceptance.cs).

**Start with adaptive linear keys for ordinary players.** Add interior `LINEAR`
keys where the emitted motion exceeds the position budget. The existing sampler accepts extra
output times. Start with the original keys, evaluate intermediate source poses
and candidate glTF poses, and measure the skinned vertices in the same space.
Subdivide the failing spans, resample the affected transforms and rebuild both
halves of any factored transform. An ancestor can move a vertex even when that
vertex is weighted to a single descendant. Use independent check times as well
as the inserted times, preserve discontinuities, and keep existing work and
memory limits. Then write and reopen the candidate. [Shared sampling and refinement](../shared/Multitool.Shared/src/Slfx77.Multitool.Core/Models/Export/SceneGranny2AnimationSampling.cs).

A second option for eligible smooth tracks is glTF `CUBICSPLINE`. For translation,
encode each quadratic span as Hermite endpoint values and per-second derivatives.
For a quadratic quaternion blend, the prototype multiplies the component polynomial
by a positive linear scalar chosen to give both endpoints unit length. This preserves
rotation direction throughout the span and gives a cubic that can be stored with
its tangents. Verify that the blend stays nonzero, keep quaternion signs consistent
across adjoining spans, and check the resulting hierarchy and skinned mesh. Native
quaternion amplitude and signed scale/shear can also affect geometry. Test each
intended consumer's handling of tangents, including importing the GLB into Blender
if that is part of the workflow. Direct `.blend` export has a different writer.
[glTF animation interpolation rules](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html#appendix-c-animation-sampler-interpolation-modes).

| Reporter simulation | Sampled result at the baseline scale | Cost on this clip |
| --- | --- | --- |
| Adaptive `LINEAR` with a 0.4 mm refinement target | 0.3992 mm worst position error | 1,919 keys per animated channel |
| Span-derived `CUBICSPLINE` with explicit tangents | 0.0265 mm with double-precision evaluation, 0.0680 mm with Float32 matrix products on the saved side | 1,886 keys total across 14 rotation channels and one translation channel |

These numbers come from a Python simulation with Float32 key storage and the
Reporter's retained curves. They justify testing both encodings. Production
acceptance still requires serializing the actual output and replaying it.
[Simulation results](../../Multitool.Shared/TestOutput/lane-c-20261123/s9-glb-lowering/s7_simulate_fix.out.txt)
and [prototype implementation](../../Multitool.Shared/TestOutput/lane-c-20261123/s9-glb-lowering/s7_simulate_fix.py).

### Direct Blender export

Preserve Reporter's passing animated positions while addressing the five
unmeasured rows. In the reopened `.blend`, evaluate the armature and mesh at rest
with the action disabled, then restore the action and sample the clip. Use the
same vertex or face-corner correspondence, coordinate basis and output scale as
the source. Compare normal direction in a common space with an angular metric,
and raw normal length with a separate length metric. Track zero or undefined
normals explicitly. Where Blender's representation discards original amplitude,
report that loss. Assign each fidelity row the result of its own measurement.
[Blender fidelity row definitions](../shared/Multitool.Shared/src/Slfx77.Multitool.Media.Blender/BlendSavedPoseRows.cs),
[saved-pose acceptance](../shared/Multitool.Shared/src/Slfx77.Multitool.Media.Blender/BlendSavedPoseAcceptance.cs)
and [Blender mesh sampling](../shared/Multitool.Shared/src/Slfx77.Multitool.Media.Blender/Python/sample_saved_pose.py).

### Regression criteria

1. **Source playback.** Re-run the Granny 1 component probes, the 59-bone BFBB
   pose comparison and the Reporter DLL replay when shared evaluation changes.
   Keep the DLL revision, control settings and unit conversion with each result.
2. **Saved Reporter GLB.** Require the standard channels to stay within 0.5 mm
   of the source on the writer's whole-clip scan at the baseline scale. Check
   vertex 387 at 1.407331, 1.4229493 and 1.4385678 seconds against the DLL
   reference as well. Record the new maximum across all vertices, even if it
   moves to a different bone or time. Expect the position reason to change to
   `animation.saved-pose-measured` when the scan passes.
3. **Saved Blender file.** Reopen the file in Blender and keep animated positions
   within 0.5 mm. Exercise true rest and both normal metrics with their own
   fixtures and tolerances. Count any remaining `Degraded` rows by reason.
4. **Broader coverage.** Exercise the chosen encoding with nonuniform knots,
   exact boundaries, constant or missing components, signed shear and a moving
   parent. Include each supported runtime and controller mode before extending
   the claim to other games or clips. Keep an over-budget fixture that must
   still report `Degraded`. [GLB saved-pose tests](../shared/Multitool.Shared/tests/Slfx77.Multitool.Media.Tests/Models/ModelGlbSavedPoseAcceptanceTests.cs)
   and [Blender saved-pose tests](../shared/Multitool.Shared/tests/Slfx77.Multitool.Media.Blender.Tests/BlendSavedPoseAcceptanceTests.cs).

## When an accuracy guarantee is justified

A position guarantee for a clip can say that every skinned vertex in the saved file
stays within a specified distance of the reference at every supported playback time.
It needs a named DLL, controller policy, destination playback semantics, coordinate
scale and metric. Source agreement can be checked progressively at local components,
world transforms and skin palettes. Retaining the original controls permits a
Granny-aware reader to replay them. For an ordinary glTF consumer the standard
animation channels determine the motion. The destination check must read the saved
artifact and include knot boundaries, between-key motion and any supported loop seam.

For a whole-interval claim, bound the maximum error over each interval, or exhaust
the clocks if the contract explicitly defines a finite clock set. A dense scan gives
a maximum over its sample set. Intervals exceeding tolerance can be subdivided and
retested. If the bound remains above tolerance or cannot be established, report the
measured error or the unresolved interval. The current GLB writer can publish a file
with a Degraded fidelity row. Animated normals, blended controllers and nonzero root
motion would each need an explicit metric or playback contract to qualify.
[Saved GLB acceptance](../shared/Multitool.Shared/src/Slfx77.Multitool.Media/Models/ModelGlbSavedPoseAcceptance.cs)
and [controller scope](granny2-native-placement-binding.md).

## Reproduction and evidence

### Export the Reporter clip through the normal CLI

From the AWE repository root in PowerShell, run the following with a local game
corpus and a development build. The clip path is relative to the retained game
source root. One meter per source unit reproduces the report's assumed scale.
Each run writes to a fresh temporary directory so the original baseline stays
available for comparison. The tested direct Granny Blender route requires Blender
5.1.1 build `b70da489d7f4`. Selecting the installed 5.3 executable returns
`Unsupported` before saved-pose measurement. Use the qualified install for
the conversion process. The path below is the one in this workspace.

```powershell
$game = Join-Path $PWD 'Sample/Builds/SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)/DATA1'
$model = Join-Path $game 'Models/NewsReporter/reporter_model.GR2'
$clip = './Models/NewsReporter/reporter_idle1.GR2'
$app = 'src/AweMultitool/bin/development/Release/net10.0/AweMultitool.dll'
$out = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))).FullName
$blenderDir = 'C:\dev\Tools\Blender5.1.1\blender-5.1.1-windows-x64'
$env:PATH = $blenderDir + [IO.Path]::PathSeparator + $env:PATH

foreach ($format in 'glb', 'blend') {
    $report = Join-Path $out "reporter-$format.json"
    dotnet $app mesh convert $model (Join-Path $out "reporter.$format") --format $format `
        --source-root $game --granny-animation-source $clip --source-meters-per-unit 1 --report $report
    if ($LASTEXITCODE -ne 0) { throw "Conversion failed for $format" }
    $rows = (Get-Content -LiteralPath $report -Raw | ConvertFrom-Json).items[0].fidelity.rows
    $rows | Where-Object { $_.outcome -eq 'Degraded' -or $_.reasonCode -in 'animation.saved-pose-measured','direct-geometry-position-sampled' } |
        Select-Object featureId, reasonCode, outcome, bounds
}
$out
```

### Replay the DLL comparisons

The local evidence directory is `TestOutput/granny-playback-rea-962ed16659/`.
It contains the REA evidence bundles, the x86 spline probe and its output for each
Granny 2 revision, and the Granny 1, BFBB and Reporter reproducers. Compile
`SplineProbe.cs` with the Windows .NET Framework x86 C# compiler using
`/unsafe /platform:x86`, then run it once per game-supplied Granny 2 DLL using
the absolute DLL path as its sole argument. The original writer reports and saved
files are in `TestOutput/foundation-reporter-20261124/`.

| Replay from the AWE repository root | Reference output |
| --- | --- |
| `pwsh -File ./TestOutput/granny-playback-rea-962ed16659/Granny1/Run.ps1` | [Bitwise component comparisons](../TestOutput/granny-playback-rea-962ed16659/Granny1/run.txt) |
| `pwsh -File ./TestOutput/granny-playback-rea-962ed16659/BFBB/Replay.ps1` | [World and skin-composite matrices compared](../TestOutput/granny-playback-rea-962ed16659/BFBB/comparison.json) |
| `pwsh -File ./TestOutput/granny-playback-rea-962ed16659/Reporter/Replay.ps1` | [Per-clock maximum and RMS errors](../TestOutput/granny-playback-rea-962ed16659/Reporter/comparison.json) |

The local replay scripts and receipts live under ignored `TestOutput` directories.
The Reporter replay pins the original GLB hash. To test a repaired GLB, keep the
baseline replay, export a new artifact, and run the equivalent comparison with the
new artifact and its recorded hash. The baseline Python reader is specific to the
recorded output and handles its LINEAR channels. A cubic candidate needs
a reader that evaluates the emitted tangents. [Reporter replay prerequisites and scope](../TestOutput/granny-playback-rea-962ed16659/Reporter/README.md).

| Static evidence | REA record |
| --- | --- |
| 1.2b raw sampler at `0x1001fd10`, composition at `0x10021b90`, world construction at `0x100220b0` | `ev_bc005afd455cc19a2c9b7750f32ab086622742e72e54ecce231b21ef1c319b1c` |
| 2.1 public exports to kernel bodies | `ev_45ceb8b1954db39c7225d86c84a29ae612bd305df081186eb135900370237a6b` |
| 2.1 spline kernels, knot selection and pose routines | `ev_8cb6d28a8086fdbcdec83f74e3cb48f28f77e2c39439d0dd1af44074d3cc67f1` |
| 2.4 public exports to kernel bodies | `ev_b6f456837d378ca82e5addf461cbf1e9c43679152e9e15139453101918bbc765` |
| 2.4 spline kernels, knot selection and pose routines | `ev_b97faa2128dedc2d0bed25287b07c16803c554f3070d88ae4f9a1e273a2294e2` |

The 1.2b batch reconstructed three of four requested routines. The virtual track
entry at `0x1001f8c0` was exercised by the separate runtime probe. The 2.1 and 2.4
results establish the tested spline math for both revisions. The end-to-end
Reporter comparison identifies a specific 2.4 conversion.

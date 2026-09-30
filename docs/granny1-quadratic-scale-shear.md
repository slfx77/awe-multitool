# AWE Granny 1 quadratic scale/shear

The production adapter now retains varying degree-two scale/shear curves through Shared's existing
matrix evaluator. Original knots and signed 3x3 controls remain intact. The adapter supplies
`last knot - first knot` as `CurveDurationSeconds`; the containing clip duration remains separate.
There is no new interpolation enum, renderer, feature flag or serialized protocol identifier.
The existing `GRANNY2_QUADRATIC` policy is reused while provenance remains Granny1.

Constants retain their exact matrix at any degree. Varying degrees above two remain unsupported.
Varying zero-span curves remain unqualified; negative, nonfinite and overflowing spans are also
rejected before a matrix track is published. Existing RT channels, skin bindings and application
clock behavior are unchanged.

## Recorded source and checks

- Runtime source: AWE `4c7a4c1`; test-reference repair: `b846d9fe5fed64d65cbd289386886512011e5775`.
- Exact Shared pin: `3fb93288ba98d807bb9587f8feaa896cdf5d82ec`.
- `Granny1QuadraticTests02`: 35 passed, zero failed/skipped, including five explicit private-input
  tests; the recorded test runner reported 886 ms. The receipt identifies a clean application source
  state before and after execution, normal 4 GiB admission and explicit tests enabled.
- Coverage: production `GrannyFile`/`GrnAnimation` parsing; exact degree, knot and control retention;
  `GrnModelBuilder`/`ModelRigPreparation` adoption; all nine sampled components; actual matrix-child
  skin deformation; repeated sampling without accumulated deformation; GLB metadata and exact
  controls; native GLB admission/readback; invalid spans; continued degree-three rejection.
- The frozen legacy export reference required its historical degree-two diagnostic text. The test
  asserts strict equivalence of the prepared clip, then substitutes that text only in the Generic
  reference. The actual degree-three export assertions, baseline bytes and exact fingerprint remain
  unchanged. `Granny1QuadraticTests01` was 34/35 before this test-only correction; retain that receipt.
- Full-analysis incremental portable builds `Granny1QuadraticPortable01/02` pass using unchanged
  reference payloads from the full locked `NativeFrameRecorderAwePortable01` build. The application
  emits zero warnings; the tests retain 14 existing warnings. The second rebuild changes only tests.
- Combined locked Full Windows build `NativeFrameRecorderGrannyAweGui01` passes at `b846d9fe`:
  210 warnings, zero errors, 5 minutes 20.40 seconds compilation. No diagnostics name the four
  changed Granny/runtime contract files; remaining repository diagnostics are not resolved here.
- `NativeFrameRecorderAweCapture01` executes five actual native CLI captures and passes all six
  timeline/static-pose comparisons. This is shared-renderer integration evidence on synthetic GLB
  inputs, not an additional Granny runtime oracle or private-model visual-parity result.
- GUI interaction, private-game visual parity, publication and complete application migration remain
  separate gates. No new playback controller behavior is claimed.

Receipts reside under Shared's existing ignored `TestOutput/archive-waveform-20260914` directory.
The native ABI evidence is in AWE's ignored `TestOutput/Granny1Abi20260929`, including input/helper
hashes, stdout/stderr, process outcomes, source-correlated disassembly and numerical comparisons.

## Native evidence and limits

The explicitly identified local x86 Granny 1.2b DLL has SHA256
`d1b4b5912c7e32d354157a0d510a6af0728e7e3e7665bd637e5387d884c9f4dc`.
Its immediate game caller and typed export argument logging grounded the ABI. No proprietary DLL
or source geometry is distributed. Controlled source derivatives remain ignored/local; checked-in
fixtures contain only owned controls, captured numeric outputs and input hashes.

Three initial admitted runs distinguished degree-one and degree-two behavior. A longer-clip run
kept the selected channel's payload unchanged while another track extended the clip to one second.
Four further admitted runs qualified two/four controls, repeated interior knots and a nonzero first
knot. All eight admitted native runs exited zero within their bounded hidden helper processes;
all recorded matrix components were finite, statuses indicated success and output canaries held.
The initial exploratory ABI smoke preceded coordinator admission and remains labeled accordingly.
An early admitted shell-module failure also remains recorded rather than being replaced by a pass.

The longer-clip experiment disproved using clip duration as the quadratic terminal interval.
The nonzero-first-knot experiment further distinguished the knot span from the absolute last knot:
for `[.05,.15,.3]`, the retained interval is `.25`, not `.3`. The maximum observed absolute matrix
errors through `.75` source seconds were:

| Layout | Maximum observed component error |
|---|---:|
| Two controls | `7.62939453125e-6` |
| Three controls, longer clip | `3.814697265625e-6` |
| Four controls, nonuniform intervals | `5.53131103515625e-5` |
| Repeated interior knot | `1.52587890625e-5` |
| Nonzero first knot | `1.1444091796875e-5` |

These are finite-fixture measurements against the public bone-state output, after its matrix
transpose and recorded-time conversion. They are not universal bounds on engine arithmetic,
arbitrary deformation or export approximation. At clip completion the default public controller
held the previous sampled pose; the adapter does not reinterpret this as curve clamping.
RT parity, cross-file actor binding and portrait acceptance are separate requirements.

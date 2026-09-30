# Shared frame recorder adoption

AWE adoption `e54e771` pins Shared `3fb93288ba98d807bb9587f8feaa896cdf5d82ec`.
The existing native scene renderer now uses the BMT-derived two-slot recorder,
per-bank last-use fences and ordered reuse of unchanged render targets. AWE adds
no recorder, queue or playback clock. Source replacement, resize and shutdown keep
explicit native retirement; the canonical Shared component record is
`docs/native-frame-recording.md`.

## Consumer checks

| Receipt | Source and result |
| --- | --- |
| `NativeFrameRecorderAwePortable01` | Adoption `e54e771`: locked Full portable build, 561 warnings, zero errors. |
| `NativeFrameRecorderAweTests01` | Same source: all 53 native admission, thumbnail, texture-transform and property/transmission-animation cases pass, no skips. |
| `NativeFrameRecorderGrannyAweGui01` | `b846d9fe`, same pin: locked Full x64 Windows build, 210 warnings, zero errors, 5 minutes 20.40 seconds compilation. |
| `NativeFrameRecorderAweCapture01` | Same built source/pin: five actual native CLI captures, all six comparisons pass, selected-loop and empty-selection pixels exactly match independent static poses. Every owned capture process exits zero. |

These receipts live in canonical Shared's existing ignored
`TestOutput/archive-waveform-20260914` directory. Capture receipts identify the
actual executable/application hashes and input files. No pixel tolerance was
needed. The combined Windows source also includes the separately documented
[Granny 1 quadratic adapter](granny1-quadratic-scale-shear.md); its 35 focused cases
pass with local explicit fixtures enabled. Test-only `b846d9fe` preserves the
frozen legacy reference; production runtime is `4c7a4c1`.

The portable and Windows builds retain repository warnings. This component has
not received new physical GUI interaction, private-world frame-rate benchmarks,
platform publishes or full application acceptance. All six milestones and
TB1-TB6 remain active. No other consumer pin or publication is changed by this
AWE adoption.

# Shared native buffer adoption

AWE runtime `6696699` pins Shared `b7f27857`. Its native scene renderer now uses
the same committed-buffer owner extracted from Bethesda's geometry arena. Posed
vertex banks, source-index buffers and texture upload staging share creation,
mapping, physical-byte admission and retryable release. Existing scene budgeting
and GPU retirement checks remain in place. Each upload adds one-slot residency
metadata; this extraction does not claim a performance improvement.

The two Windows Shared project references retain their declared runtime graphs.
AWE keeps its higher Windows SDK target and portable references. This pin also
adopts the owner's committed ReSharper cleanup and analyzer/build-tooling setup.

September 29 checks at that exact application commit and Shared pin:

- Locked portable Release build: passed, 561 emitted warnings, zero errors.
- All 53 affected native import/animation/admission cases: passed, none skipped.
- Locked Windows Release build: passed, 211 emitted warnings, zero errors.
- Five captures through AWE's native CLI: all exit zero. Seven pixel comparisons
  pass; literal color patches have zero channel error, and repeated zero-time/rest
  frames are identical. Both geometry and texture upload paths execute.

Builds use Full analysis, isolated serial compilation, an explicit eight GiB
compiler allowance and the unchanged four GiB free-memory admission. Receipts
`NativeBufferAwePortable01`, `NativeBufferAweTests01`, `NativeBufferAweGui01` and
`NativeBufferAweCapture01` under canonical Shared
`TestOutput/archive-waveform-20260914` retain source, pin and payload identities.

The capture fixture is a synthetic animated-transmission GLB. Each CLI invocation
owns a fresh session; these checks do not establish proprietary-reader parity,
in-session seeking or interactive GUI acceptance. Remaining diagnostics, terrain
integration, native/browser replacement, portraits and platform/release gates stay
open. The complete application migration and six-milestone program remain active.

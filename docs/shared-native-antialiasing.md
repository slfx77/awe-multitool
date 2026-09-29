# Shared native antialiasing

The later [programmable rendering adoption](shared-programmable-rendering-adoption.md)
records Shared `7825bd3`, current application captures and startup/cleanup evidence.
The original antialiasing measurements below retain their historical source pins.

AWE runtime `eb8c116` adopts canonical Shared `a48c9a3`. Models, Levels,
Files previews and native captures use the common renderer's four-sample color
and depth when the graphics device supports them. No AWE drawing loop or shader
copy is introduced. The shared thumbnail revision invalidates older captures.

Cutouts retain their authored cutoff and use derivative-based sample coverage.
Covered samples preserve capture alpha; ordinary Blend/Add and transmission keep
their existing equations. Picking retains its single-sample identities. Explicit
resource limits still apply, and unsupported source fidelity remains a separate
admission decision.

Shared's actual GPU probe passes 75 assertions and 17 captures covering one/four
samples, gamma, transparent cutouts, Blend/Add, transmission, live resize, zero
color-budget refusal and retirement. The exact AWE Windows Release builds, and
its native CLI captures the installation-local NewsReporter model at verified
idle time zero. The resulting 512-square portrait preserves the resolved face,
hair and headset; PID32356 exits zero and is absent. Receipts are
`MultisampleGpu01`, `MultisampleAweGuiBuild01` and
`MultisampleAweNativeCapture01` in canonical Shared's external test output.

This is actual consumer capture evidence, not a new interactive AWE workflow or
complete game-corpus parity claim. Remaining viewer retirement, character
coverage, lifecycle and release gates remain in the application migration plan.

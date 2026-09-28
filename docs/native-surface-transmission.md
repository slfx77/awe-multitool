# Native transmission adoption

AWE runtime `baf7346` pins Shared `b25e023`. Imported GLBs with admitted
metallic-roughness transmission now use Shared's native scene renderer. The
consumer has no separate shader, texture preparation or snapshot implementation.
The scoped renderer behavior and limits are documented in
`shared/Multitool.Shared/docs/native-surface-transmission.md`.

The locked Windows Release build passes with 26 existing warnings and zero
errors. Actual AWE opens the synthetic `transmission-primary.glb` through native
admission, presents it, highlights a rasterized triangle pick, and closes normally
with zero graphics leases or window-owner failures. Launch evidence identifies
this exact commit, Shared pin and seven payload hashes. The default camera sees
the backing from behind; this is integration/inspection/lifetime evidence, not
an independent glass pixel comparison. Shared's separate GPU probe supplies that
evidence. The named-view popup click was rejected by the desktop tool's coordinates
and dismissed; no camera change is claimed.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/ThinSurfaceAweGui01`.
The ordinary game-model adapter still requires its admitted material/geometry
profiles. Browser fallback retirement, wider portrait profiles, private-game
fidelity and complete workflow/platform/release acceptance remain unfinished.

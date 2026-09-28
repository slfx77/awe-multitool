# Shared asset export action ownership

September 28, 2026: AWE runtime `60ef66f` adopts Shared's existing
`ExclusiveWorkflowOperation` in Models, Audio and Textures. The exact Shared pin
remains `2efa1a6`. Selected, checked and batch export actions retain admission
through destination picking, processing, result callbacks and source cleanup.
Destination browsing has an independent owner. Catalog and selection updates
cannot enable competing exports before the prior action finishes.

Models captures prepared data or original source/options before refreshing native
controls. Its established admitted-export policy survives source/preview changes.
Audio and Textures reject source replacement during destination picking. Their
existing admitted-job policies remain: Audio reload cancels processing; Textures
can finish using its independent cache. Output names, relative paths, ordering,
partial failures, original occurrence identities and CLI behavior are unchanged.
Textures transfers its cache to the presenter once, removing duplicate disposal.

Shutdown stops admission and starts cancellation before draining complete actions,
then retires their presenters and controls. Audio stops native playback/preparation
promptly while an uncancelable picker drains. Public retirement tasks settle on
unexpected cleanup failures instead of remaining pending.

## Evidence and limits

The first locked Windows Release build at `60ef66f` succeeded with one new CA2012
warning in Textures' synchronous disposal wrapper. `8e2d434` consumes its returned
ValueTask through `AsTask`; the final locked Windows Release has zero warnings
and zero errors. No new portable tests were added or rerun: this increment changes
WinUI composition, leaving processing, CLI, XAML and Shared runtime untouched.

Actual GUI interaction at `60ef66f` passes:

- Models' selected ASE export retains the fixture triangle, indices and the
  established prepared-appearance basis `(x,y,z) -> (x,z,-y)` at game-coordinate
  scale. Physical units remain unknown. The initial comparison to the separate
  source-conversion CLI's centimeter-scaled wrapper was invalid; that failed
  comparison and its correction are retained in the receipt.
- Audio's all-sounds export matches all 128,044 source WAVE bytes and retains
  `loose/cached-tone.wav`.
- Textures' selected export matches every pixel of the 64-by-64 RGBA fixture and
  retains `loose/png-fallback-green.png`.
- Each pane reports one of one exported item and restores command availability.
  All three application instances close normally; their PIDs are confirmed absent.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/AssetOwners*`.
The application payload hashes and initial desktop capture/input recovery issues
are recorded. The one-line disposal-wrapper correction was built after these
interactions; no second GUI pass is claimed. Pending-picker replacement/shutdown,
long-running command reentry/cancellation and full game/rendering fidelity remain
explicit acceptance work. This increment does not finish AWE migration.

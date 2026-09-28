# Shared workflow and thumbnail ownership

## Texture retirement and Audio group checks — September 28, 2026

AWE `5cb0625` adopts Shared `50e62f2`. Textures now prepares one shared
`ThumbnailLoader<CanvasRef>` that owns its input, then transfers the complete
loader through the existing `OwnedPreparation`. Source changes, failed adoption
and shutdown detach presentation immediately and drain the worker asynchronously
before releasing its input. The synchronous `ClearSession`/`Dispose` waits are
removed from the pane. New preparations wait for earlier retired workers, including
rejected views that already requested tiles; the current preview remains usable
while its replacement is prepared. Decoding, recovery rules and cache recipes
remain in the existing adapters.

Audio bank headers now use Shared `ThumbnailGroup.BindExportGroupCheck`, matching
the existing tile check callbacks. The local property-change feedback guard and
subscriptions are removed. Shared preserves authoritative mixed state and keeps
refresh display-only; AWE retains source/group validation, recursive selection
rules and check availability. Retired groups clear both callbacks.

The locked Shared Core build passes with 46 existing warnings; all eight focused
group-check/preparation-ownership cases pass, with no skips. The actual AWE
Windows Release build passes with 26 existing warnings and zero errors; no
changed-file diagnostics. Receipts are `TextureOwnersCore*` and
`TextureOwnersAweGui01`. Tests execute the `50e62f2` payload after documentation-only
checkpoint `72f92de`. No GUI was launched. Portable processing and CLI source are unchanged; their earlier
checks below remain historical evidence rather than newly executed suites.
Actual rapid source/recovery changes, failed native adoption and window-close
interaction still require acceptance; this does not complete AWE migration.

## Earlier workflow and thumbnail ownership checkpoint

AWE runtime `e950db2` adopts Shared `72c68a2` at that exact submodule pin.
Shared `92ad81b` is a subsequent test-only cancellation-argument cleanup; it
changes no runtime behavior. This increment removes duplicated ownership code
from Game Setup, Recovery, Models, Files and Audio.

Game Setup and Recovery use Shared's `ExclusiveWorkflowOperation` for exclusive
admission and complete action/callback draining. Busy commands do not queue or
replace work. Completion is registered before callbacks can reenter, and shutdown
also waits for a pending picker. The existing export jobs and scan preparation
retain cancellation; the new controller creates no cancellation source. Game
interpretation, requested actions, status text and retained results remain AWE
responsibilities. Both panes retain all failures from their combined action and
job retirement tasks.

`ThumbnailLoader` now accepts optional decoder and input owners. Models and Files
transfer their producer and catalog lease after successful loader construction;
Audio transfers its source lease. Final retirement follows **worker → decoder →
input lease**, while session clearing/replacement retains these owners. A failed
worker or decoder retirement retains the failed owner and its unreleased
dependencies through the original exception. Repeated disposal returns the same
result and does not retry releases. AWE keeps cleanup for resources whose
construction failed before ownership transferred. The 70-line local
`App/Helpers/ModelThumbnailSession.cs` is deleted; Models uses the shared loader
directly. Thumbnail recipes, cache identity and game-specific decoding remain
in the existing adapters.

Validation receipts are under Shared
`TestOutput/archive-waveform-20260914/`:

| Receipt | Result |
| --- | --- |
| `WorkflowOwnersCoreTests01` | 33 focused cases passed, no skips, at Shared `72c68a2`. |
| `WorkflowOwnersCoreTests02` | 11 thumbnail-ownership cases passed, no skips, after test-only cleanup `92ad81b`. |
| `WorkflowOwnersAweTests01` | 61 focused setup, recovery and model-thumbnail cases passed, no skips, at AWE `e950db2` / Shared `72c68a2`. |
| `WorkflowOwnersCoreBuild02` | Release build passed: 46 existing warnings, zero errors. |
| `WorkflowOwnersAweBuild01` | Locked portable Release build passed: 40 warnings (26 upstream and 14 tests), zero errors. |
| `WorkflowOwnersAweGui01` | Locked Windows Release build passed: zero warnings and zero errors; compiled without launch. |

No changed-file warnings were observed in the completed builds. Shared checks
exercise actual admission/retirement code, including reentrancy, late failures,
release order and failure retention; portable thumbnail tests use native-boundary
doubles. They do not establish actual GUI behavior or rendered thumbnail parity.
Current Game Setup/Recovery interaction, gallery source replacement, native
decoder/capture retirement, window closure, private-corpus coverage and broader
lifecycle/platform/release acceptance remain open. This increment has not been
launched for GUI acceptance.

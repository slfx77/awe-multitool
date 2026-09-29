# Retained viewer activity and payload ownership

## Source replacement and native failure handling

AWE `c6fe736`, using unchanged Shared pin `a48c9a3`, invalidates folder-backed
Models catalogs as soon as Explore publishes a replacement source. This also
applies while Models is hidden or the replacement is an archive. Catalog status,
pending scans, checks, thumbnails and prepared/native/browser previews retire
through their existing owners. Independent direct-file models and already-admitted
export jobs keep their separate lifetimes.

Models and Levels now enter browser compatibility only after an explicit native
capability refusal. A failed native execution or delayed presentation failure is
reported against its original source/request; it does not trigger serialization
and adoption in another backend. The presenter exposes legacy admission refusal
through the same reason property already used by normalized scenes.

The exact committed application passes locked Windows Release with zero warnings
and errors (`PreviewRetirementAweGuiBuild01` in canonical Shared's ignored receipts).
The focused folder-to-archive interaction remains pending: `PreviewRetirementAweGui01`
timed out at the unchanged 4 GiB admission check before launching an application.
There is no existing
legacy failure-injection route, so no runtime coverage of that branch is claimed.
These changes do not complete browser retirement, broader portrait coverage or
the application's lifecycle and release gates.

## Earlier retention checkpoint

This increment follows native-preparation checkpoint `78e6805`. It corrects the
retained fallback used by Models and Levels while richer native rendering and
capture parity remain unfinished.

Models also deactivates its retained browser before awaiting either native
adoption path. Pane activation cannot reactivate that browser while it is hidden.
If capability admission returns to the browser, the existing source/selection
guards restore only current visible presentation, without restoring playback
intent. This matches the existing Levels handoff. Source `23fd510` passes its
locked Windows Release build with zero warnings/errors (`GrannyMetadataAweGuiBuild01`
in canonical Shared's ignored receipts). This handoff fix has not received a new
interactive backend-switch check.

MainWindow gives both viewers the actual visible pane state. Settings, archive
sources and background source/view changes cannot reactivate a hidden 3D pane.
Models uses its existing tracked task owner; MainWindow publishes and drains the
level activity tasks before disposing Levels. These commands do not initialize
an unopened page. Shutdown observes their failures while the window is mounted.

The fallback page stops animation intent, held input, camera updates and rendering
when inactive, preserving the sampled pose and camera. Its timer continues to
consume timestamps so inactivity cannot accumulate into a later animation jump.
Returning to the pane does not restart animation. Late loads and recovery honor
the retained activity and cannot steal keyboard focus. Explicit animation-stop
and headless absolute-time capture semantics are unchanged.

Each viewer uses a private random prefix plus its canonical positive load
generation for staging. Creation never overwrites an existing file; stale writes
remove only files they created. Pruning admits only the same owner's canonical
names directly under the existing Assets directory and preserves foreign files,
directories and reparse leaves. Models and Levels cannot overwrite or prune one
another's payloads. Actual process-crash cleanup, file-serving races and protected
installation-directory behavior still need platform evidence.

Models GLB, texture and batch exports register with the existing pending-task
owner before opening a picker. Selected prepared bytes and names stay captured;
Export All also captures its catalog, resolvers and exact source lease before the
picker. Source replacement does not cancel an accepted export. Window shutdown
waits for those tasks before retiring the views and source owners. Existing
writers, CLI behavior, export defaults and per-model outcomes remain unchanged;
consolidating all export orchestration into Shared remains separate M3 work.

The [pane/export review](complexity/viewer-pane-activity-v1.json) covers changed
and preserved callables in MainWindow, Models and Levels. The matching
[viewer review](complexity/viewer-payload-retention-v1.json) records the page,
payload helper, native bridge and regression harness.
Independent source reviews found no remaining concrete defect within these
changes. Syntax checks do not establish runtime acceptance.

Fourteen portable naming cases and five actual-page-function cases are authored
but unrun. The preceding nine preparation and three source-lease cases also need
execution. Windows compilation, actual source replacement, pane transitions,
late initialization/recovery, simultaneous Models/Levels loading and closing
during export remain required. The normal native ASE route, richer rendering,
native offscreen capture and platform publishes are not declared complete here.

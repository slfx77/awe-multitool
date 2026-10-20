# Files preview input retirement

This source candidate repairs Files preview preparation and cleanup. **No build,
test, native interaction or published-binary qualification has run for it.**

The materializer now closes its exact original cursor once before returning a
prepared file. If reading, admission or cancellation also fails, that original
failure remains primary and the independent close failure remains attached.
Failed cursor or returned-file cleanup has a cached, ordered retry owner.
Prefix admission, exact-length checks, format suffixes and bounded Shared copying
are retained; the source is still borrowed by the portable materializer.

The Files pane captures that owner before cancellation/display normalization and
retains its original source lease last. Windows-first media preparation failures
also retain their already-transferred input owner. Ordinary cleanup releases
media, the prepared file and the source in order, retaining unfinished cleanup
instead of releasing the source from a nested `finally`.

Earlier failed inputs retry before a later preview begins. An older retry error
cannot acquire the newer preview's source. Pane shutdown drains preview work
before explicitly retrying cleanup; failed shutdown retries visit this owner
independently of export and content cleanup.

Shared supplies the small passive `RetainedAsyncDisposal.RetainFailed` extension
at canonical `66674d10`. It records an already-failed, drained owner without
starting another disposal attempt. Active-input exclusion, identity validation
and explicit retry snapshots use the existing collection implementation.

The application candidate consumes exact Shared compatibility
`94be8648988adc9ebab07d7fbb752f63d143cb08`, based on `0b1db576`. Its four new
blobs are the exact canonical runtime, tests and scoped review for that extension;
the earlier Original-export adoption remains included. **The new API and this
consumer combination are unqualified.** No Shared implementation was authored in
a submodule copy. The application locks and README are unchanged.

The focused pending checks are:

- Shared's 20 retirement-collection cases, including five new cases.
- AWE's 51 cases across the existing Cabinet export, disc CLI and preview
  materialization classes, including eight new preview cases. The prior 30-case
  draft remains unsealed and belongs to its earlier source checkpoint.
- Windows compilation and actual consumer source/payload correspondence.
- Native source replacement, cancellation, failed close/retry and pane shutdown,
  including Windows-first preparation and unchanged image/media/model previews.

The portable cases use real cabinet cursors and exercise both prefix-admitted and
ordinary preparation. They do not execute the Files pane or renderer. Cleanup
failures inside Shared's `PreparedMediaFile` creation, before it returns a storage
owner, remain a separate unresolved Shared implementation gap; this adapter does
not reconstruct ownership from exception text or guessed temporary paths.

The [scoped review](complexity/archive-preview-input-retirement-20261019.json)
records exact sources and analytical bounds. No SDK, test, native or GUI workload
was started during Bethesda's reserved build chain.

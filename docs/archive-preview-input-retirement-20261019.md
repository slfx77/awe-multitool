# Files preview input retirement

This source candidate repairs Files preview preparation and cleanup. **No build,
test, native interaction or published-binary qualification has run for it.**

The materializer now closes its exact original cursor once before returning a
prepared file. If reading, admission or cancellation also fails, that original
failure remains primary and the independent close failure remains attached.
Failed preparation storage, cursor and returned-file cleanup has a cached, ordered
retry owner. Failed Shared storage now precedes cursor and returned-file owners;
the original source lease remains last.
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

The working application candidate consumes exact Shared compatibility
`3f35ea72f41c3da85a5e177b79feee786f32e930`, based on the recorded
`94be8648988adc9ebab07d7fbb752f63d143cb08` pin. Its sixteen new blobs match
canonical Shared `a4f4a914d1a9d365b2b69ab29bb4f6e66c75bc32`; nine preexisting
base blobs were checked for exact identity before adoption. This adds retryable
staged-output and failed PreparedMediaFile storage ownership without guessing
temporary paths. **These new Shared changes and this consumer combination remain
unbuilt / unexecuted.** Earlier qualifications remain tied to their recorded
sources. No Shared implementation was authored in a submodule copy. The
application locks and README are unchanged.

The focused pending checks are:

- Shared's 20 retirement-collection cases, including five new cases.
- AWE's 52 cases across the existing Cabinet export, disc CLI and preview
  materialization classes, including eight cursor-failure cases and one new prepared-storage ordering case. The prior 30-case
  draft remains unsealed and belongs to its earlier source checkpoint.
- Windows compilation and actual consumer source/payload correspondence.
- Native source replacement, cancellation, failed close/retry and pane shutdown,
  including Windows-first preparation and unchanged image/media/model previews.

The portable cases use real cabinet cursors and exercise both prefix-admitted and
ordinary preparation. They do not execute the Files pane or renderer. The new
case uses an actual PreparedMediaFile with a known test-owned child blocking its
nonrecursive directory cleanup. A declared failed-storage marker crosses a real
cabinet read failure; explicit retirement must leave the cursor and source held
until that child is removed. Shared now retains owners for failed creation;
the adapter consumes their declared marker. This closes the implementation gap
in source, with qualification still pending.

The [scoped review](complexity/archive-preview-input-retirement-20261019.json)
records the prior source and analytical bounds. The
[prepared-storage addendum](complexity/archive-preview-prepared-storage-retirement-20261019.json)
records this final marker order and new test; earlier review history is retained. No SDK, test, native or GUI workload
was started during Bethesda's reserved build chain.

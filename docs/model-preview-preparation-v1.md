# Deferred model GLB candidate

Models prepares its existing `ModelDocument` before deciding which viewer can
present it. The eligible native ASE route receives that document without calling
the GLB writer. GLB creation occurs only for browser fallback, an explicit GLB
export, or Export All. This changes preparation order, not renderer admission.

`ModelPreviewPreparation` retains the document, selected animation frame count
and successful writer output for one selection. It calls the existing
`GltfModelExporter.BuildGlbBytes`, preserving viewer material extensions and the
current export intent. Direct GLB input still receives the same header validation
and passes through unchanged. Exceptions and observed cancellation do not poison
subsequent export attempts; a successful no-geometry result remains null.

Prepared textures contain encoded `PngBytes`. The writer and ASE adapter consume
in-memory geometry, animation, materials and textures; neither resolves source
paths during GLB creation. An export captures the preparation and filename before
the destination picker, retaining the prior selection if browsing changes. Model
preparation and deferred preview fallback remain inside the existing tracked
preview task and exact source lease. The synchronous GLB writer is awaited and
checks cancellation before and after its work; this does not make its internal
CPU work interruptible. Concurrent requests serialize through one gate, and
successful bytes are retained until the prepared selection is released.

Native presentation failures, including failures after a first frame, reuse that
same preparation. The presenter reports exact document/source/request identity;
Models publishes a tracked fallback task before callbacks can run, retains a new
matching source lease, waits for initial adoption to finish and clears native
ownership before browser fallback. Source or selection changes invalidate the
callback. An inactive pane clears failed native ownership and defers browser
loading until activation, when it reacquires only a still-current source.
Fallback and diagnostic tasks participate in window shutdown drainage; failed
diagnostic writes are retained for shutdown reporting rather than escaping.

The existing browser viewer now assigns its load generation before initialization
can yield and checks it afterward. Clearing also removes its recovery GLB, so
source replacement or pane deactivation cannot revive an explicitly cleared
payload through a delayed initialization or browser-process recovery. Models
retains prepared output separately for an explicit active resume.

Nine new portable cases cover native admission without export, exact output
comparison against the existing writer, successful reuse, retry after failure or
cancellation, direct GLB input and absent geometry. All are **UNRUN**. The
[source-hashed review](complexity/model-preview-preparation-v1.json) records
changed and preserved callables against `54175f2`.

This candidate does not establish native visual parity or finish Models rollout.
Windows build, source-replacement and shutdown checks, material/animation
fixtures, actual presentation/fallback and exported-output acceptance remain
required. Optional tracing and ordinary native startup are tracked separately.

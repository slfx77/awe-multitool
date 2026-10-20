# Original export input and source retirement

This is an **unbuilt source candidate**, not completed application acceptance.
It connects AWE's Files original-export commands to the already implemented
Shared input-retirement owner. GUI and CLI keep using the same item operation;
neither adds a separate copier or exporter.

An original input must close successfully before its output is published. A
failed close retains that exact cursor ahead of the source lease, including when
the existing per-item recovery policy turns a failure into an error result or
the job normalizes cancellation. Successful later items remain successful. The
failed item is not reopened or immediately retried from its catch block.

The GUI captures checked identities and the exact source inside the admitted
action, before asynchronous work. Its independent cancellation lifetime is
available during previous-input retry and destination selection. Failed input
retirement is retried explicitly before a later export or during pane shutdown;
independent model/content cleanup cannot prevent that attempt.

The CLI owns its opened source through the existing retained workflow, writes
the existing per-item JSON, and makes one explicit retirement attempt after the
action drains. Ordinary failures still return 1 after cleanup succeeds, including
an ordinary report failure combined with a transient source-close failure.
Requested cancellation alone still returns 130. Mixed cancellation and independent
cleanup/programming faults are not folded into ordinary recoverable errors.

Persistent retirement is a deliberate safety repair: an in-process CLI caller
receives an `IOException` carrying the complete retry owner under the existing
Shared export marker. It can explicitly retry that owner rather than lose the
still-open source. The command's existing top-level exception handler remains
responsible for process failure. A real published-binary check of that path is
still required; no new exit-code evidence is claimed here.

## Shared source and pin

The candidate consumes exact compatibility commit
`0b1db57689c60d14537e41233c7f21e263fb6f38`, based on the application's prior
`2ab6abe060849a468f33ccc87c3347dddfb3de4e`. It contains six exact Git blobs from
canonical Shared `5ad608d3`: the qualified Original export runtime/helper, their
tests, and their two callable-review records. No Shared code was authored in a
submodule copy. Canonical main, dependencies and locks are unchanged by this
adoption. Gallery restoration and the peer's renderer overlays are not included.

Shared's historical Core 33-case qualification applies to its recorded source.
It does not qualify this new AWE adapter or compatibility combination.

## Remaining checks

- Build the affected portable test project and run the existing Cabinet export
  batch and disc archive CLI cases, including the additive real-cursor failure,
  cancellation and post-drain cleanup cases: 30 literal cases across 20 methods,
  including eight added cases. None has run for this candidate.
- Build Windows and bind the actual consumer payload to these source files and
  the exact Shared pin. Existing passing binaries predate this candidate.
- Exercise GUI cancellation during input retry and destination selection,
  source replacement, partial export, failed close/retry and pane shutdown.
- Smoke-test the published CLI, ordinary failure/cancellation exit codes and
  persistent-cleanup process failure without losing committed successful files.

The [scoped callable review](complexity/original-export-retirement-20261019.json)
records the source hashes, bounds and external costs. Source review is not a
substitute for these execution checks. No SDK, test, native or GUI workload was
started during Bethesda's reserved build chain.

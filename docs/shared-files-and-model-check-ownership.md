# Files export and Models source-check ownership

Files and Models use the existing Shared `ExclusiveWorkflowOperation` for complete
user actions. This finishes these two local admission-controller extractions;
it does not complete the AWE migration.

## Files

- Export admission spans source/occurrence capture, optional destination picking,
  processing, status reporting and retained input release.
- Source navigation preserves the captured export. Explicit cancellation while a
  picker is open prevents its result from starting a job. Admitted jobs retain
  their existing per-item cancellation, relative paths and partial results.
- Destination browsing has an independent owner, drained during shutdown.
- Selection changes cannot enable a second export while the first is still active.
- Shutdown publishes its completion marker before callbacks, cancels work and
  stops media immediately, then drains actions before retiring their presenters.
  Independent cleanup failures remain observable. The existing image/content/model
  retry policy remains available after a failed shutdown.

The local `ArchiveExportPickerState` type is removed. Its cancellation behavior is
retained by the action's cancellation source; Shared owns admission and draining.

## Models

Source checks have an independent Shared owner spanning source/options capture,
inspection, result presentation and input retirement. Export and native-preview
owners remain separate. Selection/source replacement retains the existing revision
and cancellation checks, rejecting obsolete results. Shutdown drains checks before
disposing their result controls. Processing, presentation and cleanup failures
remain observable together.

## Checkpoint and validation

Runtime extraction: `bdaa20b`; analyzer cleanup: `092c29c`. Shared remains pinned
to `2efa1a6affd1f2de5e6ccd2939a2dfe47cd738be`.

The final locked Windows Release at `092c29c` has zero warnings and zero errors.
The first build at `bdaa20b` passes compilation with two new finally-block
analyzer findings; both are corrected in the final runtime. Receipts:
`RemainingOwnersAweGuiBuild01` and `RemainingOwnersAweGuiBuild02` in canonical
Shared's `TestOutput/archive-waveform-20260914/`.

Actual AWE interaction at `092c29c` (`RemainingOwnersAweGui01`) verifies:

- Original ASE inspection completes with exit code zero, 45 summary entries,
  enabled section/page controls, restored Run command and disabled Cancel.
- Checking the ASE in Files leaves the central preview unfocused. Export reports
  one of one selected records and zero failures, retains the checked selection
  and destination, and restores the export command.
- The exported `triangle.ase` preserves all 442 source bytes and its relative name;
  both SHA-256 hashes are
  `eb4b590df4b0dc09545b86a7bf76a1813b7ca8b7455afc3530e64ed303c6cc2b`.
- Normal window closure completes; PID 34296 is absent. The launch receipt records
  the source/pin and six built-payload hashes.

The desktop tool initially captured underlying content, then black after AWE
activation; maximizing restored the application capture. No input went to the
underlying application. This observation is retained separately from functional
results; it does not prove normal-size startup rendering or a specific cause.

Pending-picker cancellation/source replacement/shutdown, long-running reentry,
inspection replacement, broader corpus and full migration/quality/platform gates
remain open. These GUI adapters are excluded from the portable target, and no
repeated portable suite is claimed. Shared runtime and other consumers are unchanged.

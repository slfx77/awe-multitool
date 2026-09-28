# Scripts export workflow

The native Scripts inspector retains its Details, Contents and Export views. These additions use the existing shared structured details, text/hex inspector, localization, native pickers, jobs and staged writers.

- **Export selected file / Export all files:** script and dialogue tables offer decoded text or JSON. GAM levels remain JSON, and Generation-4 definitions and scripts retain their existing text serialization. Source-relative folders and per-file error reporting are preserved. Existing outputs are replaced, as before.
- **Export selected table as TSV / Export all tables as TSV:** creates one streamed TSV with original relative source names, table kinds, line numbers and decoded text. GAM and Generation-4 files are deliberately outside this table-specific command. GUI and CLI use the registered `script.export-tsv` operation. CLI table enumeration remains deferred and bounded to the current table.
- **Export matched voice:** appears beside dialogue playback and becomes available only for a uniquely resolved row. It captures the exact voice identity, length and SHA-256 accepted by the existing resolver. The existing `dialogue.prepare-audio` operation verifies the original bytes again before publishing a WAVE file. Missing, ambiguous, unsupported and changed-source cases remain explicit; existing destinations are refused.

Every native export retains its initiating source lease before opening the destination picker. Inputs and format choices are captured before that picker yields. Changing the preview or selected row does not retarget or cancel an admitted export. Replacing the source cancels old work and suppresses obsolete presentation. Shutdown waits for pending pickers and jobs, and committed output remains intact.

Shared progress and cancellation remain live-localized. Ordinary file and merged-table writes share one serialized export status area; voice export has independent progress beside its playback controls. Voice export does not start or stop playback.

## Shared command ownership

Scripts uses the existing shared `ExclusiveWorkflowOperation` for complete
picker-to-publication actions. File and TSV export share one owner because they
share status controls; matched-voice export has a separate owner. Destination
browsing has independent admission. The pane no longer maintains local busy flags
or manually publishes export-completion markers into its dialogue tracker.

Selection and catalog revision are captured before admission callbacks update
controls. Existing source checks, leases, output writers and job cancellation
remain in their application adapters. On shutdown the pane starts lifetime
cancellation, stops admission and drains admitted callbacks before disposing job
presenters. Its lifetime token source remains alive until export, Contents and
dialogue drains finish. Failures from independent retirement paths remain observable.

This is GUI ownership wiring only; CLI processing and serialized outputs are
unchanged. Portable operation tests cannot establish this pane's adoption because
`App/` is excluded from the portable target. AWE `90e1d29`, unchanged Shared pin `2efa1a6`, passes locked Windows Release
with zero warnings or errors. Actual GUI export of two fixture tables preserves
exact UTF-8 text and the nested relative output path. Status reports two of two
exports, and file/TSV/format controls become available again. The window closes
normally; PID 46528 is absent. The initial black capture recovered after maximizing,
with no cause established.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/` under
`ScriptsOwnersAweGuiBuild01` and `ScriptsOwnersAweGui01`. No new portable tests were
added: they would not execute this WinUI wiring. Source replacement during picking,
shutdown with a pending picker, and independent voice-export interaction remain
explicit GUI acceptance gaps.

## Original file contents

Source **d17a7e4**, unchanged Shared pin **dacc2315fb48d97e8894c2b38f62da0c73b751e0**,
adds Contents beside Details and Export. GAM levels, script/dialogue tables and
Generation-4 text files use the same shared `AssetContentView` as Archive Assets.
Shared owns bounded text/hex pages, encoding choices, offsets, search and native
localization. The application only resolves the original file and transfers its
existing source lease; it does not copy the inspector or introduce another source owner.

Contents shows original file bytes, including whitespace and encoded/compressed
payloads. Details continues to show parsed properties and decoded rows. Folder
leases retain source ownership but do not freeze the bytes used by an earlier
parse; refresh the source after editing files. Opening Contents only probes file
length before Shared reads a bounded page. The original source enforces path
containment and linked-file restrictions.

Selecting another item within the same file, filtering, navigating away and
returning, collapsing the inspector or changing language preserves its retained
page/search state. Hidden content cancels pending reads; selecting another file
or replacing the source retires the previous reader. Leaving Details stops its
dialogue playback. Window teardown cancels admission and drains retained reads.
These are implemented behaviors; actual native interaction remains unverified.

The ten new Contents cases and selected existing Scripts regressions now pass
within the **171/171** focused run at **eb5e551 / dacc231**, alongside Files and
archive checks. Portable Release passes with 24 existing warnings and zero errors.
Windows GUI Release also passes with zero errors and one new analyzer warning in
shutdown cancellation; **2a68d09** changes that cleanup to await `CancelAsync`.
The cleanup's GUI rebuild passes at **92822ef** with zero warnings and zero errors
(`StreamedTexturesAweGui02`). Earlier admission timeouts did not run
these tests and remain historical, rather than current failing evidence.

Current receipts are `LooseFilesAweBuild03`, `LooseFilesAweTests02` and
`LooseFilesAweGui01` under canonical Shared `TestOutput/archive-waveform-20260914/`.
The checks used the default 4 GiB gate, isolated one-node compilation and unchanged
restore assets. Actual paging/search retention, source replacement, shutdown and
localization interaction remain open; no desktop input was sent. Prior export
evidence below remains tied to its original source.

## Verification

Implementation is committed at `9cafb37`, with test cleanup at `56d107c` and native analyzer cleanup at `24c89f4`. AWE pins Shared `55308b70719dde5924cc7bd8e3da2ceb8e0207bd`.

- Portable Release and all **54 focused tests** pass at `56d107c`: streamed TSV publication, copied GUI selections, deferred CLI production, exact text/JSON parity, cancellation, atomic failure, dialogue identity verification and capability reporting. Zero failures or skips.
- Windows GUI Release passes at `24c89f4`, with the existing 13 warnings and zero errors; no new final source diagnostics. The portable build retains its existing 25 warnings. NuGet vulnerability data was unavailable.
- Canonical Shared receipts: `TestOutput/archive-waveform-20260914/ScriptsWalkAwtBuild02`, `ScriptsWalkAwtTests01`, and `ScriptsWalkWindowsBuild02`. Locked restore, isolated one-node compilation and default 4 GiB admission were retained. The first builds preserve the since-corrected analyzer findings.

This checkpoint also adopts Shared's visual wall sweep for AWE Models and Levels. Its portable geometry/camera evidence is recorded in Shared `docs/native-walk-collision.md`; native interaction is a separate acceptance gate.

Native acceptance still needs the actual application: each format and selection scope; matched, missing and ambiguous dialogue rows; selection changes during a picker/job; source replacement and window shutdown; cancellation; and live language changes with unopened format choices. This document does not claim those checks have passed.

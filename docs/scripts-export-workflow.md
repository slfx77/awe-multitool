# Scripts export workflow

The native Scripts inspector retains its Details and Export views. These additions use the existing shared structured details, localization, native pickers, jobs and staged writers.

- **Export selected file / Export all files:** script and dialogue tables offer decoded text or JSON. GAM levels remain JSON, and Generation-4 definitions and scripts retain their existing text serialization. Source-relative folders and per-file error reporting are preserved. Existing outputs are replaced, as before.
- **Export selected table as TSV / Export all tables as TSV:** creates one streamed TSV with original relative source names, table kinds, line numbers and decoded text. GAM and Generation-4 files are deliberately outside this table-specific command. GUI and CLI use the registered `script.export-tsv` operation. CLI table enumeration remains deferred and bounded to the current table.
- **Export matched voice:** appears beside dialogue playback and becomes available only for a uniquely resolved row. It captures the exact voice identity, length and SHA-256 accepted by the existing resolver. The existing `dialogue.prepare-audio` operation verifies the original bytes again before publishing a WAVE file. Missing, ambiguous, unsupported and changed-source cases remain explicit; existing destinations are refused.

Every native export retains its initiating source lease before opening the destination picker. Inputs and format choices are captured before that picker yields. Changing the preview or selected row does not retarget or cancel an admitted export. Replacing the source cancels old work and suppresses obsolete presentation. Shutdown waits for pending pickers and jobs, and committed output remains intact.

Shared progress and cancellation remain live-localized. Ordinary file and merged-table writes share one serialized export status area; voice export has independent progress beside its playback controls. Voice export does not start or stop playback.

## Verification

Implementation is committed at `9cafb37`, with test cleanup at `56d107c` and native analyzer cleanup at `24c89f4`. AWE pins Shared `55308b70719dde5924cc7bd8e3da2ceb8e0207bd`.

- Portable Release and all **54 focused tests** pass at `56d107c`: streamed TSV publication, copied GUI selections, deferred CLI production, exact text/JSON parity, cancellation, atomic failure, dialogue identity verification and capability reporting. Zero failures or skips.
- Windows GUI Release passes at `24c89f4`, with the existing 13 warnings and zero errors; no new final source diagnostics. The portable build retains its existing 25 warnings. NuGet vulnerability data was unavailable.
- Canonical Shared receipts: `TestOutput/archive-waveform-20260914/ScriptsWalkAwtBuild02`, `ScriptsWalkAwtTests01`, and `ScriptsWalkWindowsBuild02`. Locked restore, isolated one-node compilation and default 4 GiB admission were retained. The first builds preserve the since-corrected analyzer findings.

This checkpoint also adopts Shared's visual wall sweep for AWE Models and Levels. Its portable geometry/camera evidence is recorded in Shared `docs/native-walk-collision.md`; native interaction is a separate acceptance gate.

Native acceptance still needs the actual application: each format and selection scope; matched, missing and ambiguous dialogue rows; selection changes during a picker/job; source replacement and window shutdown; cancellation; and live language changes with unopened format choices. This document does not claim those checks have passed.

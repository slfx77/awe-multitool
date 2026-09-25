# Scripts export workflow

The native Scripts inspector retains its Details and Export views. These additions use the existing shared structured details, localization, native pickers, jobs and staged writers.

- **Export selected file / Export all files:** script and dialogue tables offer decoded text or JSON. GAM levels remain JSON, and Generation-4 definitions and scripts retain their existing text serialization. Source-relative folders and per-file error reporting are preserved. Existing outputs are replaced, as before.
- **Export selected table as TSV / Export all tables as TSV:** creates one streamed TSV with original relative source names, table kinds, line numbers and decoded text. GAM and Generation-4 files are deliberately outside this table-specific command. GUI and CLI use the registered `script.export-tsv` operation. CLI table enumeration remains deferred and bounded to the current table.
- **Export matched voice:** appears beside dialogue playback and becomes available only for a uniquely resolved row. It captures the exact voice identity, length and SHA-256 accepted by the existing resolver. The existing `dialogue.prepare-audio` operation verifies the original bytes again before publishing a WAVE file. Missing, ambiguous, unsupported and changed-source cases remain explicit; existing destinations are refused.

Every native export retains its initiating source lease before opening the destination picker. Inputs and format choices are captured before that picker yields. Changing the preview or selected row does not retarget or cancel an admitted export. Replacing the source cancels old work and suppresses obsolete presentation. Shutdown waits for pending pickers and jobs, and committed output remains intact.

Shared progress and cancellation remain live-localized. Ordinary file and merged-table writes share one serialized export status area; voice export has independent progress beside its playback controls. Voice export does not start or stop playback.

## Verification

Implementation is ready for integration; build and runtime verification are pending. Focused tests cover streamed TSV publication, copied GUI selections, deferred CLI production, exact text/JSON parity, cancellation and preservation of existing files on failure. The existing dialogue operation tests cover digest and length changes, refused overwrites, cancellation, retained outputs and invalid source identities.

Native acceptance still needs the actual application: each format and selection scope; matched, missing and ambiguous dialogue rows; selection changes during a picker/job; source replacement and window shutdown; cancellation; and live language changes with unopened format choices. This document does not claim those checks have passed.

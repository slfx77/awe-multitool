# Bounded GLB preparation adoption

Source **9fcce69**, tested adoption **150c111**, uses Shared
**3b7bfa0902ec5c27095f30e1a9bdefd8a6b8a96e**. Models, thumbnails and native CLI
capture check Shared's existing 256 MiB GLB input limit before allocation. The
shared bounded reader checks cancellation between at most 64 KiB reads. Raw
exports and compatibility capture retain their independent size policy. Shared
borrows the GLB during import; prepared scenes own their data after import.
Original export and fallback bytes, source identities and thumbnail fingerprints
remain unchanged.

Portable Release passes with 37 existing warnings, none in changed files.
All **106** selected native GLB, thumbnail, export-operation/job and
capture-command cases pass. Windows GUI Release passes with **zero warnings and
errors**. The GUI was compiled, not launched, for this component.

Receipts are in canonical Shared at
`TestOutput/archive-waveform-20260914/BoundedGlbAweBuild01`,
`BoundedGlbAweTests01` and `BoundedGlbAweGui01`; the last includes payload hashes.
Shared's corresponding Release and 120 import/admission/bounded-read cases also
pass. Raw deferred exports still allocate their complete source buffer; streaming
that path is a subsequent processing task. This does not complete AWE migration
or the six-milestone program.

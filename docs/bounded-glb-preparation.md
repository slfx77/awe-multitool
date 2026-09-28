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
pass. Deferred raw export streaming is implemented by the subsequent checkpoint
below. This does not complete AWE migration or the six-milestone program.

## Streamed deferred exports

Adoption **f357737** pins Shared **d30f97b0e5bc92ed33bc4eef86f7fa91fd926678**.
Deferred raw-GLB requests bypass in-memory model preparation and reuse Shared's
bounded staged stream publisher. They retain one source handle through copying
and publication, preserve the original header-only admission and zero triangle
count, and support output back to the same source path. The same header check is
reused by preview preparation. Prepared/native requests keep their existing
encoding policy and source-owned data.

Portable Release passes with 37 existing warnings and none in changed files;
all **76** selected tests pass. Thirteen new cases cover exact opaque bytes,
same-file export, replacement refusal, malformed-header rejection before output
creation, released handles and a 16 MiB source. Existing job checks retain partial
success and relative failure paths. Shared Release and **38** selected cases also
pass, including input ownership, read limits, cancellation and stage cleanup.

Windows GUI Release passes with **zero warnings/errors**. Compiled, not launched
for this component. Exact receipts and payload hashes are in canonical Shared's
`TestOutput/archive-waveform-20260914/StreamGlbAweBuild01`,
`StreamGlbAweTests01` and `StreamGlbAweGui01`.

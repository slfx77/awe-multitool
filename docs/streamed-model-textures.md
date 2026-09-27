# OMT-backed model textures

The existing ASE/Granny preview helpers and the registered Granny source readers
use different ownership and provenance contracts. The historical preview-helper
checks below do not validate the registered-reader change.

## Registered Granny source readers — September 27, 2026

Implementation `716063e4fa5fd4562e31f723c6b72b2a2e2652af` replaces the registered
`GrannyModelSourceTextures` resolver's whole-sibling byte cache with one retained
stream and one cached canvas catalog per resolver. The Shared pin is unchanged
at `f5db6e9`. Seekable sibling OMT occurrences remain on the exact already-retained
asset source; the resolver does not reopen a physical path. Conversion decodes
the selected canvas through `BorrowedBinaryReader.Slice` and the existing OMT
texture encoder. Inspection copies only selected encoded leaves into independent
image payloads. Loose-art reads and their existing precedence remain unchanged.

The `awt.granny.companion` version 1 record still contains the SHA-256 and length
of the **complete original sibling**, with its original source and occurrence
identity. One `SHA256.HashDataAsync` pass reads the entire sibling using bounded
working memory, then rewinds the retained stream before cataloging. This is a
compatibility I/O cost: it reads unrelated chunk bodies even when only one tiny
canvas is selected. This path does not use the preview helpers' exact-read
fingerprint contract. A retained stream also does not freeze external in-place
edits.

Known-length nonseekable occurrences use Shared `PreparedMediaFile` to stage the
exact input into an owned temporary file with bounded copy buffers. The original
stream closes after staging; the resolver retains a readable staged stream for
the hash, catalog and selected-canvas reads. Staging adds a complete source read
and temporary-file write before the hash pass. Unknown-length nonseekable
occurrences keep the previous bounded in-memory fallback, charged against the
remaining aggregate 128 MiB companion-cache budget. They do not gain unbounded
whole-container admission.

The conversion limit applies to the selected encoded canvas: at most 128 MiB,
with the existing aggregate 512 MiB decoded-RGBA admission unchanged. Inspection
retains its aggregate 128 MiB copied-image budget, 4,096 distinct image limit and
65,536-entry sibling catalog limit. Seekable and staged enclosing containers are
not rejected merely for exceeding the old 128 MiB byte-cache limit. Exact sibling
matching, ambiguous duplicate-name failures, original canvas ordinals, and the
first largest canvas on a size tie retain their existing behavior. Granny 1's
explicitly allowed single-texture fallback remains separate from Granny 2's
exact-match policy.

Production `GrnModelSourceReader` and `Gr2ModelSourceReader` now dispose the
texture resolver after their synchronous read. Resolver admission, hashing,
decode and cancellation failures also retire owned streams and prepared files.
Cancellation reaches staging, hashing, catalog selection and bounded leaf-copy
loops. Disposal leaves returned image data, native provenance and diagnostics
independent of the retired stream.

Nine new test cases are implemented but **unrun**: large seekable siblings with
small selected leaves in both inspection/conversion orders; full original hash
identity and bounded allocation; known-length nonseekable staging and cleanup;
truncated and malformed admission cleanup; seekable/nonseekable cancellation;
duplicate-name and stable-largest selection; and unknown-length nonseekable
compatibility. Existing Granny companion test scopes were updated to dispose
their resolver.

`GrannyCompanionStreamAweBuild01` timed out at the default 4 GiB memory admission
gate before compilation, with approximately 2.4 GiB free physical memory. It
provides no compile or test result. No tests or GUI checks ran for this slice;
build and focused-test verification remain outstanding. The receipt is under
canonical Shared `TestOutput/archive-waveform-20260914/`.

## Historical preview-helper implementation and evidence

The existing ASE and Granny preview helpers read OMT directory metadata and the
selected canvas through retained source handles and bounded range streams.
Allocation follows the selected decoded image and PNG, rather than the size of
every enclosing container searched. The existing decoder's range and geometry
checks remain in force; thumbnail-cache limits do not restrict model textures.

Their exact-read fingerprints observe those same metadata and pixel cursors. They do
not hash a second reopened copy or unrelated chunk bodies. Handles close after
each lookup, including cancellation and decode failures. The retained handle
survives pathname replacement but does not freeze external in-place edits.

Existing class bindings, loose-image precedence, shape-anchored container lookup,
duplicate-entry ordering, Granny sibling fallback and unrelated portrait exclusion
are preserved. A container texture cache now includes its source path and exact
entry identity: equal canvas names in different model containers no longer reuse
the first model's pixels. Cancellation reaches material lookup from Models,
Levels, capture and the corresponding portable preparation/export callers.

That implementation is `f15c388`, with cancellation/import cleanup in `74b8c65`
and Windows caller forwarding in `92822ef`. Its historical Shared pin was
`dacc231`.

- Portable Release at `74b8c65`: 24 existing warnings, zero errors.
- Focused material/preparation/export tests: **65 passed**, including all 15 new
  streaming cases; six explicit corpus cases were initially excluded.
- A separate explicit run passes the three selected material/idle-appearance
  corpus cases. The remaining three broad Granny loader corpus cases were not run.
  That run used the portable test payload built at `74b8c65`; the two subsequent
  source changes affect Windows-only callers.
- Windows GUI Release at `92822ef`: zero warnings and zero errors. This also
  verifies the previously pending Scripts shutdown-cancellation cleanup.

Receipts are canonical Shared `TestOutput/archive-waveform-20260914/`:
`StreamedTexturesAweBuild01/02`, `StreamedTexturesAweTests01`,
`StreamedTexturesAweCorpus01` and `StreamedTexturesAweGui01/02`.
The initial build exposed a missing test import and token-forwarding diagnostics;
the final checks above include their corrections. All used the default 4 GiB
admission gate, isolated one-node compilation and unchanged restore assets.

Sparse synthetic containers exercise allocation, exact selected pixels, cache
identity, fingerprint invalidation and handle retirement. These scoped checks
do not claim a complete performance benchmark, full corpus sweep, clean publish
or actual native interaction.

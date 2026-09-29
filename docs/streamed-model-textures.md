# OMT-backed model textures

The existing ASE/Granny preview helpers and the registered Granny source readers
use different ownership and provenance contracts. The historical preview-helper
checks below do not validate the registered-reader change.

## Retained loose and unknown-length companions — September 29, 2026

Runtime `3c75f6e`, tested at `4c3449c`, removes whole encoded loose-image
caching from the production Granny 1/2 conversion and preview resolver. The
Shared pin remains `7825bd3`. Both the GUI model preview and CLI conversion
already invoke these registered source readers.

Each loose occurrence is captured once with Shared `SeekableInputSnapshot`.
Identification, first-frame decoding and provenance consume that same captured
input. Ordinary non-PNG artwork uses the existing first-frame RGBA decoder and
PNG8 writer, preserving alpha classification. Original PNG output retains its
original encoded bytes. Explicit inspection also retains original bytes; mixed
inspection/conversion reuses the captured occurrence and charges its admission
once. Decoding never reopens a physical path or changed source occurrence.

Unknown-length forward-only sibling OMT inputs now use the same bounded snapshot
instead of a whole-input array. Copying computes the complete original hash in
the same pass. The existing 128 MiB aggregate companion admission still applies;
`BudgetedBytes` records charged input extent, not retained RAM. Known-length
staging and directly seekable sibling behavior are unchanged. Selected-leaf,
decoded-pixel and inspection limits remain in force.

Snapshots add bounded temporary-file I/O and live only for the reader scope.
Snapshot and sibling cleanup are attempted independently, with failed cleanup
retained for retry. Cancellation retires acquired inputs without taking ownership
of the caller's source or model input. Returned pixels, original inspection bytes
and provenance remain independent after retirement.

Validation at `4c3449c / 7825bd3`:

- Locked portable Release passes with 14 existing warnings and no changed-file
  diagnostics. Windows GUI Release passes with zero warnings and errors.
- All **103 affected cases pass**, no skips, including thirteen additional cases.
  Virtual 16/32 MiB loose inputs allocate less than 8 MiB on the measured thread;
  a virtual 32 MiB unknown-length sibling allocates less than 16 MiB. These are
  focused allocation bounds, not a complete performance benchmark.
- Checks retain exact pixels, soft alpha, original hashes and occurrences;
  mixed inspection/conversion survives backing-byte mutation without reopening.
  Cancellation and absent/false lengths cannot bypass admission or ownership.
- The registered Granny reader and Shared GLB writer preserve actual texture
  pixels and skin/mesh presence in independently reopened output.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/`
`GrannyRetainedStreamAwePortable03`, `Tests02` and `Gui01`, including actual
built-payload hashes. Portable01 records a test-only ambiguous image import;
Tests01 records the corrected use of legacy validation before source-unit
lowering (102/103 passed). Production behavior and pixel expectations were not
changed by either test correction.

No application launch, private-corpus sweep, native visual comparison, publish or
Linux/macOS execution was performed for this component. Nonlinear Granny 1
animation semantics and remaining AWE migration/quality/release gates stay open.

## Registered Granny source readers — September 27, 2026

Implementation `716063e4fa5fd4562e31f723c6b72b2a2e2652af` replaces the registered
`GrannyModelSourceTextures` resolver's whole-sibling byte cache with one retained
stream and one cached canvas catalog per resolver. The Shared pin is unchanged
at `f5db6e9`. Final runtime correction `bf67a08` waits safely on the asynchronous
hash and preserves combined retirement failures. Seekable sibling OMT occurrences remain on the exact already-retained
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
matching, legacy chunk-ID name suffixes, remaining ambiguous-name failures, original canvas ordinals, and the
first largest canvas on a size tie retain their existing behavior. Granny 1's
explicitly allowed single-texture fallback remains separate from Granny 2's
exact-match policy.

Production `GrnModelSourceReader` and `Gr2ModelSourceReader` now dispose the
texture resolver after their synchronous read. Resolver admission, hashing,
decode and cancellation failures also retire owned streams and prepared files.
Cancellation reaches staging, hashing, catalog selection and bounded leaf-copy
loops. Disposal leaves returned image data, native provenance and diagnostics
independent of the retired stream.

The nine new streaming cases pass within the 53 final companion/source-reader
checks at `bf67a08`. They cover virtual 129 MiB inputs and incoming stream origins,
exact selected pixels/payloads/occurrences, full original hashes, catalog reuse,
bounded allocation, known-length temporary-file retirement, failure/cancellation,
duplicate labels/IDs, stable-largest selection and unknown-length compatibility.
The initial duplicate fixture expected ambiguity before the established extraction
name suffixes. Correction `d51ff35` uses repeated IDs so the test exercises actual
remaining ambiguity; production selection rules were not changed.

## Sequential OMT model inputs — September 27, 2026

`5565e0a` repairs the registered OMT reader's assumption that every asset input can
seek. InstallShield supplies sequential streams for both stored and compressed
records. The reader now stages its existing borrowed input through Shared
`PreparedMediaFile`, then passes the seekable staged cursor to its existing parser.
It preserves the original context for shape selection, source occurrence, units,
inspection/conversion purpose, native detail, complete SHA-256 and coverage.
The reader never reopens or disposes the caller's input, source or cache. It
retires its own staged stream/file on success, failure and cancellation, retaining
both primary and cleanup errors when necessary. Seekable input still restores its
incoming position.

Sequential inputs require a known extent within the strict parser's 8-byte through
signed-32-bit limit, checked before staging. Unknown lengths remain explicitly
unsupported. Staging uses bounded memory but adds a complete temporary-file write
and read; this does not make full native-detail retention unbounded.

Twelve direct cases compare inspection/conversion and metadata/full-detail
results with seekable input, reject absent/invalid/mismatched lengths, preserve
original failures and exercise cancellation without taking borrowed ownership.
A separate actual `ModelWorkflow.InfoAsync` case reads compressed and uncompressed
cabinet records with duplicate filenames and different pixels. It checks exact
record identity, selected shape/census, original canvas hashes, retired operation
handles and continued source usability. All thirteen pass at `d51ff35`.

## Historical September 27 validation

- `GrannyCompanionStreamAweBuild04`: portable Release at **bf67a08 / f5db6e9**,
  14 existing warnings, zero errors and no changed-file diagnostic.
- `GrannyCompanionStreamAweTests02`: **143 broader Granny/OMT/model workflow
  cases pass** at `d51ff35`; two explicit corpus/Blender cases excluded.
- `GrannyCompanionStreamAweTests03`: **53 affected companion/source-reader
  cases pass** after the final hash/retirement correction at `bf67a08`.
- `GrannyCompanionStreamAweGui01`: Windows GUI Release at `bf67a08`, compiled
  successfully; no application launch or native visual acceptance is claimed.

Receipts remain under canonical Shared `TestOutput/archive-waveform-20260914/`.
Build01 stopped at memory admission before compilation; Build02 passed but its
first test run exposed two missing unit-option inputs and the duplicate-name
fixture assumption (140 passed, three failed, two excluded). Corrected fixtures
and final diagnostics are retained in subsequent commits/receipts. All runs kept
the default 4 GiB gate, isolated compilation and existing restore assets. These
results do not establish clean restore/publish, private-corpus or platform parity.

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

## Cabinet conversion and packaging acceptance — September 27

`OmtCabinetModelExportTests` now exercises the real Shared conversion and package
operations using compressed/uncompressed InstallShield occurrences. Three duplicate
original names retain collision-safe paths; a malformed middle record preserves
both successful GLBs. The tests independently read output geometry, unit transforms,
material-bound texture pixels, Blender manifest/binary entries and exact original
source bytes after cleanup. All three cases pass at AWE `23cab48` / Shared `b2ccb51`
in `FirstFrameAweTests03`. Blender is not launched by these package checks.

The initial filename-order assumption and later production memory stop remain
recorded in `FirstFrameAweTests01/02`; neither changed production sorting or admission.
See [bounded image thumbnails](bounded-image-thumbnails.md#verified-checkpoints)
for build and source boundaries. Native interaction and private-corpus/rendered
fidelity remain separate acceptance work.

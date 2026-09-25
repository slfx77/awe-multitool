# Scene and entity metadata export

The `scene` and `entity` commands publish decoded text and JSON through
`SceneRecordExportOperation` and `EntityRecordExportOperation`. These portable
application adapters implement Shared's executable-operation contract and use
`StagedStreamExport` to publish completed files. They are registered as
`scene.export-records` and `entity.export-records` in the capability report.

The application owns scene/chapter and generation-4 serialization. Shared owns
temporary-file lifetime, flushing, cancellation at publication and replacement.
Requests borrow parsed documents until execution completes; a scene caller must
also retain the source underlying any borrowed record-body ranges.

Text is streamed a row at a time. JSON uses a bounded pending buffer rather than
a second complete document tree and string. Entity properties retain the previous
case-sensitive last-assignment behavior and first insertion order; definition
files retain their reader's case-insensitive resolution. Text line endings, JSON
field order and escaping, UTF-8 without a BOM, filenames, relative destinations,
overwrite behavior and command reporting remain unchanged.

Cancellation or generation failure leaves an existing destination intact and
removes the operation's temporary file. Outputs already committed by earlier
items remain. Scene walk-grid export now passes the command token through the
existing PNG publisher. No new image encoder or Shared runtime implementation is
introduced.

Focused operation cases compare legacy output bytes and exercise cancellation
and failure after generation begins. Existing scene/entity CLI tests verify the
original commands and paths.

Scenes and Generation 4 expose PNG, decoded text and JSON in their existing
native export panels. PNG remains the default and keeps the established art/grid
eligibility and naming. Metadata does not require resolved scene art or a marked
walk grid. Selected and all-item actions capture format, source generation and
relative identity before opening the destination picker. Changing the selection,
format or language afterward does not rewrite the admitted job.

Both panes use Shared's existing typed export presenter and owned sequential job.
`RecoverableOperation` retains expected per-item errors as results, allowing later
items to finish; cancellation and unexpected faults stop the job. Terminal status
keeps confirmed writes and every failed relative path with its original error.
Live localization resolves the retained status again without rerunning exports.

Scene metadata opens and owns its own document through publication rather than
borrowing a preview that selection may retire. Generation-4 metadata closes its
read handle before serialization. Both delegate to the same staged serializers
used by the CLI, retaining earlier successful outputs and old destinations when
an individual write fails. Source replacement rejects pending picker results,
cancels admitted work and keeps its lease until retirement.

These GUI actions cover scene records, chapter indexes and generation-4 level
objects/properties.
The native Scripts browser also includes generation-4 definitions and recognized,
nonempty scripts beside existing GAM entities and decoded script/dialogue tables.
Shared search, type filters and structured details retain original file/row
identities. Definitions show every authored property and separately labeled
case-insensitive last-assignment results. Scripts show raw text, labels and tokens;
indices describe parsed nonblank rows, not physical source line numbers. Discovery
read failures appear with their paths in an expandable native panel.

Scripts selected/all exports capture parsed inputs and the original root before
opening the destination picker. They reuse `EntityRecordExportOperation`, with
`.def.txt` and `.script.txt` outputs preserving relative folders and distinguishing
same-stem inputs. Definitions export resolved properties; scripts export parsed
nonblank rows, matching the existing entity command. Shared recoverable jobs keep
successful outputs and report individual failed paths while later items continue.
Existing script/table CLI commands, bytes and exit conventions are unchanged.
Unlike scene exports, these fully parsed inputs need no live source to finish an
admitted write. Source retirement clears browser rows and disables new admissions;
an independently captured export may finish without reopening its original file.

The earlier definitions/scripts checkpoint `311ab4e`, exact Shared `4dd6281`, passes portable
Release (25 baseline warnings) and Windows GUI Release (13 baseline warnings),
both with zero errors. The initial implementation `779d47b` passes 69 affected
operation, CLI, discovery and presentation cases, including 269 definitions and
250 recognized scripts in Nighty Nightmare. Six presentation cases pass again at
`311ab4e` after diagnostic cleanup; the other change is the native presenter's
success-count callback. Receipts are recorded in Shared `WORKING-STATE.md`.
The native Scenes browser includes chapter indexes beside its existing scene
rows. Shared search and category filters cover chapter names, source paths and
authored scene-reference paths. Chapter details preserve original row order,
duplicate references and start markers. Missing, ambiguous, invalid and
outside-root references remain visible without navigation links. Chapter read
failures appear with their paths in an expandable native panel.

Resolved references open the exact original scene occurrence in the existing
native preview, revealing its browser row when visibility filters hide it.
Resolution first checks exact authored paths beneath successive chapter-directory
ancestors within the selected root, then permits a unique complete-path suffix.
It never substitutes a basename for an authored directory path. Reference
identity includes the accepted source generation and chapter-row occurrence;
source replacement invalidates navigation and retires the previous catalog.

Chapter exports reuse `SceneRecordExportOperation` and its existing text
serializer. GUI outputs use `.loc.txt`, preserving relative folders and avoiding
same-stem scene metadata collisions. The scene-format selector continues to
control scene PNG/text/JSON output; chapters always export text. Export all
captures the complete catalog, independently of visibility filters. Shared
recoverable jobs retain successful outputs and report individual failed paths.
Admitted Scenes jobs retain their source lease through retirement and cancel on
source replacement. Existing chapter CLI filenames, bytes and exit conventions
remain unchanged.

Chapter checkpoint `f9e925c`, exact Shared `4dd6281`, passes portable Release
(25 baseline warnings) and Windows GUI Release (13 baseline warnings), both with
zero errors. The initial implementation `50d7b47` passes 76 focused cases; 30
affected cases pass again at `f9e925c` after diagnostic cleanup. Corpus checks
preserve all 501 authored references across 38 chapters: 416 resolve to scanned
scenes and 85 remain explicitly missing. Synthetic cases cover duplicate
identities, ambiguity, invalid paths, stale domains, cancellation and partial
export failures. Receipts are recorded in Shared `WORKING-STATE.md`.

Interactive keyboard, language-change and source-replacement GUI acceptance
remains outstanding.

The entity command reads definitions and scripts incrementally from one file
handle, which closes before reporting or export. Shared's `ByteLineReader`
supplies LF-delimited byte lines using reads of at most 4 KiB. AWE retains its
Windows-1252 mapping, lone-CR behavior, duplicate-key resolution, raw script
lines and command vocabulary. Classification is retained with the parsed script
instead of decoding and splitting the source a second time.

Existing byte-array and decoded-text reader entry points remain available.
Stream readers borrow the current position, work without seeking, leave the
stream open and observe cancellation while reading and parsing. The CLI owns
and closes its stream. Discovery also receives the command token for definition
and script files. Individual synchronous filesystem calls cannot be interrupted.

Input scratch space is proportional to the longest line plus the fixed read
buffer; no complete encoded payload, decoded source string or split-line array
is needed by the CLI. Parsed records, strings and tokens still scale with the
document. The reader introduces no new format-specific line-length limit.

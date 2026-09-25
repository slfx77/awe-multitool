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
original commands and paths. GUI metadata-export adoption remains open.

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

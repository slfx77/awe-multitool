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
original commands and paths. This extraction does not change definition/script
input buffering or complete GUI metadata-export adoption.

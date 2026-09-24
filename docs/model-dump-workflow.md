# Normalized model document dumps

`mesh dump` reads one original model using AWE's registered source adapters and
streams Shared's complete normalized document as UTF-8 JSON. It performs
inspection-purpose reading without texture-pixel decoding, model exporter
selection or external tool discovery.

```text
AweMultitool mesh dump model.ase > model.json
AweMultitool mesh dump container.omt --omt-shape-ordinal 17 > shape.json
AweMultitool mesh dump game/models/body.gr2 --source-root game --granny-animation-source ./clips/Idle.gr2 --native > body.json
```

The output envelope is `{"schemaVersion":1,"document":{...}}`. The document
contains the normalized geometry, placements, materials, images, animation,
source identity, diagnostics and retained native state supplied by the reader.
Binary payloads are base64. Vectors are numeric arrays; matrices contain sixteen
row-major values. Repeated names remain distinct indexed objects.

`--native` asks the reader for full native retention instead of its metadata-only
default. All native state actually returned by the reader is serialized in either
mode; the default is not a filter that discards raw bytes from already-retained
rows. For ASE, full retention additionally carries the original source bytes.
Other formats follow their documented adapter coverage. A dump does not imply
that unknown source declarations have been interpreted or rendered faithfully.

`--source-meters-per-unit` is optional. Omitting it preserves unknown units rather
than introducing a scale assumption. `--source-root` scopes companion resolution
without rewriting the named input, including when both paths are relative to the
invocation directory. `--omt-shape-ordinal` and the existing explicit Granny
own/external animation and occurrence options keep their current semantics.

AWE supplies its existing readers, option capture, cache and memory estimate.
Shared owns content recognition, admitted source reading, serialization and
cleanup. The original source remains retained through serialization and returned
cleanup retries. The destination stream belongs to the caller and remains open.

Stdout contains only the document JSON. Source, serialization and cleanup
diagnostics go to stderr. A completed dump returns zero; ambiguous recognition
returns two; cancellation returns 130; other failures and cleanup failures return
one. Cancellation during terminal diagnostic reporting does not change an
already completed outcome.

The command streams directly to stdout. Cancellation, output failure or process
interruption can therefore leave partial JSON. Check the exit code before using
a redirected file; the command does not provide an atomic output-file commit.
Successful serialization establishes a document dump, not model-export or
rendered-output parity.

`ModelDumpCommandTests` covers command defaults, source/native choices, usage
errors, JSON-channel ownership and terminal cancellation reporting.
`ModelDumpWorkflowTests` covers reader-option snapshots, a relative source root,
and the actual checked-in two-triangle ASE fixture with both native-retention
modes. The bounded fixture uses a deterministic memory observer; normal
application admission policy remains unchanged.

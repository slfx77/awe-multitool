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

Run the inspection regressions against the built portable application's runtime
configuration after building the application and tests:

```powershell
pwsh -NoProfile -File tools/scripts/test-model-inspection.ps1
```

The portable application disables implicit JSON reflection. The ordinary test
host's default permits it, which previously concealed failures while retaining
Granny 2 pixel-layout integers and authored joint names. These values now use
explicit JSON primitive nodes; field names, values, ordering, budgets and output
ownership are unchanged. The script uses the pinned Shared build coordinator,
requires the actual reflection-disabled runtime configuration, and does not
rewrite configuration files or enable reflection.

At `23fd510` / Shared `3c89849`, all 71 selected unchanged tests pass under that
configuration. Before repair, 19 of the 21 texture-inspection cases failed at
`JsonArray.Add<int>`. The actual portable `mesh dump` of the LCP NewsReporter
model now exits zero with a complete 448,050-byte JSON document. Its source
SHA-256 is `5075c22256bb07187ac2fdbb7b12f9bd950a12b2bd79dfd029b06f034288aa28`;
no game payload is distributed. Receipts are in canonical Shared's ignored
`TestOutput/archive-waveform-20260914/GrannyDumpReflectionBaseline01`,
`GrannyMetadataAweTests01` and `ReporterPortraitInspection01` directories.
This verifies inspection, not a new anatomy profile or rendered portrait.

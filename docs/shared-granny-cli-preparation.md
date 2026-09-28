# Granny conversion preparation

The Granny CLI now invokes the registered `model.granny.prepare-conversion`
and `model.granny.prepare-animation` operations. These reuse `GrannyModelLoader`
and the existing Granny builders used by interactive preparation. Shared still
owns operation dispatch, normalized export and atomic publication; AWE owns
format interpretation and command compatibility.

The extraction preserves command options, animation preflight, source identity,
relative destinations, texture ordering, per-model failures and summary counts.
Conversion permits a static Granny 1 result when `--animate` finds no clip;
interactive explicit animation remains strict. Granny 2 texture output still
precedes model construction. Observer failure and cancellation prevent later
model publication without deleting successful texture outputs.

Encoded input is read in cancellable chunks but retained by the existing parsers.
This does not complete the plan's broader streaming requirement. Direct CLI
conversion retains its existing representable-array ceiling, while interactive
and explicit Granny 1 companion loading retain their 512 MiB ceiling.

## Verification checkpoint

Initial implementation: `e54296d`; analyzer and synthetic-fixture corrections:
`c615c03`. Exact Shared pin: `8b0ff66`.

The locked portable build passes with 14 existing warnings and no errors. The
first explicit corpus run passes 42/44 cases without skips. Its two failures
expose earlier behavior outside preparation dispatch:

- Managed Bink decoding already exports the snack texture. The previous test
  expected it to be skipped; the replacement checks the exact fixture and decoded
  RGBA hashes, dimensions, output identity and summary counts.
- The unlit `ikp6` mesh contains 246 nonfinite normals. Direct invocation of the
  pre-extraction parser/builder path also fails export. An export-only normal
  placeholder policy is being integrated; geometry and source data remain intact.

Receipts are in canonical Shared's
`TestOutput/archive-waveform-20260914/GrannyOperationAwe*`, with the independent
direct-preparation probe in `GrannyDirectPreparationProbe01.json`.
Final repair checks and Windows startup remain pending at this checkpoint.
The full AWE migration and six-milestone program remain incomplete.

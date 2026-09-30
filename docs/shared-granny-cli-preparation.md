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

## Unlit export repair

The shared-export adapter retains primitives whose explicit unlit material does
not use their nonfinite source normals. Export-only preparation replaces those
components with finite storage placeholders and records original Float32 bits,
original vertex identities and the policy in primitive metadata. Triangle indices,
positions, UVs, morphs and complete skin bindings remain intact, including
unlit degenerate geometry. Existing finite normals are unchanged by preparation;
subsequent normal normalization/smoothing retains the established export policy.

The reported shading error bound is zero under the retained unlit material.
No source direction is recovered for relighting. Lit primitives, missing explicit
materials and native preview admission remain strict. Source buffers are never
modified. A source metadata collision or cancellation cannot publish a partial
prepared result.

## Verification checkpoint

Initial extraction: `e54296d`; loader and fixture corrections: `c615c03`;
export repair: `4afb2d2`; analyzer cleanup and tested runtime: `b39d65a`.
Exact Shared pin remains `8b0ff66`; Shared runtime did not change.

- Locked portable Release passes with 14 existing test warnings and no errors.
- The explicit focused run passes **82/82 cases with no skips** at `4afb2d2`.
  It includes the unchanged cross-generation output-identity regression, staged
  Granny sources, exact Bink texture pixels, partial outputs, animation selection,
  complete skin influences and serialized normal provenance.
- The nine affected normal-recovery cases pass after the behavior-neutral analyzer
  cleanup at `b39d65a`. No new warnings remain.
- Locked Windows Release passes with **zero warnings and errors**. The actual
  application starts, opens the existing archive fixture and renders its native
  Granny preview. PID41000 is left open in Assets with no export checks selected.

Initial failed checks are retained. The obsolete Bink-skip expectation predates
this extraction: the existing managed decoder already handles the snack texture.
The replacement test verifies its exact source and decoded RGBA hashes. The
independent old-style parser/builder probe also reproduces the ikp6 export failure
(246 nonfinite normals in its unlit first mesh), separately from operation dispatch.

Receipts are in canonical Shared's
`TestOutput/archive-waveform-20260914/GrannyOperationAwe*`, with the independent
probe in `GrannyDirectPreparationProbe01.json`. The Windows launch records seven
payload hashes. This scoped startup check does not repeat full interactive
animation/lifecycle acceptance. Encoded payload streaming, private-game fidelity,
current callable reviews, platform/release gates and the full six-milestone
program remain open.

## Character writer adoption — September 30, 2026

Tests `ea70167` and pin adoption `0239331` use exact Shared `b3305e0f`.
The canonical application passes locked Full portable Release compilation with
566 warnings and zero errors. This does not update the already-open Windows GUI
or establish clean-quality/release acceptance.

The six new production cases independently exercise Jimmy, Cindy and Reporter
with their selected idle files through the registered GLB and Blender writers.
All six execute with present private fixtures; none pass or skip. Jimmy/Cindy
source endpoint/interval certificates still exceed the unchanged `1e-6` budget
in both formats. Reporter GLB still rejects ordinary matrix/basis animation.
Reporter Blender first encounters memory admission; its isolated retry writes
successfully but cannot start the separate saved-file readback below 4 GiB free.
That readback remains unverified. No failed case or numerical limit is relaxed.

Canonical Shared receipts `WriterCorpusAweBuild01`, `WriterCorpusAweTests01` and
`WriterCorpusReporterBlender02` retain the results. The build's `launch-source.json`
and `loaded-payload.json` identify actual compilation after the pin commit,
separately from its earlier receipt-wrapper start. Shared's focused synthetic and
native hierarchy checks pass as recorded in `docs/granny-numeric-curves.md`;
they do not close these actual consumer failures. Next: source numeric-store
bounds, retained GLB matrix/basis lowering, then the unchanged six corpus cases.

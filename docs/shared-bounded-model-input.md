# Shared bounded model inputs

September 30, 2026. Runtime implementation `e7d78c0`, corrected test fixture
`0f63985`, exact Shared pin `527ee4ad` (source-identical IO component from
canonical `07ebd04a`). See the canonical component record at
`../Multitool.Shared/docs/shared-bounded-input.md`.

The ASE reader now delegates encoded input reads to Shared. Its existing donor,
appearance, encoded-companion and Granny callers use the same bounded reader.
Seekable streams use one payload allocation; forward-only streams fill bounded
chunks. Original bytes, hashes, occurrence identity, cancellation and borrowed
ownership remain explicit. Format decoding and existing budgets stay in AWE.

Full portable component compilation passes. Shared input tests pass 55 cases;
affected AWE suites pass 121 with two failures in the new oversized-field test
fixture. The corrected fixture splits that field without shrinking the total
input below a chunk. Its normal test rebuild/rerun remains pending, as does the
Windows application refresh. Two lightweight correction attempts were rejected
by profile configuration or absent separate Fast references; no corrected test
or runtime payload was published by those attempts. Preserve their receipts.

The generated 4 MiB + 1 byte allocation comparison preserves bytes, SHA-256 and
borrowed ownership across three paired trials. Allocated reader bytes fall from
20,971,832 to 4,194,336 for seekable input and 8,392,400 for forward-only input.
This is allocation measurement, not peak memory or a timing benchmark. The probe
uses an explicit 1 GiB threshold; normal compilation retains 4 GiB admission.

Follow-up `ModelInstancesPortable01` builds AWE runtime `9e3bfc2a` with zero
warnings/errors, including a separate imported-GLB placement-count repair. Its
test build times out before compilation at 4 GiB admission. Next: normal Full
AWE.Tests build, the corrected input and new placement-count cases, then the
Windows application build. See [placement-count scope](shared-model-instance-counts.md). Do not rerun unchanged passing reader suites
or expand the abandoned Fast-profile workaround. No UI layout change or new GUI
capture is claimed here; latest actual screenshots remain in canonical Shared
`docs/awe-visual-review-20260930.html#native-commands`.

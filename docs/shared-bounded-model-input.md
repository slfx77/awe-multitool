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
input below a chunk. The corrected cases later pass in ModelInstancesTests03,
and ModelInstancesWindows01 passes Windows Release with zero warnings/errors. Two lightweight correction attempts were rejected
by profile configuration or absent separate Fast references; no corrected test
or runtime payload was published by those attempts. Preserve their receipts.

The generated 4 MiB + 1 byte allocation comparison preserves bytes, SHA-256 and
borrowed ownership across three paired trials. Allocated reader bytes fall from
20,971,832 to 4,194,336 for seekable input and 8,392,400 for forward-only input.
This is allocation measurement, not peak memory or a timing benchmark. The probe
uses an explicit 1 GiB threshold; normal compilation retains 4 GiB admission.

Follow-up `ModelInstancesPortable01` builds AWE runtime `9e3bfc2a` with zero warnings/errors, including a separate imported-GLB placement-count repair. The subsequent memory-gated attempt is retained. After memory recovered, `ModelInstancesTests03` passes all 19 affected input/placement/preparation cases and `ModelInstancesWindows01` passes Windows Release. Actual synthetic native picks, history, 96 placed triangles and normal disposal pass; see [placement-count scope](shared-model-instance-counts.md) and the canonical visual review's `#model-instances` section. This does not establish new private-game fidelity.

## Fingerprinted ASE text

AWE `9f12960` adopts Shared `8ecc8b7c`, whose four text-streaming files match canonical `2c36dde5` exactly. The ordinary ASE parser and donor index already call `SourceFileRead.ReadAllText`. The helper now decodes and hashes fixed 64 KiB raw chunks, preserving the ordinary transcript, BOM/malformed-byte decoding, captured extents and cancellation/handle ownership. It no longer retains a complete raw array beside decoded text; the parser still retains the full text string.

Canonical Shared passes 129 source/fingerprint cases. Consumer `StreamedTextAwePortable01` passes Full Media, application and test compilation (201/0/16 existing warnings respectively; zero errors). Its first runner invocation rejects an invalid interior wildcard without executing tests. Harness correction `StreamedTextAweTests01` reruns the already-built exact eight ASE classes: 132 passed, none failed/skipped, covering parsing, donors, source identity, textures and appearance. `StreamedTextAweWindows01` passes Full Windows Release with zero warnings/errors. `StreamedTextAweCapture01` renders the synthetic ASE through the production native CLI and matches every pixel of the retained 480x320 baseline. All owned checks are terminal; wider GUI/private-game/platform/release coverage remains open.

One generated 4 MiB + 1 UTF-8 input, including BOM and malformed ending, allocates 21,025,224 bytes through the old text path versus 16,995,432–17,002,336 through the new path (about 19.1% less). Exact text, independent raw fingerprints and handle release match in every paired trial. This measures current-thread managed allocation only, not RSS or time. The text component and its checks use ordinary 4 GiB admission. Clean recursive builds, publishes and wider platform/corpus coverage remain separate.

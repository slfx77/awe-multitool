# OMT-backed model textures

ASE and Granny material resolution now reads OMT directory metadata and the
selected canvas through retained source handles and bounded range streams.
Allocation follows the selected decoded image and PNG, rather than the size of
every enclosing container searched. The existing decoder's range and geometry
checks remain in force; thumbnail-cache limits do not restrict model textures.

Exact-read fingerprints observe those same metadata and pixel cursors. They do
not hash a second reopened copy or unrelated chunk bodies. Handles close after
each lookup, including cancellation and decode failures. The retained handle
survives pathname replacement but does not freeze external in-place edits.

Existing class bindings, loose-image precedence, shape-anchored container lookup,
duplicate-entry ordering, Granny sibling fallback and unrelated portrait exclusion
are preserved. A container texture cache now includes its source path and exact
entry identity: equal canvas names in different model containers no longer reuse
the first model's pixels. Cancellation reaches material lookup from Models,
Levels, capture and the corresponding portable preparation/export callers.

Implementation is `f15c388`, with cancellation/import cleanup in `74b8c65` and
Windows caller forwarding in `92822ef`. The Shared pin remains `dacc231`.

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

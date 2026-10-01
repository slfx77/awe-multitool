# Static Granny 2 conversion and source animation selection

AWE runtime `ec771637` adopts Shared `0478fea3`. Eligible static Granny 2 models
now pass through the application CLI to the shared GLB writer. Original raw
transforms, influence bytes and normals remain in bounded source metadata;
the writer checks the prepared output against source-space evaluation.

The existing animation options retain their defaults. The reader independently
counts original root animation declarations before selection, records each clip
ordinal and distinguishes default bind pose, explicit bind pose, own clips and
external clips. Unselected clips remain native-only; unknown declarations remain
unknown. A rest-only prepared document is not evidence of a static source.

Shared retains at most sixteen bounded reader warnings through terminal results,
with an explicit omitted count. CLI and GUI text summaries use the same formatter;
the existing compact JSON fields and exit codes remain unchanged. This increment
does not constitute GUI interaction or complete localization acceptance.

The original Lights Camera Pants PC `trashcan_model.GR2` is 77,527 bytes,
SHA-256 `1f1f4f2b053f80480b23b5ff71b868269bcc366a997f56ddebc2a113601e24d8`.
Its original root declares zero clips. The corpus test writes and reopens the
GLB, checking 240 vertices, 324 triangles, UVs, embedded texture, unlit material,
original normal bits and bounded positions after input retirement. No clips were
removed. The CLI report bounds position displacement at `3.815846468107123e-6`
against the unchanged `0.0005` allowance and normal direction at
`0.00040615291508183535` degrees against `0.1` degrees. These bounds do not establish
original-game lighting or pixel equivalence. The missing authored network-path
companion is reported; the retained embedded image supplies this presentation.

The first real CLI check exposed reflection-only anonymous metadata serialization
that the test host had allowed. Both calls now use Shared's generated primitive
JSON contracts; tests disable reflection like the portable application. The
bone/clip metadata schema is unchanged. Earlier failures remain in the receipts.

Current checks: locked Full portable build has zero warnings/errors; the test
build has sixteen existing warnings, zero errors, and all 130 selected cases pass
without skips. Windows Release compilation and actual native offscreen capture
of the saved CLI output pass. The capture is not an interactive GUI check.

[Actual capture and review](../../Multitool.Shared/docs/awe-visual-review-20260930.html#static-granny2)
and [source/payload receipts](../../Multitool.Shared/docs/validation/awe-static-granny2-adoption-20261001.json)
identify the separate runs. Historical 129-case and nine-case runs overlap these
cases; their totals are not additive.

The later [native placement-binding correction](granny2-native-placement-binding.md)
admits differing group/model placements on the qualified ordinary control path
and retains source accumulation flags. Animated raw Granny 2 export, independent
Blender conversion, other controller modes, rigid attachments and the remaining
application/release gates stay open. This static increment does not complete AWE migration.

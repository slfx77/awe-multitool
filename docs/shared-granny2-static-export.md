# Static Granny 2 conversion and source animation selection

Current adoption is AWE `519d063` with Shared `11008b63`. The registered GLB
and Blender writers now have independent tests for the original Reporter model
and external idle clip. Both real-asset conversions still fail: GLB cannot
certify a stable-to-SVD factor transition, and Blender's computed rest-position
bound is `0.03554255959368865` meters against `0.0005`. This is a bound failure,
not a measured displacement in a saved file; no output was published. The
separate Blender CLI attempt stopped at memory admission before conversion.

Shared's 14 focused affine-conversion cases pass, including the mixed-magnitude
regressions. They do not complete Reporter conversion, Granny 2 own-animation
preview support, or GUI and release acceptance. The existing four Granny 1
corpus cases are preserved. Exact checkpoints and retained failures are in the
[current foundation record](../../Multitool.Shared/WORKING-STATE.md).

The earlier static checkpoint `b3613aa` adopted Shared `056372df`. Eligible static Granny 2 models
now pass through the application CLI to the shared GLB writer. Original raw
transforms, influence bytes and normals remain in bounded source metadata;
the writer checks the prepared output against source-space evaluation.

Rigid attachments retain their original palette binding in the prepared scene.
For eligible static conversion, Shared lowers that binding into the destination
candidate and checks its complete position/normal bounds. Source metadata uses
version 2 when a rigid binding is present, preserving original node, skin,
palette ordinal, joint identity and exact inverse-bind bits. Documents without
rigid bindings retain version 1. The original trashcan corpus writer passes
with the new adapter and verifies this metadata; no source clip is discarded.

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
removed. The earlier recorded CLI run bounds position displacement at `3.815846468107123e-6`
against the unchanged `0.0005` allowance and normal direction at
`0.00040615291508183535` degrees against `0.1` degrees. These bounds do not establish
original-game lighting or pixel equivalence. The missing authored network-path
companion is reported; the retained embedded image supplies this presentation.

The first real CLI check exposed reflection-only anonymous metadata serialization
that the test host had allowed. Both calls now use Shared's generated primitive
JSON contracts; tests disable reflection like the portable application. The
bone/clip metadata schema is unchanged. Earlier failures remain in the receipts.

For the earlier `ec771637` / `0478fea3` visual checks, the locked Full portable
build has zero warnings/errors; the test
build has sixteen existing warnings, zero errors, and all 130 selected cases pass
without skips. Windows Release compilation and actual native offscreen capture
of the saved CLI output pass. The capture is not an interactive GUI check.

[Actual capture and review](../../Multitool.Shared/docs/awe-visual-review-20260930.html#static-granny2)
and [source/payload receipts](../../Multitool.Shared/docs/validation/awe-static-granny2-adoption-20261001.json)
identify the separate runs. Historical 129-case and nine-case runs overlap these
cases; their totals are not additive.

The later [native placement-binding correction](granny2-native-placement-binding.md)
admits differing group/model placements on the qualified ordinary control path
and retains source accumulation flags. The later rigid-binding adoption passes
all 154 focused application cases with a full locked portable dependency build;
[exact results](../../Multitool.Shared/docs/validation/rigid-skin-binding-20261001.json)
keep this separate from the earlier rendered output. Animated raw Granny 2
export, independent Blender conversion, other controller modes, original rigid
GPU fidelity and the remaining application/release gates stay open. This static
increment does not complete AWE migration.

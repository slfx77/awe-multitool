# Native quantized GLB import

AWE `a216b18` pins Shared `3c89849`. Imported `KHR_mesh_quantization` geometry
uses the existing Models, thumbnail and native capture preparation, removing that
browser fallback. Shared validates declarations, attribute encodings and alignment
before its existing decoder expands samples. Node, skin and texture transforms
remain separate; morph directions retain their delta magnitudes. AWE adds no
decoder or renderer. UV morphs and unrelated unsupported extensions remain
explicit capability failures.

At `e781e13 / 041b0a7`, 54 focused preparation, thumbnail, capture-admission,
input-budget and original-export cases pass. New cases verify exact coordinates,
signed endpoints, material binding, a nonzero default scene and original-byte
export after source-file replacement. The final pin changes only Shared's test
fixtures; runtime source is identical. Shared's own 37 focused cases pass at
`3c89849`. Initial runs corrected reflection-dependent test JSON, an invalid
empty scene array and new test analyzer warnings; production was not relaxed.

`QuantizedGlbAweGuiBuild01` passes locked Windows Release at the final pin with
26 existing dependency warnings and zero errors. `QuantizedGlbAweNativeCapture01`
uses the actual command with `--renderer native`; the independent 1,384-byte GLB
renders a visible green triangle at its authored node scale and placement.
PID44592 exits zero and is absent. No interactive GUI, private-game or numeric
GPU-fidelity claim follows from this capture.

Other receipts: `QuantizedGlbAweBuild01/02`, `QuantizedGlbAweTests01/02` and the
corresponding Shared receipts under canonical Shared
`TestOutput/archive-waveform-20260914/`. This increment leaves the broader AWE
portrait, rendering, workflow/lifecycle and release gates open. The shared
[implementation boundary](../shared/Multitool.Shared/docs/native-viewer-migration.md#quantized-glb-geometry)
records the supported source representation.

# Authored scene-grid export

AWE `47d6047`, with analyzer cleanup `0502ac3`, retains Shared pin
`069452bc4c6c52ea5a2326b07dca2ba4c4767d07`.

The Scenes export selector now offers **Walk grids and tile maps (PNG)**.
The native browser and `scene --grid` both execute `map.scene.export-png` through
`AweOperations`. The CLI's separate record loop, rasterization and PNG calls are
removed. Shared owns staged PNG publication, executable registration, native job
progress/cancellation and source leases; AWE owns scene parsing and grid colors.

Exports retain relative folders, authored grid numbering, record offsets,
malformed/default-grid skips and the established palette. Unknown nonzero cells
remain opaque black. Repeated tile maps preserve the existing ordered overwrite
of `<stem>.tilemap.png`. Errors/cancellation stop later records while preserving
completed files. CLI attempted-output counters remain distinct from completed
publication results. Borrowed documents stay open; factory-owned documents retire
on success, failure or cancellation.

The GUI captures source generation, format and output requests through the
existing browser job. Grid exports do not require companion art or depend on art
layer visibility. Chapters retain their `.loc.txt` behavior, and Gen4 explicitly
rejects the scene-specific format. Shared `BindChoice` owns live selector captions.

## Validation

- Locked portable Release passes. All 49 selected operation/CLI cases pass at
  `47d6047`, including unchanged `SceneRecordExportCommandTests`. The nine affected
  operation cases pass again after cleanup at `0502ac3`; no skips.
- Final portable build retains 14 existing warnings, zero errors and no changed-file
  diagnostics. Locked Windows Release passes with zero warnings/errors.
- Actual rebuilt AWE starts, discovers all three synthetic scenes, retains the
  selected occurrence and displays/selects the new native export choice.
  Batch publication is pending the Windows folder-picker handoff; no completed GUI
  export or live-language interaction is claimed yet.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/SceneGridAwe*`.
`GuiSceneGridExport01` contains three 312-byte scenes with recorded hashes; no
private corpus or executable payload copies were created. `SceneGridAweGui01`
records seven actual output payload hashes and the launched process.

Private scene fidelity, source replacement during a GUI export, broader keyboard/
DPI/localization coverage and current callable reviews remain open. This completes
the processing extraction; full application migration and release acceptance remain
separate.

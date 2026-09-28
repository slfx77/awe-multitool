# Authored scene-grid export

## Scenes export command ownership — September 28, 2026

Selected and complete-catalog scene exports now share the existing complete-action
owner, covering destination capture, processing, status and source-lease cleanup.
The source lease starts before the picker; original selection, current composite,
layers, format and scene/chapter order remain captured. Destination Browse has its
own owner. Selection/catalog refresh cannot reopen export admission mid-command.
Shutdown cancels exports/scans/renders, drains actions before their presenter,
then drains jobs before releasing preview controls and the current document.
Unexpected cleanup exceptions settle the public shutdown task.

AWE runtime `e639aee`, unchanged Shared pin `2efa1a6`, passes locked Windows
Release with zero warnings and zero errors. Receipt: canonical Shared
`TestOutput/archive-waveform-20260914/MapOwnersAweGuiBuild01`. This batch changes
WinUI composition only; portable operations, CLI behavior and XAML are unchanged.
No new GUI interaction or portable test run is claimed. Pending-picker source
replacement/shutdown, cancellation and actual exports remain interaction checks.

## Gen4 export command ownership

Gen4 selected/all exports now use Shared's existing `ExclusiveWorkflowOperation`
for the complete destination-picker, job and input-lease lifetime. The captured
source lease starts before picking; source generation, selected entries and format
cannot be retargeted by later selection changes. Destination browsing has an
independent shared owner. The local `_exportUiActive` state is removed, so loading
a replacement source cannot reopen export admission while the old action still runs.

Previously the selected/all export handlers awaited destination capture outside
the pane's pending-work list. Shutdown now stops admission, requests cancellation,
drains complete actions and only then retires their presenters and borrowed
controls. Existing scan/render tracking, writers, relative paths and CLI behavior
are unchanged.

AWE `fdbd029`, unchanged Shared pin `2efa1a6`, passes locked Windows Release
with zero warnings or errors. Actual Gen4 export publishes the marked 512×512 PNG
at its source-relative path, skips the empty-grid fixture and matches every expected
RGBA pixel. Export controls recover and status reports one of one output. PID 42100
closes normally. The check exposed a blank unopened format caption.

AWE `8865a1c` fixes that caption with Shared's existing `BindChoice`, also used by
Scenes. Its final locked Windows Release again has zero warnings or errors. A fresh
normal interactive launch paints correctly without maximizing; the Gen4 Export
inspector shows "PNG image" before opening the dropdown. PID 61948 closes normally.
No export rerun was needed for the two-line caption-only change.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/Gen4Owners*`.
Earlier hidden launches' black captures/input-geometry recovery remain recorded;
the normal launch did not reproduce them. No new portable tests were added because
this change affects WinUI-only wiring. Pending-picker replacement/shutdown and
live language-change interaction remain explicit acceptance gaps.

## Shared destinations across asset workflows — September 28, 2026

AWE `ead4c9c` pins canonical Shared `ac42ed0`. The shared `OutputFolderControl`
now owns typed-path capture, optional picker admission, duplicate-request rejection,
inner-input availability and late-result lifetime checks. Scenes removes its local
picker controller. Audio, Textures, Models, Levels, Scripts, Gen4 and Files adopt
the same control beside their existing export commands. Each field lasts for its
pane instance; no global setting is added. Source generations, captured inputs,
options and executable operations retain each workflow's existing policy. TSV
save-file dialogs and independent recovery/setup inputs remain separate.

The locked Windows Release build passes with 26 existing warnings, zero errors
and no changed-file diagnostics. `ExportDestinationsAweGui01` identifies the
committed source and seven actual payload hashes. The sole AWE launch, PID47928,
exposes Scripts' native destination controls and verifies Textures' inline
relative-path rejection, direct export without a picker, and destination/preview
retention through navigation and live pseudo-localization. Independent readback
matches all 64×64 RGBA pixels of `loose/png-fallback-green.png`; one output exists.
Completion captions localize correctly. System-default language was restored and
the process closed normally. Initial capture was occluded/black and recovered
after activating/maximizing this same window; no relaunch occurred.

Portable/CLI code is unchanged, so portable suites were not repeated. Optional
picker cancellation/replacement and exports in the other adopted panes remain
interaction gaps; this focused check does not establish full application acceptance.

## Editable destination and GUI export — September 28, 2026

AWE `a1ae2fc` adopts canonical Shared `294f34d`'s `OutputFolderControl` in
the Scenes export inspector. A typed absolute destination starts the existing
export operation directly; Browse remains optional, and an empty field retains
the existing picker behavior. Relative/invalid paths receive an inline message.
The field is retained for the pane's lifetime, including navigation and language
changes, without writing a global setting. Source-generation admission, owned
input retirement, output planning and portable/CLI processing are unchanged.

The actual Windows GUI exported the existing three-scene synthetic fixture
without a PickerHost interaction or owner click. Independent readback confirmed
exact RGBA pixels in `a/room.grid0.png` and `b/room.grid0.png`, both 4×4, with
the default grid skipped and no extra files. Relative-path validation, destination/
format/preview retention, and live common-caption pseudo-localization passed.
System-default language was restored; PID29484 closed normally after the one
announced launch.

That interaction exposed raw `Operation.Export.Completed` status text. Shared
`81fd7f9` fixes catalog routing for recoverable export captions while preserving
application-owned captions, captured values and live language changes. AWE
`854bb96` adopts that exact pin. All 13 focused Core cases pass; test-only analyzer
cleanup at Shared `0211138` passes its four affected cases. Final Core build has
46 existing warnings; both Windows builds have 26 existing warnings and zero
errors, with no diagnostics in the changed files. The final caption repair was
compiled into AWE but not relaunched; fresh visual confirmation remains open.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/OutputFolderAweGui01`
(actual launch, interaction and exact output readback), `OutputFolderAweGui02`
(final build), and `ExportStatusCore*`. No processing/CLI suites were repeated
for the destination control; the earlier extraction tests below remain applicable.
Other workflows can adopt the shared control; their pickers were not changed.

## Processing extraction checkpoint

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
  At this checkpoint batch publication was pending the Windows folder picker.
  The newer editable-destination check above completes that synthetic GUI export
  and live-language interaction; it does not establish private-corpus parity.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/SceneGridAwe*`.
`GuiSceneGridExport01` contains three 312-byte scenes with recorded hashes; no
private corpus or executable payload copies were created. `SceneGridAweGui01`
records seven actual output payload hashes and the launched process.

Private scene fidelity, source replacement during a GUI export, broader keyboard/
DPI/localization coverage and current callable reviews remain open. This completes
the processing extraction; full application migration and release acceptance remain
separate.

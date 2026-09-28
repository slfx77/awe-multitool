# Shared scene and grid catalog tables

September 28, 2026. AWE implementation `675eae1`, first tooltip correction
`4c723f1` and final runtime `f699fee` retain exact Shared pin
`33f64e8793067b4c566f9a2bd5fc41568a2f973f`.

Scenes and Gen4 now compose Name, Kind and Path columns with Shared's existing
`FileTableBehavior`. Shared owns sorting, column resizing, cell copying and the
single visible projection. The extra `BrowserFilterController` instances are
removed. Search remains literal and case-insensitive; whitespace-only queries
match every currently enabled category. Localized labels never become sort keys.

Original `SceneBrowserItem` and `Gen4LevelEntry` references remain authoritative.
Sorting and filtering restore the logical selection without replacing its map,
chapter, layer state or export target. Hidden selected rows retain their preview.
Chapter links reveal the exact resolved scene through current filters. Full export
catalogs retain source order independently of table display order. No readers,
processing, CLI contracts, framework APIs or other consumer pins changed.

The existing narrow browser widths remain; a horizontal viewport exposes the
remaining columns and resized widths. Gen4 retains object/property counts in its
row summary and complete tooltip. The tooltip explicitly binds its source row
and uses `Workflow.Window.Localization.Bind` because popup content has no
visual-tree localization owner. It updates with the existing window's language.

## Focused validation

All three committed Windows Release builds pass with **zero warnings/errors**, using
locked restore. `CatalogTablesAweGui01` identifies `675eae1`; `Gui02` identifies
`4c723f1`; final `Gui03` identifies `f699fee`. Each launch records seven hashes of its actual output payload. All
receipts are in canonical Shared `TestOutput/archive-waveform-20260914/`.

Gui01 actual interaction verifies four scene/chapter occurrences and two Gen4
levels; ascending name/kind sorting; retained chapter and native marked-grid
previews while filtered; chapter navigation into the exact hidden scene; and
horizontal access to the path column. The marked grid has 2,100 source cells.
It exposed the tooltip's missing metadata. The initial monitor-capture error
recovered after reselecting the current window.

Gui02's focused tooltip check still showed only the path, proving the first
DataContext fix insufficient. Gui03 verifies the repaired path and complete
object/property/grid metadata visually and in the accessibility tree. Switching
to pseudo-localization updates the tooltip, headers and row labels while retaining
the selected source, ascending Kind order, 95.1% zoom and 2,100-cell map. System
default language was restored. PID55280 remains open on Walk grids; the previous
three AWE instances closed normally.

`GuiCatalogTables01` contains about 0.5 MiB of independently encoded synthetic
inputs, with file sizes and SHA-256 identities in its manifest. No private game
data or executable payload copies were created. Portable processing and test
source are unchanged, so their suites were not repeated for this GUI-only change.

This is component integration evidence, not full AWE migration or release
acceptance. DPI variants, large-catalog virtualization, source replacement during
rendering, keyboard sorting, copy/keyboard-resize interaction and current callable reviews remain
outside these focused checks.

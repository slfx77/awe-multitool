# Shared native Recovery results table

September 28, 2026. AWE runtime `ff65939` consumes exact Shared `be912d0`.
This is a Milestones 2/5 presentation adoption; recovery processing was already
implemented and remains unchanged.

Recovery results now instantiate Shared's existing `FileTableBehavior` for native
sorting, filtering, resizing, fit-to-content and cell copy. Columns show name,
kind, source offset, payload length, recovery origin, status and source path.
Offset and length sort as nullable numbers, while their cells show the original
hex offset and localized byte count. Failed sources retain diagnostics and show
explicit localized absence instead of invented zero metadata. Sort keys for kind,
origin and status remain independent of translated labels.

The table replaces the old additional filter projection. It borrows the complete
result list and retains each original row/asset/source reference. Shared
publication boundaries suppress transient native selection changes; hidden rows
retain selected details and the selected-export target. Live language updates
refresh existing cells. Search keeps its original invariant fields and literal,
untrimmed, case-insensitive policy. Horizontal scrolling keeps all columns
reachable; only the native ListView scrolls vertically. Column widths last for
the retained pane's current session.

`ExportAll_Click` still captures candidates from the complete original `_rows`,
including hidden results, in original order. The scan owner, cancellation,
retained handles, source-failure accounting, destination planning, writers and
independence from Explore are unchanged. This change introduces no portable
schema, sort implementation, processing path or source owner.

Changed files: `RecoveryTab.xaml`, `RecoveryTab.xaml.cs`, `RecoveryTab.Table.cs`,
`RecoveryAssetRow.cs` and three keys in the existing `en-US.json` catalog.

`RecoveryTableAweGui01` passes the actual Windows Release build with zero warnings
or errors. Its receipt and six payload hashes are in canonical Shared's
`TestOutput/archive-waveform-20260914/RecoveryTableAweGui01/`. Static XAML, catalog
and diff checks pass. Portable Core/CLI/tests have no source changes in this
increment, so their test suites were not repeated. The shared projection/sorting
mechanism's preceding 35-case pass remains recorded in
[Scripts adoption](shared-script-item-table.md).

The GUI was compiled, not launched. Keyboard sorting/resizing/copy, horizontal
scrolling and virtualization under real window sizes, localization, filtered
selection restoration, rescan and shutdown interaction remain GUI acceptance
work. Changed callable review fingerprints need refresh. This component does
not establish complete AWE migration, publish or other-platform readiness.

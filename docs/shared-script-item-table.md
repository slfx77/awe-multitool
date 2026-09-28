# Shared native Scripts table

September 27, 2026. Milestone 5 component adoption; the complete application
migration and release gates remain open.

AWE implementation `5c0d38f`, analyzer cleanup `fdd85bc`, pins canonical Shared
`be912d00026a5cb007839daa1e49a416a63da592`. The main checkout contains the tested
source. Framework changes were made in canonical Shared, not its submodule copy.

## Behavior and ownership

The central Scripts item list now instantiates Shared's `FileTableBehavior` over
native header/cell templates. Shared owns sorting, filtering, column resizing,
fit-to-content and cell copying. The old second item-filter projection is removed.
The file list retains its existing separate search and category filter.

| Source | Columns after the original index |
| --- | --- |
| GAM entities | Tag, class code, resolved engine class |
| Dialogue/script tables | Exact decoded text, declared byte count, field count |
| Generation-4 definitions | Key, authored value, last-wins resolved value |
| Generation-4 scripts | Exact raw text, parsed verb, localized syntax classification |

Indices and counts sort numerically. Duplicate rows, empty strings, original
whitespace and original parsed indices are retained. A non-label parsed verb
does not claim engine command recognition. Cells expose complete accessible
text/tooltips; captions and classifications bind to the existing live language
context while sort paths and source values remain invariant.

Shared exposes borrowed source replacement and a completed-projection callback.
AWE suppresses transient native selection changes during projection publication,
then restores the exact selected row object. Hiding that row retains its details
and dialogue; revealing it restores visible selection. Sorting and language
changes do not deliberately reopen the preview. A true source replacement clears
the old logical selection. Indexed reference navigation still targets the original
entity array and reveals a filtered target. Export collections and order are
unchanged. Existing pane teardown releases table callbacks and subscriptions.

Files: `App/Tabs/ScriptsTab.Table.cs`, the Scripts XAML/code-behind/audio teardown,
four item-row adapters, `Core/Presentation/Scripts/ScriptItemTableProjection.cs`
and its kind enum, the existing string catalog, and six new portable cases.
Shared changes `SortedTableView`, `FileTableBehavior`, `TableState` and publication
tests. No new source, navigation, decoder or playback owner was introduced.

## Executed checks

Receipts are under canonical Shared's
`TestOutput/archive-waveform-20260914/`:

- `ScriptsTableCoreBuild01` / `ScriptsTableCoreTests01`: Release passes with
  45 existing warnings, none in changed files; all 35 table cases pass. These
  cover publication ordering, hidden selection, deferred updates, failure and
  retirement, plus the existing sorting regressions.
- `ScriptsTableAweBuild01` / `ScriptsTableAweTests01`: Release and all 46 selected
  projection, presentation, search, export and dialogue-resolution cases pass at
  `5c0d38f`, no skips. Its one new nested-conditional warning was repaired in
  `fdd85bc`; existing regression tests were not changed.
- `ScriptsTableAweBuild02` / `ScriptsTableAweTests02`: the repaired source builds
  with 14 existing warnings and no errors; all six affected projection cases
  pass. Already-passing unrelated cases were not repeated.
- `ScriptsTableAweGui01`: Windows Release at `fdd85bc` passes with zero warnings
  or errors. `payload-sha256.json` records the six actual application/Shared DLLs.

The GUI was compiled, not launched. Actual keyboard sorting/resizing, cell copying,
narrow-window layout, focus/dialogue retention through filtering, reference jumps,
live language changes and shutdown interaction remain acceptance work. Existing
table callable fingerprints are historical; changed and added callables require
the remaining Milestone 6 review pass. This increment does not establish Linux,
macOS, publish or complete AWE migration readiness.

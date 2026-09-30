# Shared responsive browser toolbar

Runtime checkpoint: `b0784f13e7cd0964188d6df247ed6555cc82c1a0`.
Exact Shared pin: `efdd5ec3c6a3d8915c5fc55e7bf12c9748f49449`.
Toolbar source is identical to canonical Shared `ef7acdab`; unfinished Granny
writer work is intentionally outside this component adoption.

AWE uses Shared BrowserFilterToolbar directly. Search occupies a full row when
commands would leave less than 160 effective pixels, while wide allocations can
retain one row. Existing controls and flyout content are retained; native size
notifications remeasure translated command offsets without resetting query or mode.

The actual Models GUI passes search/query retention, list/thumbnail switching,
native checkbox filters, and nonoverlapping English/pseudo/restored command bounds
at its default width. Search measures 302 physical pixels at 100% DPI. The exact
runtime passes locked Full incremental Windows Release (104 existing Shared WinUI
warnings, zero application warnings, zero errors). Normal close reports zero
graphics leases, owner failures and dropped trace events.

Canonical Shared evidence: `TestOutput/archive-waveform-20260914/BrowserToolbarAweBuild03`
and `BrowserToolbarAweGui02`; visual page `docs/awe-visual-review-20260930.html#browser-toolbar`.
The first unsupported native WrapPanel build and first live-caption overlap remain
recorded in Build01 and Gui01 rather than overwritten.

Wide/minimum breakpoint interaction, physical keyboard, text scaling and high
contrast checks remain open. Windows refused foreground activation for a splitter
drag, and input was not redirected elsewhere. Long pseudo captions also expose a
separate overflow in the native 3D viewer top controls. This focused Models check
does not complete every browser, scene/game fidelity, clean publication, or AWE's
six-milestone migration.

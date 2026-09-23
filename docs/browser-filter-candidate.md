# Shared texture-browser filtering candidate

AWT Textures now uses Shared's `BrowserFilterController<CanvasGalleryItem>` and
native `BrowserFilterToolbar`. The toolbar composes search, the existing view
selector, and the contextual filter dropdown in the existing row. The application
supplies canvas fields and bit-depth, size and transparency rules through
`Core/Browsing/CanvasBrowserFilter`; it no longer rebuilds the visible collection
or implements substring matching in the pane.

This isolated candidate descends from complete application checkpoint
`71bbcd74ea935ef0fdfa7176c8df868a13702ab8` and pins Shared
`91d451237e68252e26e8e1a3ccd8171abecc30d5`. The earlier browser, native Models,
waveform and original-asset operation candidates remain included. Their existing
source and acceptance documents describe their named earlier revisions. This
increment has not been restored, compiled, run in WinUI, tested or published.

## Retained workflow behavior

- Source items retain their object identity and order. Search covers the shown
  filename, complete source path, relative directory, invariant decimal chunk ID
  and hexadecimal source offset. Depth, size and declared transparency combine
  with search using AND. Searching reads metadata only.
- One read-only observable collection feeds the existing gallery in both modes.
  Equivalent reference-ordered results emit no collection reset. Actual result
  changes retain the gallery's existing reset/scroll behavior; changing modes
  keeps the separate layout offsets.
- Projection resets are ignored by the existing preview selection handler.
  Hiding the focused tile retains the preview and selected-export target;
  revealing it restores native selection without selecting a different source
  or starting its decoder again. Preview and export checks remain distinct.
- Export Selected continues to use the retained selected occurrence, including
  when it is hidden. Export Shown continues to capture the currently visible
  occurrences. The export implementation and output planning are unchanged.
  This does not add checked-export UI to Textures.
- Recovered remains an explicit source-discovery option. Search and header
  filters do not invoke recovery. Existing source cancellation, thumbnail cache
  clearing, decoder ownership and independent export jobs remain in place.
- Common search/filter labels use the window's shared localization controller.
  Canvas workflow controls keep their domain catalog bindings, including before
  the first flyout opening. Language updates refresh the existing tile metadata
  without re-filtering, replacing items or decoding artwork.
- Toolbar disposal drains accepted view-setting writes. Leaving a retained pane
  dismisses its filter popup through the existing shared visibility service.
  Query and layout choices remain available when the pane is revisited.

`MainWindow`'s native developer-route trace records the new exact Shared pin. That
declared label does not establish assembly/PDB correspondence or native parity.
The native rendering setup and existing capture routes retain their behavior.

## Required validation

Seventeen authored portable application cases use the actual shared controller
and canvas adapter. They cover every search field, duplicate names with distinct
occurrences, combined constraints, 16/17/128/129-pixel size boundaries, all four
depth choices, unknown headers, and both transparency mechanisms. Shared adds
28 controller cases covering copied source sequences, no-op notifications,
evaluation failures, reentrancy and disposal. All 45 cases remain unrun.

The actual committed application still requires a locked restore/build, its
unchanged existing tests and these new cases, a Windows GUI publish, and native
checks of:

- Keyboard search and List/Thumbnail switching, separate scroll positions,
  resizing, theme styling and long pseudo-localized labels.
- A selected image hidden and revealed by search and each header filter, with
  unchanged preview/source identity and selected-export bytes.
- Repeating an equivalent filter without recycling the same results or losing
  the active preview; changing source while thumbnail work is pending.
- Opening Filters for the first time after a language change, changing language
  while it is open, leaving the pane with it open, and draining settings writes
  on window closure.
- Current visible-export membership, duplicate output identities and the
  existing source/recovery/cache-clear workflows.

The custom XAML filter-content property, named controls inside that content and
native binding to the read-only collection require a real XAML build and GUI
interaction; source parsing cannot validate those behaviors. The existing 4 GiB
free-memory build admission requirement remains unchanged.

Source and callable hashes are recorded in `browser-filter-candidate.json` and
`complexity/browser-filter-awt-v1.json`. Existing MIT terms are retained; no donor
code is relicensed. This candidate does not complete TB1 or any application's
full migration. Audio's grouped list and lazy recovery still require their own
shared row/tile adapter. Audio artwork, video posters, native portraits, remaining
viewer/domain integration and the rest of the completion program remain open.

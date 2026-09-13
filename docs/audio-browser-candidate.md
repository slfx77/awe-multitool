# Shared audio browser candidate

This isolated AWT candidate adopts Shared's native grouped `ThumbnailGallery`
and `BrowserFilterToolbar` for audio. The exact Shared dependency is
`0aee56736c1b2d0c29dc0987b8bde43152d2c85e`. List and thumbnail modes use the same
retained bank and leaf objects; search reads indexed metadata without opening
files or invoking recovery. Header activation changes expansion independently
of preview selection. Hidden filtered selections retain the existing preview
and export target. Query changes reset scrolling only when results change;
bank expansion and recovery do not request a scroll reset.

Audio without a supplied artwork producer uses a music-note glyph. These tiles
do not start thumbnail decoding or create persistent cache entries. Tile captions
show filename and declared duration, with valid zero and unavailable timing
distinguished. Loose-file names retain their extensions, while full relative
paths remain searchable and appear in tooltips. Bank headers now show indexed
and recovered counts instead of an aggregate duration that could confuse
unavailable timing with zero. Tooltip format units and metadata labels follow
the current language without recreating tiles. The separate duration-metadata
candidate leaves legacy `Duration`, frame-count fields and serialized output
unchanged; its historical review was recorded against the preceding Shared pin.

The source review preserves the existing AudioTab export and details partials,
CLI bodies, playback preparation and source-lease handling. Recovery still uses
the existing carver, duplicate-live exclusion, silence exclusion and readable
partial-result fallback. One semaphore admits a single materialized recovery
bank at a time across the pane's source generations. Each bank has at most one
tracked request; queued requests retain their source lease and cancel separately
from preview selection. Source, recovery-option and expansion revisions reject
late publication. Disposal cancels and drains requests before releasing the
semaphore. Reading a bank and some carver sections remain uncancelable until
they return; this does not make audio scanning, playback reads, export or recovery
streaming. Those existing workflows may perform their own concurrent reads.

The candidate replaces `AudioRows.cs` with the two application adapters using
shared presentation. The accepted implementation remains in the original
checkout and Git history. No application release, original-checkout migration or
licensing change is implied by this isolated adoption.

All builds, analyzers and native interaction checks for this candidate are
**unrun**. The 41 duration cases are authored, unrun tests in the separate scoped
metadata review. Source hashes, 52 UI/trace callable reviews and preserved-body
evidence are in `docs/audio-browser-ui-candidate.json` and
`docs/complexity/audio-browser-awt-v1.json`. They do not establish WinUI API
compilation, native collection binding, rendered parity or benchmark results.

Acceptance still requires:

- A build with the recorded Shared pin, affected portable audio/CLI tests and
  the new duration cases, plus native grouped binding and virtualization checks.
- Keyboard focus through headers and leaves, explicit preview selection,
  list/thumbnail switching, resizing, scroll retention and restored mode settings.
- Immediate language changes, including tooltips and unopened menus, with long
  pseudo-localized metadata and no query, selection or playback reset.
- Search hiding/restoring a selected sound; headers must not start playback.
  Verify existing export targeting and playback cessation when leaving the pane.
- Queued and active bank recovery during collapse/re-expand, option changes,
  source replacement and repeated window teardown. Confirm stale results and
  errors cannot replace current presentation, leases drain, and partial results
  and existing export outputs remain correct.
- Private-corpus checks for loose and bank audio, recovered occurrences,
  compressed timing declarations, missing metadata and large materialized banks.

# Loose files in Explore

Explore > Assets > Files uses the existing window-owned folder snapshot and the
same browser, thumbnail gallery, text/hex inspector, native media session and
export jobs as archive browsing. Models, Textures and Audio remain available;
the default folder destination is unchanged.

Folder discovery begins when Files becomes visible and runs away from the UI
thread under a source lease. Hiding the pane cancels unfinished discovery.
Completed metadata, checked exports and focused preview survive navigation and
language changes. Refresh or source replacement retires the previous catalog;
late discovery cannot publish into another source generation.

`AssetBrowserCatalog` borrows the real source. It neither implements a fake
archive nor creates another browser session. Loose identities are original
relative paths; nested files with equal basenames remain distinct. The complete
catalog receives deterministic, portable export paths before selection. Discovery
admits at most 100,000 files and 16 Mi UTF-16 path characters, reporting excess
instead of returning a silently truncated catalog. Folder fingerprints cover
paths and lengths only; they are not hashes or snapshots of file contents.

List and Thumbnail modes retain shared search, checkbox filters and independent
export checks. Loose-file details omit archive volumes and offsets. Images,
audio metadata and video posters reuse the existing bounded producers and
512 MiB application cache. Preview limits remain 64 MiB per input; image
thumbnails retain their smaller limits. Bounded Contents pages and streamed
original export do not inherit the archive adapter's 256 MiB entry limit.
Preview preparation copies through bounded buffers; it does not freeze bytes
from the earlier folder scan. Changed lengths fail preparation/export explicitly.

The existing `archive-browse` command also accepts a folder; `asset-browse` is an
alias. Use exact relative-path `--entry` values from its catalog and an explicit
`--output` for export. Both GUI and CLI execute the same registered original-byte
operations. Existing archive JSON, selection behavior and exit codes are retained.
Folder JSON identifies its metadata-only hash scope and omits archive storage
fields. Existing destinations are protected, duplicate selections export once,
and individual failures preserve successful outputs.

Implementation is committed at `6082917`, with the unchanged Shared pin
`dacc2315fb48d97e8894c2b38f62da0c73b751e0`. Twenty added portable cases cover
catalog identity, caller-owned leases, budgets, cancellation, bounded large-file
pages, existing image preparation, CLI selection, partial export and localized
details. These cases have not executed: `LooseFilesAweBuild01` timed out before
compilation at the default 4 GiB admission gate, with 2.47 GiB free afterward.
The earlier `ScriptContentsAweTests03` also timed out before test execution.
Both receipts are terminal under canonical Shared's
`TestOutput/archive-waveform-20260914/`; no threshold override was used.

Next: portable Release, the folder/catalog/CLI/details cases with affected archive
and pending Scripts regressions, then Windows GUI compilation. Native Files
navigation, source replacement, cancellation, preview retirement, keyboard use and
localization interaction remain unverified. No consumer pin or desktop input
changed. This is an implementation checkpoint, not completed application acceptance.

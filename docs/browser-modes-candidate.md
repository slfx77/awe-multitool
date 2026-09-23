# Textures List/Thumbnail adoption candidate

Status: **UNVALIDATED consumer integration**. This isolated checkpoint extends
the existing OMT thumbnail cache candidate `803942d14d505f12b664bec5d027758bacae425e`
and pins Shared `8a1b6087bcbc2cc7dc493c8737acffb0936e573e`. It does not replace
the application's accepted release checkpoint or complete TB1–TB6.

Textures now instantiates the shared native mode selector beside its existing
search and filter dropdown. The same gallery source/selected identity survives
mode changes. Filtering retains the preview of a hidden item and restores its
selection when visible; replacing the source still clears old preview work.
Search includes names, source/relative paths, available chunk IDs and offsets.
Tooltips expose full available source metadata and refresh language in place.
The last explicitly selected layout is stored under the application's Textures
workflow key, separate from theme/language settings, and window shutdown drains
pending writes. Loose filenames retain their extension.

All controls, virtualized templates, mode scrolling, display refresh and setting
serialization are shared implementations. Canvas facts and texture search/filter
interpretation remain the application adapter. Checkbox export adoption, shared
filter/tree/table orchestration, other media modes and native GUI acceptance are
still separate open work.

Source review, C# syntax parsing and XAML/JSON parsing passed. There has been no
AWT compilation, publish, native launch or interaction check for this candidate.
The source receipt records the parser's empty-collection-expression flags
separately; absence of explicit syntax error nodes is not a compiler result.
Shared's Core/Media test build at its earlier `3785479` source passed 411 tests
with five link-privilege skips; that is portable component evidence, not AWT
consumer acceptance. Shared's later cache-test cancellation edits require rerun.

Before adoption, build this complete recursive checkpoint, verify compiled
source/payload, and exercise mode/scroll/preview retention, hidden-filter restore,
full keyboard/hover metadata, pseudo-localization, high DPI, resizing, cache
lifecycle, restart persistence and closing with writes pending. Use actual OMT
and loose-image inputs as well as generated gallery fixtures.

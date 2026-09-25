# Texture export checks

Textures adds independent export checkboxes to its source groups and the shared
image list/thumbnail gallery. Selecting an image still focuses its preview;
checking it changes only export inclusion. The existing selected, visible and
all-live export actions remain available with their existing scope.

- A source check includes its known images and later discovered recovery results.
  An individual image can be excluded; that exclusion survives metadata refresh
  and temporary disappearance. Checking the source again replaces its exclusions.
- Search, depth, size, transparency and recovered-image visibility remain
  presentation filters. Hidden checked images remain included in the checked count
  and export. **Check visible** checks only the current gallery projection while
  retaining hidden checks; **Clear checks** clears every source rule and override.
- **Export checked** captures each currently registered checked occurrence once,
  across sources and independently of preview focus. An empty checked source can
  cover future discoveries, but export does not open every container to discover
  additional recovered images before taking its capture.

`CanvasCheckSelection` supplies AWE grouping and provenance to Shared's
`AssetSelectionCatalog<CanvasSource, CanvasRef>`. Shared owns recursive rules,
exact exclusions, membership replacement, deduplication and cached immutable
captures through its existing `AssetSelection`. The Audio adapter now delegates
the same common behavior to that catalog. Gallery items reuse Shared's
`ThumbnailItem<CanvasRef>` check bindings and native gallery presentation; source
rows use Shared's nullable `CheckBoxState` binding to show mixed membership.
AWE retains container interpretation, metadata, recovery and source-kind rules.

Identity is bound to the current `BrowserSnapshot` and its source ID. A synthetic
container path groups aliases using the source's path comparer. Each image's
occurrence key contains the length-prefixed canonical source path, origin
(live, recovered or loose), byte offset, stored length and chunk ID. Names,
labels and decoded metadata are not identity. Equal labels or offsets in different
sources remain distinct, as do different extents, origins and chunk IDs. Repeated
handles or aliases of the same occurrence export once. Loose-file identity
retains the full path, including its directory.

Commands accept exact registered source/item objects, not merely value-equal
copies. Opening an OMT replaces its complete live/recovered handle membership,
retiring old directory extents while retaining applicable occurrence rules.
Invalid replacement or batch input is rejected before membership/check changes.
An immutable export capture survives subsequent membership changes, but it owns
no source resource itself.

The existing `TexturesTab.ExportAsync` acquires the source lease before the folder
picker and rejects admission if the source changes during the picker. An admitted
job retains that lease and its independent `TextureSourceCache` until Shared's
serialized job drains; it may finish after navigation or source replacement.
Source retirement detaches stale checkbox callbacks and rejects new checks or
captures without canceling an already admitted job. Explicit export cancellation
and pane/window disposal retain their existing behavior. Expected item failures
keep their source path and error while successful outputs remain and later items
continue. Output ordering, PNG writing, collision handling and CLI conventions
are unchanged; see [media job ownership](media-jobs-and-loose-thumbnails.md).

New command labels/counts use the application string catalog, and source/gallery
checks retain native automation names and metadata. Language updates reuse the
current handles and checks. Stable command identifiers are `Textures.ExportChecked`,
`Textures.CheckVisible`, `Textures.ClearChecks` and `Textures.CheckedSummary`.

Verification is pending at this implementation checkpoint. Added
`CanvasCheckSelectionTests` exercise refreshed live/recovered handles, exclusions,
complete replacement, immutable captures, exact identities and aliases, source
comparers, atomic invalid batches, retired generations and empty-source discovery.
Root verification will record the exact committed source, Shared pin, build/test
receipts and native interaction results. Existing media job build results do not
verify these new checkbox changes.

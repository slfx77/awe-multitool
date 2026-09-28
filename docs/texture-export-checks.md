# Texture export checks

Current complete-action ownership, shutdown ordering and focused native export
evidence are recorded in [shared asset export ownership](shared-asset-export-ownership.md).

Textures adds independent export checkboxes to its source groups and the shared
image list/thumbnail gallery. Selecting an image still focuses its preview;
checking it changes only export inclusion. The existing selected, visible and
all-live export actions remain available with their existing scope.

- A source check includes its known images and later discovered recovery results.
  An individual image can be excluded; that exclusion survives metadata refresh
  and temporary disappearance. Checking the source again replaces its exclusions.
- Search, depth, size and transparency remain presentation filters. Hidden checked images remain included in the checked count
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
`ThumbnailTile` check bindings inherited by `ThumbnailItem<CanvasRef>` and native gallery presentation; source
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
The recovery option changes discovery rather than just visibility: disabling it
replaces that container's membership with its live entries. Removed recovered
entries leave the current export capture; their rules return on rediscovery.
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

Verification records are in canonical Shared's existing
`TestOutput/archive-waveform-20260914/` runner output:

| Scope | Exact source | Receipt and result |
| --- | --- | --- |
| Shared selection implementation | `e00bd7a` | `DynamicChecksCoreBuild01` passes; `DynamicChecksCoreTests01` passes 48/48 with no skips |
| AWE portable consumer and adapters | `5c534c4`, Shared `43d0789` | `DynamicChecksAwtBuild01` passes with 47 warnings, zero errors; `DynamicChecksAwtTests01` passes 57/57 with no skips |
| AWE current Windows GUI | `f841c7c`, Shared `43d0789` | `DynamicChecksWindowsBuild03` passes with 13 existing warnings and zero errors |

Shared `43d0789` only narrows the private capture helper's return type to remove
its new CA1859 diagnostic; AWE compiles and exercises that exact version. The
portable warning count includes 25 existing AWE warnings, 17 vendored SharpGLTF
warnings and five existing Shared source-generator warnings emitted on rebuild;
none is in the new adapters. The tests include unchanged Audio selection and
texture CLI/export behavior alongside the new Canvas membership cases.

The first Windows build passed with one new handler warning. `e4c881c` tried a
static handler and failed with CS0176 in the generated XAML template connector;
`f841c7c` restores the required instance handler and guards disposed panes.
The final build above verifies that repair. All runs use the default 4 GiB
admission threshold, locked restore and isolated single-node compilation.

Interactive source/tile clicks, mixed-state recycling, preview independence,
keyboard access, filtering, source replacement, live language changes and layout
acceptance remain open. Portable tests and GUI compilation do not establish those
interaction results or complete the wider migration and release gates.

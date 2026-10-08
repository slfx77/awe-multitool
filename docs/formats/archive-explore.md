# Archive Explore sources

Explore opens InstallShield `.hdr`/first `.cab` sources, direct revision-two `.omt` containers,
and supported ISO9660 `.iso`/`.bin`/`.img`/`.cue` disc sources
through the same native archive browser and shared source session. Opening reads the catalog without
extracting a replacement folder. A bare archive path starts the Windows GUI with that source;
`archive-browse` provides the portable catalog and selected-original export workflow. Existing
`archive` extraction and native folder workflows remain available.

Data and Assets share one persistent catalog, filters and checked selection. Data shows original
record metadata; Assets adds image thumbnails and an explicit **Preview / Contents** selector for the
focused record. Preview focus is independent of export checks. Checked entries survive filtering and
view changes. Refresh publishes a new source generation
and clears the old selection. Returning to a folder restores its applicable native panes, including
Maps. Source replacement or leaving media preview stops playback.

## Exact identities and original export

Each original record has an ordinal identity such as `records/00000017`. For InstallShield, the source
ID includes the absolute header URI and SHA-256 of the exact bounded bytes parsed as the file table.
For OMT, it includes the absolute container URI and a catalog SHA-256 over the big-endian 64-bit
container length, original eight-byte header and exact parsed directory bytes. Neither catalog hash
is a digest of every asset payload.

Disc sources use the existing Shared ISO9660 reader for cooked 2048-byte and raw 2352-byte
Mode 1/Mode 2 sectors. AWE retains its existing first-readable-track CUE policy and same-stem
BIN fallback; this does not add general multitrack, audio-disc, UDF, CHD or XA/Form 2 support.
The selected CUE path and resolved image path remain separate. The versioned disc catalog
fingerprint hashes length-prefixed logical entries and input paths, lengths and timestamps;
it is not a raw directory or payload digest. Ordinary source changes require refresh.
Deliberately preserving both length and timestamp is outside this replacement check.
Details show logical 2048-byte sectors, not cabinet volumes or byte offsets.

Each disc read borrows the retained image through the existing browser lease, uses bounded
sector storage, and checks cancellation and input stamps. Source replacement retires new
preview admission while outstanding leases can finish. The interactive 256 MiB per-entry
policy applies; the existing disc extraction command retains its independent behavior.

The OMT catalog preserves every original occurrence in directory order, including repeated type
groups, duplicate names and IDs, empty names, signed chunk IDs, raw Latin-1 names, offsets and lengths.
Type ordinal and index within that type are retained separately. Display paths are original
`type/name` metadata; names and bare chunk IDs never substitute for exact occurrence identity.

Export destinations are planned for the complete catalog before selection. Portable path sanitization
retains relative directories and removes traversal components. Conflicting filenames or file/directory
paths receive `.entry-<eight-digit-index>` before their extension, with a further numeric suffix if that
name itself conflicts. Directory case follows the first catalog spelling. Selecting a subset does not
change its destinations. OMT's existing `Wave` extraction `.wav` suffix is applied to the planned
output name only; the original name and payload stay unchanged. Existing files, case-equivalent paths
and linked output descendants are refused. A failed record is reported independently; completed
originals remain available.

The GUI captures selected references and a source lease before opening the output picker. The export
has its own cancellation token, so a later browsing change cannot substitute another source. It copies
one admitted entry through an exclusively created temporary file, checks the declared size and
SHA-256, and commits without overwriting. Cancellation or failure removes the owned temporary file.
Export emits original payload bytes (decompressed by the cabinet reader where required), without
image, audio or model conversion.

```text
AweMultitool archive-browse data1.hdr
AweMultitool archive-browse data1.cab --entry records/00000000 records/00000017 -o originals
AweMultitool archive-browse source.omt
AweMultitool archive-browse source.omt --entry records/00000000 -o originals
AweMultitool archive-browse game.cue --entry records/00000001 -o originals
```

The banner-free JSON report retains the existing cabinet schema, identities, original index/path,
volume, offsets, stored/decoded lengths, compression, planned paths and capabilities. OMT reports
`format: "omt"`, `sourcePath`, `catalogSha256` and `formatVersion` in place of cabinet header fields;
its rows add `chunkType`, signed `chunkId`, `rawName`, `typeOrdinal` and `indexWithinType`, and omit the
cabinet-only volume. `--output` requires explicit `--entry` identities. All identities are validated
before writing. Exit codes remain 0 for success, 1 for operation/export failures, 2 for invalid
selection and 130 for cooperative cancellation. Help is available through `archive-browse --help`.

Disc JSON uses `format: "iso9660"`, selected `sourcePath`, resolved `imagePath`, `catalogSha256`
and `catalogHashScope: "awt-iso9660-logical-catalog-v1"`. `formatVersion` is null because the
reader does not expose the descriptor revision. Entry `sector` replaces cabinet `volume` and
byte `offset`; it always denotes a logical 2048-byte sector, regardless of physical sector size.
Existing cabinet and OMT field names and output conventions are unchanged.

## Native Contents inspection

In Assets, **Preview** keeps the existing image and native media presentation. **Contents** instead
opens the selected occurrence in the shared native text/hex inspector, including records without a
supported game-specific preview. This is an explicit viewing choice; selecting Contents does not
decode media, convert a record or change checked exports.

Hex mode displays 4 KiB pages with original byte offsets, 16-byte rows and a printable ASCII column.
Text mode offers UTF-8, UTF-16 little-endian, UTF-16 big-endian and Latin-1. It reads a nominal 4 KiB
page plus four lookahead bytes, finishes the character crossing the boundary and advances by the
exact consumed byte count. A matching BOM is skipped only at the source beginning. Malformed or
partial characters are reported with replacement text; unsafe control characters are neutralized
for display. The inspector does not infer a record's encoding or alter its original bytes.

Previous and Next navigate bounded pages. Up to 256 previous offsets are retained; older backward
navigation uses a bounded lookbehind to avoid splitting valid UTF-8 characters or UTF-16 surrogate
pairs. Go accepts decimal or `0x`-prefixed hexadecimal byte offsets. Literal text search uses the
selected encoding; hex search accepts complete byte pairs. Patterns are limited to 4096 encoded
bytes. Find next searches original bytes from the current position, includes overlapping and
cross-buffer matches, and reports the exact matching offset without wrapping. Invalid hex or
unmappable text is rejected instead of silently changing the search. An explicit offset or byte
match inside an encoded character can produce a partial-character warning in Text mode.

The AWE adapter transfers an exact `AssetReference` and a lease on the existing source snapshot to
Shared's `AssetContentReader`; `AssetContentView` owns that reader and its presentation lifetime.
Contents opens a lazy original stream and reads only bounded windows. It creates no temporary
whole-entry file or whole-entry string. Search uses a 64 KiB buffer and bounded pattern state. A
seekable source can jump directly; moving backward in a forward-only compressed cabinet entry
reopens and replays its stream using bounded buffers, which can take longer for distant offsets.

Switching from Assets to Data hides Contents and cancels active reads or searches while retaining
the same focused record's page, search and mode. Returning to Assets restores that presentation;
an interrupted page may be read again. A new focused record, source replacement or switching back
to Preview retires the old reader. Cancellation rejects obsolete results, and retirement drains
admitted work before closing the stream and releasing its source lease. Language changes update
captions without replacing the retained reader. None of these presentation changes modifies the
independent checked export selection.

## Preview ownership and supported scope

A media/image Preview acquires the current source lease and materializes only its selected original
into an owned temporary file. Image and WAVE readers sniff those bytes; other audio/video goes through the existing
Windows-first media preparation path with verified track admission. No companion names are guessed
and no whole container or installation is extracted. Decoded image pixels own their storage, allowing
the temporary original to retire after decoding. Playback preparation retains the file and source
lease until native playback and independent waveform readers retire. A different row, source
replacement or leaving Assets cancels obsolete work and suppresses stale results. Playback starts
only on Play.

`OmCv` and `OmMC` canvas bytes now use the existing streamed canvas decoder, including embedded
palettes and transparency. `Canv` records merit thumbnail requests even when their names are empty or
have no image suffix. The type and filename are scheduling hints; actual bytes select the decoder.
Archive artwork uses the existing fit behavior and application thumbnail cache. Its v3 recipe hashes
and decodes the same bounded leaf snapshot, with exact source/catalog/record identity and requested
cell size. Cache hits still read the leaf and check its hash, so a readable same-size,
timestamp-preserving payload change cannot reuse stale artwork. Thumbnails never autoplay media.

The supported direct OMT source revision is 2 (`0MF2`), using strict directory parsing and bounded
metadata admission. Other revisions, including compressed revision 3, remain unsupported by this
source adapter. The existing cabinet reader retains version-6 dispatch through the version-7 layout,
but the historical corpus acceptance below covers four version-5 and five version-7 cabinets only.
Recursive archive-tree expansion, obfuscated cabinet records and payloads spanning cabinet volumes remain
unsupported. Selecting a later cabinet volume without its same-stem header is unsupported; open
`data1.hdr` to catalog ordinary numbered volumes.

Maps and dialogue/audio binding still require a game folder. Files model preview resolves supported
ASE and Granny companions inside its retained catalog; the existing ambiguity and safe-path rules apply.
Unsupported individual records retain metadata, Contents inspection and original export within the
read budget; having a catalog entry does not imply that its game-specific preview or conversion is
implemented.

### Shapes inside an OMT container

In Files, focusing a revision-two `.omt` inside a cabinet, supported disc source or folder exposes
its shapes in the native Preview selector. A sole shape is selected automatically; multiple shapes
require an explicit choice. Captions include the authored name, signed chunk ID and original directory
ordinal, so identical names and IDs remain distinguishable. Contents still inspects the outer record
without decoding a shape. Preview choice does not change checked export selection.

Preparation reuses the standalone OMT appearance builder, including handedness, texture coordinates,
indexed palettes and default collision visibility. Both the original outer occurrence and inner
all-entry ordinal remain in scene identity. A captured directory hash rejects a changed selection;
thumbnail keys also include the consumed source bytes and chosen shape. Containers with several
shapes retain fallback artwork until an exact shape is requested, rather than picking an arbitrary one.

Seekable inputs use borrowed bounded ranges. Sequential records use one bounded temporary container
during each discovery or preparation operation, released before that operation returns. The entire
archive is never extracted. Synthetic portable checks cover raw/compressed duplicate cabinet records,
geometry, decoded pixels, indexed transparency, cancellation and source retirement. Native selector
interaction, layout and real-game visual acceptance remain open while desktop automation is deferred.

## Bounds, source changes and cancellation

The existing 256 MiB stored/decoded archive source-record limit remains unchanged and applies to
Contents admission, media preview and original reads. Larger archive records remain cataloged but
are not opened. Loose-file readability remains governed by the folder source rather than the
archive record limit. Contents can inspect readable entries without materializing them.

The former blanket 64 MiB media/image preview limit is now an **encoded-image limit only**.
Readable WAVE, audio and video inputs above 64 MiB reach the existing Windows-first media admission
and codec fallback. Original inputs are still copied to an owned temporary file with a bounded
64 KiB auxiliary buffer, exact-length verification, cancellation and source leases. This bounds
copying memory, not disk use: preparation retains the complete original file until playback and
dependent readers retire. Source replacement and canceled preparation keep the existing cleanup.

The GUI passes the 64 MiB limit into the portable preview request. OmCv canvases and recognized
ordinary/DDS images are rejected above that encoded limit before pixel decoding. Unknown image
formats still reach the existing native media inspector rather than being classified by filename.
Direct portable callers that omit the new optional byte limit retain their previous pixel-only
admission. This is an intentional preview-admission change; it does not change archive reader limits
or implement a new codec. Native GUI playback and source-replacement interaction above the former
limit still require acceptance evidence.

At `972825a` / Shared `96fd21c`, portable Release passes with 14 existing warnings
and no changed-file diagnostic. All 189 selected cases pass in
`ArchiveMediaOmtAweTests02`, including the 10 new media/image admission cases.
The later `7575c69` / Shared `35fd68f` checkpoint also passes all 217 selected
cases and Windows GUI Release (zero warnings/errors, compiled not launched),
including the shared image-channel control in Archive/Files. Original exports
continue to use original pixels/bytes; channel inspection changes presentation.
The large WAVE/unknown-media fixtures use sparse files; the latter checks delivery
to the native admission callback, not actual Windows codec playback. Source-sized
temporary storage remains necessary. Receipts are under canonical Shared
`TestOutput/archive-waveform-20260914/`.
Image previews additionally admit at most 16,777,216 pixels. OMT canvas preview and artwork inspect
headers before allocation and require edges at most 8192 pixels, at most 64 MiB combined raw scanline
surface plus RGBA output, and at most 256 declared palette entries. These are bounded preview
admission limits, not a claim that larger parser-readable canvases are malformed. Thumbnail leaves
are independently capped at 16 MiB stored/decoded bytes and requested cells at 2048 pixels per edge.

InstallShield metadata retains its 16 MiB header limit. Its current entry reader owns an independent
volume range and buffers at most one 65,535-byte compressed block; export copying uses a 64 KiB buffer.
Cabinet reads observe cancellation during bounded reads and between blocks. Ordinary synchronous
image decoding observes cancellation between stages. The inflater processes the complete declared
block chain and rejects output beyond the declared decoded length. The historical malformed fixture
and nine-cabinet sweep below cover that size-validation correction at their recorded source.

OMT opens independent seekable payload-range streams with their own handles and cursors. Reads are
bounded to 64 KiB, without whole-container or whole-record buffering by the source adapter. Source
retirement prevents new stream admission but does not close streams already owned by previews or
jobs. Their retained tokens cancel reads and seeks; each read checks the original container stamp
before and after I/O. The streamed OmCv decoder also observes cancellation during metadata reads,
scanline unpacking and pixel conversion. Thumbnail fitting delegates to Shared's
`ImageThumbnailFitter`, which observes cancellation inside enlargement and alpha-weighted box
reduction. Hashing remains a bounded synchronous stage with cancellation checks around it.

AWE **0a78e71** (implementation **698a9cd**) pins Shared **2acb03a** for this extraction across Textures and the loose/archive/OMT
thumbnail producers. The thin canvas adapter preserves source depth and no-resize identity, while
existing cache recipes retain the same pixels. Portable and Windows GUI Release pass; **86/86**
affected producer/adapter checks pass. Receipts are canonical Shared
`TestOutput/archive-waveform-20260914/ThumbnailFitAwtBuild02`, `ThumbnailFitAwtTests02` and
`ThumbnailFitWindowsBuild02`. This does not establish additional native interaction acceptance.

Header/volume or OMT container length and last-write-time checks require refresh after ordinary
source changes. These filesystem stamps cannot detect deliberately timestamp-preserving, same-size
mutations. Catalog hashes cover metadata only; the thumbnail's same-read payload hash serves a
separate cache invalidation purpose.

## Disc extraction through Shared

The existing `archive` disc route now borrows an owning
`Slfx77.Multitool.Media.Discs.Iso9660Image` and feeds its entry streams to the
existing Shared sequential job and staged writer. One metadata scan and image
handle cover the complete job. Directory scans use bounded sector buffers;
payload reads honor cancellation and exclude final-sector padding. A failed
item preserves both earlier committed files and any existing destination for
that item. The reader is maintained in canonical Shared, not copied into AWE.

AWE retains the original command, authored directory order, file counts,
path cleanup, last-name-wins overwrite behavior and pre-extraction verbose
disc listing. Its legacy public progress wrapper retains callback ordering.
Registered operation cancellation follows the same shared boundaries as cabinet
and OMT extraction. First-readable CUE FILE and same-stem track fallback remain
AWE compatibility policy; this does not introduce full CUE track/index support.

CorpusTool's descriptor reader and owned Python ISO/CUE implementations were
inspected before extraction. Its managed CLI delegates filesystem extraction;
its emulator-specific zero-fill/raw-sector behavior stays separate. See Shared
`docs/disc-reading.md` for the source boundaries and outstanding consolidation.

`DiscImageArchiveTests` covers cooked/raw Mode 1/Mode 2, CUE compatibility,
nested directories, malformed records, exact payload tails, cancellation, CLI
output, overwrite/progress and staged failure behavior. AWE implementation
**1fa185e** adopts exact Shared **dacc2315fb48d97e8894c2b38f62da0c73b751e0**.
Portable Release and **78/78** selected archive/export/timeline cases pass there
(`SharedDiscAweBuild01` / `SharedDiscAweTests01`, explicit corpus enabled).
The cancellation assertion's partial-read warning is corrected in **8cbe021**;
portable Release then passes with 24 warnings and zero errors, and all **17/17**
disc cases pass (`SharedDiscAweBuild02` / `SharedDiscAweTests02`). These 17 cases
overlap the original 78; they are not additional unique coverage. Remaining
portable diagnostics concern existing tests and unavailable vulnerability-feed
access; none refers to changed disc code or tests.

Windows GUI Release passes at runtime **2024dc8**, with **zero warnings and zero
errors** (`SharedDiscAweGui02`), after an explicit native-presenter null guard
corrects the two CS8602 occurrences from `Gui01`. Both GUI builds reuse existing
restore assets: no project, dependency or lock inputs changed over this slice.
All checks use the default 4 GiB admission threshold and isolated compilation.
Receipts reside in canonical Shared `TestOutput/archive-waveform-20260914/`.
No check remains live. Actual GUI interaction, private disc corpus validation,
broader optical/CorpusTool adoption and release/platform gates remain open.
Earlier archive acceptance below remains tied to its own source and payload.

## Native contents integration acceptance

AWE source **872b0ee** pins canonical Shared **7685cab4d77f39df45669dc0216fe29a25015a69**.
Shared Core Release and **24/24** reader/formatting cases pass. AWE portable Release,
**7/7** archive/workspace cases (three new reader-adapter cases plus four existing workspace cases),
and Windows GUI Release pass at those exact commits, with zero failures, skips or errors.
The actual adapters cover duplicate OMT occurrences, source replacement, range reads beyond the
then-current 64 MiB media allowance, and compressed cabinet replay/search across buffer boundaries.

The Windows build retains 13 existing warnings. Portable builds emitted 44 Shared and 47 AWE
warnings, including existing SharpGLTF/source-generator/analyzer diagnostics and unavailable NuGet
vulnerability metadata; no new diagnostic belongs to this increment. The first Core build's byte-span
inference errors were fixed before these passing checks. Locked restore, isolated one-node
compilation and the default 4 GiB admission check were retained.

Canonical Shared receipts under `TestOutput/archive-waveform-20260914/`:
`ContentCoreBuild02`, `ContentCoreTests01`, `ContentAwtBuild01`, `ContentAwtTests01`,
`ContentWindowsBuild01`. Actual native mode switching, paging/search, keyboard navigation,
resizing, pseudo-localization and retirement interaction remain unverified. Wider corpus and
Linux/macOS/publish gates remain open. These results do not complete the domain-presentation milestone.

## Direct OMT integration acceptance

Implementation **6cd0e6e**, portable/test checkpoint **851de79**, and final native source
**14d14cd** retain Shared runtime **55308b70719dde5924cc7bd8e3da2ceb8e0207bd**.
Portable Release and **115/115** focused cases pass, with zero failures or skips. The Windows GUI
Release build passes with zero errors. Final warning counts remain the existing 25 portable and
13 Windows warnings; no new source diagnostic remains. Builds use locked restore, isolated one-node
compilation and the default 4 GiB admission check.

Cases cover raw occurrences, safe original exports and CLI JSON, strict-source boundaries,
independent stream ownership/cancellation, source replacement, original cabinet behavior, canvas
pixels/alpha, cache reuse and allocation bounds. The first compilation's adapter-helper mismatch
and new analyzer warnings were corrected. A new palette fixture encoded its count at the wrong
offset; that fixture was corrected without relaxing production allocation admission.

Canonical Shared receipts under `TestOutput/archive-waveform-20260914/`:
`OmtBrowserAwtBuild03`, `OmtBrowserAwtTests02`, `OmtBrowserWindowsBuild02`.
Actual native interaction, private OMT corpus acceptance, Linux/macOS and current publish validation
remain open. September 9 evidence below retains its original cabinet source/package boundaries.

## Acceptance on September 9, 2026

The Windows Release solution build passed with **0 warnings and 0 errors** for both existing targets:
portable `net10.0` and GUI `net10.0-windows10.0.26100.0` with minimum Windows version 17763. Shared
Core/Media/WinUI dependencies remain exactly `0.1.0-preview.20260909.4`. No package lock changed.

The default Windows suite passed **351 tests**, with **188 explicit corpus tests unselected**. A
separate focused run passed **19/19 with no skips**: 14 cabinet behavior tests, four existing workspace
lifetime tests, and the full cabinet corpus test. The corpus test decoded **18,653 records totaling
4,103,343,018 bytes** across nine builds and matched **27 SHA-256 values** to independently installed
originals. Those test sets overlap; their counts are not additive.

The actual Windows GUI passed duplicate selection, selection retained across filters, a decoded image,
WAVE playback progression from 00:01 to a 00:02 duration, stopping on view changes, explicit unsupported
native preview, four exact-hash selected exports through its real folder picker, refresh, switching to
native folder Maps, and reopening the archive through the file picker. The owned process exited.
The final Windows GUI executable also passed 14 actual CLI invocations: metadata, explicit-selection
guards, four originals, overwrite refusal and nine real cabinet catalogs.

Linux validation used a fresh source-only snapshot, independent NuGet cache and **full-matrix locked
restore**, followed by `--no-restore` portable build and trimmed self-contained publish. It passed the
same **19/19 tests with no skips**, including every corpus record and the 27 installed-file comparisons.
The published binary passed the same 14 JSON/export CLI checks. Both committed lock hashes remained
identical before restore, after restore and after publish. Linux did not exercise a GUI or audio
device; macOS remains unverified.

Reproduce the Windows checks after the build:

```powershell
./tools/scripts/build.ps1 -Isolated -MaxNodes 2 -BuildArgs '--no-restore'
dotnet tests/AweMultitool.Tests/bin/Release/net10.0/AweMultitool.Tests.dll --progress off --no-ansi
dotnet tests/AweMultitool.Tests/bin/Release/net10.0/AweMultitool.Tests.dll --filter-class '*CabinetBrowsingTests' '*CabinetCorpusTests' '*ExploreWorkspaceTests' --explicit on --show-live-output on --no-ansi
./tools/scripts/test-archive-smoke.ps1 -Fixture C:/path/to/synthetic/data1.hdr -Output C:/path/to/fresh-output
```

The synthetic GUI/CLI fixture is created by the companion shared repository's
`tools/validation/awt-archive-smoke.py`. It contains two distinct same-named PNG records, a two-second
PCM WAVE and an unsupported native record, with independent expected hashes. No game file is shipped.

Ignored Windows evidence lives under `artifacts/modernization/archive-*.log`. Shared evidence is
`TestOutput/awt-archive-windows-cli-final`, `TestOutput/awt-archive-pdb-final.json`, and
`TestOutput/linux-acceptance/awt-archive-v1`; shared `docs/linux-validation.md` records exact Linux
commands and immutable source/binary/lock hashes. These archive checks used the current Windows
**build output**. The earlier local Windows publish acceptance in `docs/modernization.md` predates
this increment and describes that earlier bundle.

## Disc-source integration check — September 25, 2026

At AWE **0c2c5a6** (feature **501fe76**) with unchanged Shared pin **dacc231**,
portable Release builds with 24 existing warnings, zero errors and no changed-file
diagnostic. All **85/85** selected disc, cabinet, OMT, contents, details and export
cases pass, including 19 new disc adapter/CLI/details cases. Windows GUI Release
builds with **zero warnings and zero errors**. Receipts `DiscExploreAweBuild02`,
`DiscExploreAweTests02` and `DiscExploreAweGui01` are under canonical Shared
`TestOutput/archive-waveform-20260914/`. Builds reused existing restore assets with
unchanged dependency inputs, default 4 GiB admission, isolated compilation and one
node. These are build/test results, not clean recursive restore or publish evidence.

The first test run passed 84/85: the new pseudo-localized numeric expectation was
incorrect. The correction also removes five new analyzer findings; no prior
regression assertion or runtime behavior was weakened. Actual GUI disc interaction,
private disc corpus checks and broader optical/release acceptance remain open.

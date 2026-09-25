# Archive Explore sources

Explore opens InstallShield `.hdr`/first `.cab` sources and direct revision-two `.omt` containers
through the same native archive browser and shared source session. Opening reads the catalog without
extracting a replacement folder. A bare archive path starts the Windows GUI with that source;
`archive-browse` provides the portable catalog and selected-original export workflow. Existing
`archive` extraction and native folder workflows remain available.

Data and Assets share one persistent catalog, filters and checked selection. Data shows original
record metadata; Assets adds previews and image thumbnails. Preview focus is independent of export
checks. Checked entries survive filtering and view changes. Refresh publishes a new source generation
and clears the old selection. Returning to a folder restores its applicable native panes, including
Maps. Source replacement or leaving media preview stops playback.

## Exact identities and original export

Each original record has an ordinal identity such as `records/00000017`. For InstallShield, the source
ID includes the absolute header URI and SHA-256 of the exact bounded bytes parsed as the file table.
For OMT, it includes the absolute container URI and a catalog SHA-256 over the big-endian 64-bit
container length, original eight-byte header and exact parsed directory bytes. Neither catalog hash
is a digest of every asset payload.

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
```

The banner-free JSON report retains the existing cabinet schema, identities, original index/path,
volume, offsets, stored/decoded lengths, compression, planned paths and capabilities. OMT reports
`format: "omt"`, `sourcePath`, `catalogSha256` and `formatVersion` in place of cabinet header fields;
its rows add `chunkType`, signed `chunkId`, `rawName`, `typeOrdinal` and `indexWithinType`, and omit the
cabinet-only volume. `--output` requires explicit `--entry` identities. All identities are validated
before writing. Exit codes remain 0 for success, 1 for operation/export failures, 2 for invalid
selection and 130 for cooperative cancellation. Help is available through `archive-browse --help`.

## Preview ownership and supported scope

A preview acquires the current source lease and materializes only its selected original into an owned
temporary file. Image and WAVE readers sniff those bytes; other audio/video goes through the existing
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
Nested archive browsing, obfuscated cabinet records and payloads spanning cabinet volumes remain
unsupported. Selecting a later cabinet volume without its same-stem header is unsupported; open
`data1.hdr` to catalog ordinary numbered volumes.

Maps, native model companion resolution and dialogue/audio binding still require a game folder.
Unsupported individual records retain metadata and original export within the read budget; having a
catalog entry does not imply that its game-specific preview or conversion is implemented.

## Bounds, source changes and cancellation

The existing 256 MiB stored/decoded record limit and 64 MiB preview-original limit remain unchanged.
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
scanline unpacking and pixel conversion. Thumbnail hashing and fitting remain bounded synchronous
stages with cancellation checks around them.

Header/volume or OMT container length and last-write-time checks require refresh after ordinary
source changes. These filesystem stamps cannot detect deliberately timestamp-preserving, same-size
mutations. Catalog hashes cover metadata only; the thumbnail's same-read payload hash serves a
separate cache invalidation purpose.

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

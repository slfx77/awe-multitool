# InstallShield Explore source

Explore can open an InstallShield `.hdr` or its first `.cab` sibling as a shared source. Opening reads
the header catalog; it does not extract the installation or open every payload volume. A bare archive
path starts the Windows GUI with that source, while `archive-browse` selects the portable CLI.
The existing `archive` extraction verb and all native folder flows remain available.

Data and Assets share one persistent catalog, filter and checked selection. Data shows original record
metadata; Assets adds standalone image and WAVE preview. Checked entries survive filtering and view
changes. Refresh publishes a new source generation and clears the old selection. Returning to a folder
restores the seven native panes, including Maps. Changing source stops old audio playback.

## Exact identities and original export

Each file-table position has an ordinal identity such as `records/00000017`. The source ID includes
the absolute header URI and SHA-256 of the exact bounded bytes parsed as the file table. Original
paths remain metadata: duplicate, case-equivalent and sanitized names never collapse into a lookup
key. Header identity is not a digest of all payload volumes.

Export destinations are planned for the complete catalog before selection. Portable path sanitization
retains relative directories and removes traversal components. Conflicting filenames or file/directory
paths receive `.entry-<eight-digit-index>` before their extension, with a further numeric suffix if that
name itself conflicts. Directory case follows the first catalog spelling. Selecting a subset does not
change its planned destinations. Existing files, case-equivalent paths and linked output descendants
are refused. A failed record is reported independently; completed originals remain available.

The GUI captures selected references and a source lease before opening the output picker. The export
has its own cancellation token, so a later browsing change cannot substitute another source. It reads
one bounded decoded entry at a time, copies to an exclusively created temporary file, checks the
declared size and SHA-256, and commits without overwriting. Cancellation or failure removes the owned
temporary file. Export emits decoded **original file bytes**, without image, audio or model conversion.

```text
AweMultitool archive-browse data1.hdr
AweMultitool archive-browse data1.cab --entry records/00000000 records/00000017 -o originals
```

The banner-free JSON report includes schema version, source/header identities, original index/path,
volume, offset, stored and decoded lengths, compression, planned export path, conflict status and
capabilities. `--output` requires explicit `--entry` identities. All identities are validated before
writing. Exit codes are 0 for success, 1 for operation/export failures, 2 for invalid selection, and
130 for cooperative cancellation. Help remains available through `archive-browse --help`.

## Preview ownership and supported scope

An archive preview acquires the current source lease and materializes just its selected original into
a unique temporary directory. Existing image sniffing/decoding and WAVE parsing operate on those
bytes. No companion names are guessed or whole-install extraction performed. The temporary original
is removed after decoding; image pixels or audio bytes remain independently owned by the preview.
Source retirement, a different row, or leaving Assets cancels obsolete work and suppresses stale
results. Audio playback starts only on Play and uses the existing per-player temporary-file owner.

The verified corpus contains four InstallShield 5 cabinets and five InstallShield 7 cabinets. The
underlying reader retains its existing version-6 dispatch through the version-7 layout, but this
increment has no version-6 fixture acceptance evidence. Other archive families, nested archive
browsing, obfuscated records and payloads continuing across volume boundaries are unsupported.
Selecting a later cabinet volume without its same-stem header is also unsupported; open `data1.hdr`
to catalog entries distributed across ordinary numbered volumes.

Maps, native model companion resolution and dialogue/audio binding still require a game folder.
Archive previews support independently decodable images and WAVE only. Unsupported records keep
their metadata and original-export action; the UI states why no preview is available.

Allocation limits are 16 MiB for the header, 256 MiB each for a record's stored and decoded size,
64 MiB for a preview's original bytes and 16,777,216 decoded image pixels. The existing cabinet reader
allocates complete stored/decoded arrays; the export copy itself uses a 64 KiB buffer. Cancellation is
checked before and after each native cabinet/image decode and during copying, rather than interrupting
those synchronous decoders mid-call. Header and volume length/mtime checks require refresh after
ordinary source changes; they do not detect timestamp-preserving, same-size mutations.

The cabinet inflater now processes the entire declared block chain and rejects output beyond the
declared decoded length. Previously a valid longer DEFLATE block could silently return a truncated
prefix. A discriminating malformed fixture protects the correction; the nine-cabinet sweep below
verified the stricter behavior against all available original records.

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

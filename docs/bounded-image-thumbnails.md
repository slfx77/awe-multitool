# Bounded image thumbnails

## Authored DDS mip previews

Textures uses Shared's native mip selector and validated authored extents.
Only stored loose DDS levels are offered; ordinary images and OMT canvases do
not acquire generated levels. AWE retains its floor-scaled packed channels and
white defaults for missing color. Lower levels use bounded row reads and the
existing latest-only preview job/source lease. Invalid lower metadata leaves a
valid historical top-level preview available, with a localized diagnostic in
Details. Displayed dimensions and level describe the actual preview.

Selecting a lower level preserves browser focus, checked export selection,
channel and zoom. Selected, checked and batch exports still use full-resolution
pixels; a preview choice does not change CLI/export semantics or thumbnail
recipes. Failed level changes restore the previously displayed level choice.

Shared runtime **2ef42eb**, cleanup/pin **9598265**; AWE tested **93e61f6**.
Portable Release passes with 14 existing warnings, all **343** selected
DDS/image/texture-export/model/CLI cases pass, and Windows GUI Release passes
with zero warnings/errors. The actual built application starts. Desktop capture
did not correspond to AWE, so no input was sent and native mip, keyboard,
localization and source-replacement interaction remain pending. Exact receipts,
including initial repaired analyzer findings and a rejected test filter, are in
Shared WORKING-STATE (`DdsMipAwe*`).

## Shared ordinary-image decoding

`ImageFrameDecoder` owns ordinary first-frame identification, decoding and pixel
copying in Shared. `ImageThumbnailDecoder` remains a compatibility delegate, so
existing thumbnail limits and recipes remain in their adapters. Full-image calls
use their own area and dimension limits; they are not resized. The decoder's
private allocation-group limit follows admitted frame dimensions, with the
existing 128 MiB minimum and no retained pool. It is not a process-memory cap.

AWE's `LooseImageFile.Decode` path and byte-array entry points delegate to this
implementation. Existing overloads remain callable; cancellation-aware overloads
feed the token into actual reads and pixel processing. `ITextureSource`, the
loose source and cache pass it through for the Textures GUI and shared texture
export operation. Scene art and Granny loose-model textures also forward their
request lifetime. DDS interpretation remains in AWE and uses its streamed reader.
Returned ordinary pixels retain full dimensions and straight alpha, and source
bytes remain unchanged. Static image APIs still return one frame; this does not
implement animated-image viewing. Metadata classification and encoded-PNG
passthrough keep their separate existing behavior.

The integration tests exercise actual path, byte, interface/cache and export
routes, including malformed later animation frames, full-size images wider than
thumbnail policy, cancellation and exact PNG output.

Shared runtime `d78cacb`; AWE runtime `caaf214`, tested checkpoint `88bae11`,
exact Shared pin `d78cacb`. `ImageFrameSharedBuild01` passes with 102 existing
warnings and no changed-file diagnostic; `ImageFrameSharedTests01` passes all
29 decoder cases. Final `ImageFrameAweBuild02` passes portable Release with
14 existing warnings and no changed-file diagnostic. `ImageFrameAweTests02`
passes all 222 selected image, thumbnail, texture export, scene-map and Granny
reader/builder cases. `ImageFrameAweGui01` passes Windows GUI Release with
zero warnings/errors; compiled, not launched. These receipts are beside the
previous runs in canonical Shared `TestOutput/archive-waveform-20260914/`.

The first AWE run passed 202 selected cases. Its new cancellation-overload
warnings in older tests were corrected at `88bae11`; the final selection also
includes the two Granny test classes affected by that correction. The legacy
byte/path overload compatibility assertion remains, with one narrowly scoped
analyzer suppression. Builds reuse existing restore assets and the default
4 GiB admission gate; no new native interaction or release acceptance is claimed.

## Cancellable model-texture preparation

Loose model-texture PNG preparation now forwards cancellation through the same
`ITextureSource.Encode` seam for loose and container inputs. ASE and Granny
material resolvers pass their request token into the loose adapter. Source reads
use Shared's existing 64 KiB read loop and record the same bytes in the existing
fingerprint transcript before interpretation. The returned model image still
owns its complete encoded PNG; this does not claim streaming model-image output.

Shared `PngExporter` owns cancellable normalization, preserving exact input PNG
bytes and the existing multi-frame and metadata behavior for other formats.
`ImageAlphaAnalyzer` owns the RGBA and encoded-image scans used for opaque,
cutout and soft-alpha facts. These facts describe the root frame, as before;
full animation decoding remains distinct from the static first-frame API.
AWE's DDS parser remains application-owned and its decoded pixels use the same
shared alpha analysis and PNG exporter. The two former local alpha scans are
removed. This preparation change does not change renderer blend policy.

Shared runtime `df41387`; AWE implementation and tested source `82fa52f`, exact
Shared pin `df41387`. `TexturePngSharedBuild01` passes with 102 existing warnings
and no changed-file diagnostic; `TexturePngSharedTests01` passes all 23 PNG/alpha
cases, including cancellation during real decoder reads and encoder writes.
`TexturePngAweBuild01` passes portable Release with 37 existing warnings and no
changed-file diagnostic. `TexturePngAweTests01` passes 170 selected cases; six
explicit CanvasCatalog corpus cases and the explicit Biologist texture case were
excluded, and remain outside this acceptance. The 12 new application cases cover
actual direct, texture-interface/cache, ASE and Granny resolver routes, metadata,
alpha classification, fingerprints, cancellation and complete animated output.
`TexturePngAweGui01` passes Windows GUI Release with zero warnings/errors;
compiled, not launched. All handles are terminal.

Receipts use the same canonical Shared output directory, default 4 GiB admission,
isolated compilation and existing restore assets. This closes cancellable loose
model-texture preparation, not complete OMT encoder cancellation, native workflow
interaction, broader corpus, clean restore/publish or platform acceptance.

## OMT PNG cancellation

`OmtTextureSource` now passes its reader's original cancellation token into
Shared PNG encoding and shared alpha analysis. This covers retained occurrences,
borrowed streams and the new cancellable span overload; the prior span API
remains callable. Shared `BorrowedBinaryReader` exposes the captured token and
preserves it in nested span views as it already did for stream views. Canvas
model adapters and registered Granny companions therefore retain cancellation
through PNG compression without inventing another source or lifetime owner.

The local `HasZeroAlpha` scan is removed. OmCv keeps its existing binary-alpha
interpretation (`HasSoftAlpha` remains false), PNG pixels remain unchanged and
borrowed source ownership/cursor rules remain intact. Focused tests cover actual
PNG output, span/stream/retained-source equivalence, canceled reads and retry.
Shared `96fd21c` passes Release with 45 recorded warnings and no changed-file
diagnostic; all 13 binary-reader cases pass. AWE `972825a`, pin `96fd21c`, passes
portable Release with 14 existing warnings and no changed-file diagnostic.
`ArchiveMediaOmtAweTests02` passes all 189 selected cases, including OMT encoding,
shape cancellation, larger-media admission and archive/source ownership. The
initial 150-case pass at `502e025` exposed three new build diagnostics; `972825a`
corrects them, including forwarding the borrowed token into shape parsing.
Receipts `ArchiveMediaOmtAweBuild02` and `ArchiveMediaOmtAweTests02` are in the
existing canonical output directory. Windows GUI compilation passes at the later `7575c69` channel-adoption checkpoint
below; native interaction and broader corpus/release gates remain open.

## Image-channel inspection and registered Granny preparation

Runtime `2c1c41c`, tested `7575c69`, exact Shared pin `35fd68f`: Textures and
Archive/Files pass original straight RGBA into Shared `ImagePreviewControl`.
RGBA, opaque RGB and grayscale red/green/blue/alpha views retain source pixels,
export checks, mode, zoom and pan. Shared copies the displayed source and performs
one cancelable conversion at a time, replacing obsolete requests. Pane disposal
clears retained pixels and drains conversion; failures reach existing diagnostics.
Bitmap-only consumers retain their existing API without channel inspection.

The registered GRN/GR2 loose-companion adapter also uses Shared PNG encoding and
alpha analysis with its request token, removing its duplicate scan. Original PNG
bytes and metadata remain exact; non-PNG preparation preserves decoded pixels.
Four new adapter cases verify PNG/TGA binary and soft alpha, hidden RGB, original
metadata, source identity, cache reuse and cancellation of cached results.

At `7575c69`, `ImageChannelsAweBuild02` passes portable Release with 14 existing
warnings and no changed-file diagnostic; `ImageChannelsAweTests01` passes all 217
selected cases; `ImageChannelsAweGui01` passes Windows GUI Release with zero
warnings/errors, compiled not launched. Shared `35fd68f` passes Release and all
31 channel/pixel cases. The first consumer build found a missing test namespace
and cancellation-style diagnostic; `7575c69` corrects both. Receipts remain under
canonical Shared `TestOutput/archive-waveform-20260914/`, using the default 4 GiB
gate, isolated compilation and existing restore assets. Native channel interaction,
keyboard/localization/resize checks and clean publish/platform gates remain open.

## Thumbnail policies

Textures and Archive use Shared `ImageThumbnailDecoder` for ordinary-image
metadata and first-frame pixels, then Shared `ImageThumbnailFitter` for the
existing alpha-weighted pixel-art fit. AWE retains OmCv and DDS interpretation;
the DDS top-mip reader receives cancellation during source reads and pixel rows.

Both loose-image storage paths admit at most 16 Mi pixels and an 8192-pixel
source edge before pixel decoding. Requested output edges are limited to 2048.
These bounds apply when caching is disabled or unavailable and when an encoded
file is larger than the 16 MiB persistent snapshot limit. Such larger files keep
the streamed path; they are not copied into a complete encoded byte array.

Ordinary thumbnails identify and decode only the first animation frame. A broken
later frame does not prevent valid first-frame artwork. The private decoder
configuration uses one worker, skips metadata, retains no allocator pool and
limits each allocation group to 128 MiB. That allocator limit is not a total
process-memory ceiling. Identified frame limits and the existing bounded gallery
workers constrain additional pixel storage. The shared decoder restores the
borrowed cursor and leaves it open on success, failure and cancellation.

The loose recipe changes to `awt-loose-image-first-frame-canvas-fit-v2`, invalidating
previous entries by recipe while retaining source/content/occurrence identities
and the shared 512 MiB disk eviction budget. Archive's equivalent first-frame
pixel policy and recipe remain unchanged. Thumbnail failure does not alter full
image viewing or export capabilities.

`LooseImageThumbnailAdmissionTests` covers cached, disabled and streamed paths
with malformed later GIF frames and oversized metadata without backing pixels.
Existing producer tests cover pixel parity, cache invalidation and source
ownership. Shared tests cover decoding cancellation and borrowed cursors. These
checks are separate from native UI and private-corpus acceptance.

## Full Archive and Files image previews

The registered `ArchivePreviewOperation`, also used by the loose Files pane, now
uses the same Shared decoder for full-size ordinary-image previews. It enforces
the caller's pixel-area limit before decoding, limits animation to its displayed
first frame and propagates cancellation into decoder reads and pixel copies.
It does not apply thumbnail resizing or the 8192-pixel thumbnail edge limit.
DDS keeps AWE's interpretation with cancellable parsing; OmCv, WAVE and native
media admission retain their existing paths. The prepared file remains owned by
the caller, and unknown-image inspection closes its cursor before native media
preparation can take ownership. Source-byte limits and export behavior are unchanged.

`ArchiveImagePreviewTests` adds nine cases for animated and malformed-later-frame
GIF input, dimension admission before absent pixels, wide full-resolution images,
malformed admitted pixels, pre-cancellation and DDS. Each terminal path checks
the caller's original file bytes and exclusive reopening.

Runtime `2d51fbf`, Shared pin `b2ccb51`: `ArchiveImagePreviewAweBuild02` passes
portable Release with 14 existing warnings and no changed-file diagnostic.
`ArchiveImagePreviewAweTests02` passes all 25 focused cases, including the nine
new cases and existing native/WAVE/OmCv preview regressions. The first run also
passed 25 cases; its two new analyzer warnings were corrected before the final
run. Receipts remain beside the earlier runs listed below. Default 4 GiB
admission and existing restore assets were used. This slice changes portable
processing only; it has no new Windows GUI build or native-interaction evidence.

## Verified checkpoints

Shared implementation `b2ccb51`; AWE runtime `2293dc3`, verified application
checkpoint `23cab48`, exact submodule pin `b2ccb51`. Receipts are in canonical
Shared `TestOutput/archive-waveform-20260914/`:

| Receipt | Result |
| --- | --- |
| `FirstFrameSharedBuild02` / `FirstFrameSharedTests02` | Release build, 102 existing warnings; all 35 decoder/fitter checks pass; no new-file diagnostic |
| `FirstFrameAweBuild04` | Portable Release passes at `23cab48`, 14 existing warnings; no changed-file diagnostic |
| `FirstFrameAweTests01` | At `2293dc3`, 67 pass including all selected thumbnail and sequential-reader cases; one new export fixture had the wrong filename-order assumption |
| `FirstFrameAweTests02` | At `efa0dd1`, 21 pass, including DDS/OmCv and both package cases; the GLB case stopped at the production memory gate |
| `FirstFrameAweTests03` | At `23cab48`, all three actual cabinet GLB/package cases pass after memory recovered; no admission override |
| `FirstFrameAweGui01` | Windows GUI Release at `23cab48` passes, zero warnings/errors; compiled, not launched |

The export fixture now gives its valid/corrupt/valid records the same original
filename and asserts their ordered occurrence paths, preserving Shared's existing
filename sorting. The initial AWE build also found a missing test namespace and
changed-file analyzer diagnostics; these are corrected. The initial Shared
cleanup warning is corrected in `b2ccb51`. Earlier receipts retain those outcomes.
All runs use the default 4 GiB admission and isolated compilation; builds reuse
existing restore assets. No clean restore, publish, native interaction or broader
private-corpus acceptance is inferred from these checks.

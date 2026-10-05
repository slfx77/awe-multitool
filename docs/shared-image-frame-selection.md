# Shared image-frame selection

## Textures adoption — September 28, 2026

AWE **da84538**, exact Shared **0a5dd2d**, also adopts frame selection in the
Textures pane. `TexturePreviewPreparation` delegates loose-image discovery and
indexed replay to Shared through one file handle. The existing latest-only job
serializes frame and mip requests; publication checks the source generation,
occurrence and both selected identities. Failed selections restore the displayed
choices. Language changes retain the view, and subresource changes retain zoom,
pan and channels. Details show a one-based frame number; an incomplete census
never presents its admitted prefix as the total.

The selector admits at most 256 frames and 256 MiB of prefix/scratch/result RGBA.
Textures retains its existing managed-array limit for the first frame, distinct
from Archive's policy below. Malformed or limited additional-frame discovery
leaves that initial preview usable. DDS mips and OMT canvases keep their existing
interpretation. The loose-image index and material lookup precedence are unchanged;
for example, APNG carried in an already admitted `.png` exposes frame choices.
Selected PNG export remains the full-resolution **first frame**, including when
a later frame is displayed. Gallery thumbnails likewise stay static.

Locked portable Release passes with 14 existing warnings and none in changed
files; all **60** selected preparation/details/mip/first-frame/export cases pass,
no skips. Windows Release passes with **zero warnings/errors**, and the actual
application starts. Receipts and the eight payload hashes are under Shared
`TestOutput/archive-waveform-20260914/TextureFramesAweBuild01`, `TextureFramesAweTests01`
and `TextureFramesAweGui01`. Actual interaction passes red/blue frame selection,
one-based details, 100% zoom and Red-channel retention across frame changes,
and navigation away/back with the source and preview retained. The thumbnail
stays on frame one. Pan offset, failed selection restoration, rapid replacement,
live language changes in this pane, current callable hashes and Linux/macOS remain
open; the earlier Archive localization evidence is separate.

The GUI also exposed an existing metadata defect: valid APNGs decoded but showed
"Unreadable header" in the gallery. **7366156** limits `LooseImageFile.Identify`
to first-frame metadata, retaining authored depth, transparency/palette declarations
and signature-based format identification. Tested source **e49de8a** passes
portable Release and all **19** affected metadata tests (including RGB24, RGBA32,
RGBA64 APNG and the unchanged PNG/TGA metadata cases). Final locked Windows
Release passes with **zero warnings/errors** and actual startup succeeds.
`TextureFramesMetadataAweBuild01/Tests01/Gui01` retain those separate receipts and
final payload hashes. The corrected GUI is left open as PID 5432 with no source
loaded; the corrected metadata label was verified through portable tests, not a
second folder-picker/GUI replay. No source, submodule or payload copies were made.

## Archive implementation

The Archive/Files image preview now exposes an explicit frame selector for ordinary
images with more than one admitted stored frame. Shared owns frame discovery,
decoding, the selector and its live-localized labels. AWE supplies preview limits,
the prepared archive input and source lifetime. Selection displays one frame; it
does not start animation or autoplay.

Shared recognizes GIF, APNG, WebP and supported uniform classic TIFF frame/page
layouts. Nonuniform TIFF pages, BigTIFF and WebP metadata before a later selected
frame remain explicit layout limits. The selector describes an admitted prefix, not an assumed total frame count. A
structurally admitted frame can still fail when its compressed pixels are decoded.

## Preview policy

- Existing encoded-image limit: **64 MiB**.
- Existing per-frame image limit: **16,777,216 pixels**, without a thumbnail edge limit.
- Frame discovery/selection: at most **256 frames**, with a **256 MiB** aggregate
  decoded RGBA budget. Shared reserves the decoded prefix plus one canvas-sized
  scratch buffer and the independent returned RGBA array: `(prefix + 2) × RGBA canvas bytes`.
  This is a pixel-storage policy, not a total process-memory guarantee.

The initial preview keeps the established first-frame decoder. Bounded frame
discovery follows that decode; malformed later metadata or a discovery limit
leaves the first image usable and displays a diagnostic. The original per-image
pixel limit continues to govern that first-frame path. Selecting an additional
frame must satisfy the explicit prefix policy. Both existing first-frame and new
indexed decoding now read the borrowed stream directly, avoiding ImageSharp's
whole-source staging for non-memory streams. Cancellation is checked at physical
reads and pixel copies; synchronous codec computation between reads is not
independently interruptible.

DDS continues to use AWE's existing authored-mip interpretation and Shared's mip
selector. It does not acquire ordinary image frames. Canvases and media likewise
do not acquire fabricated frames. Image dimensions report the displayed pixels;
frame and mip changes preserve the shared image control's zoom, pan and channels.

## Ownership and publication

`ArchiveImagePreviewInput` retains the existing materialized entry and original
source lease when additional frames or mips are selectable. Both selectors submit
one combined `(mip level, frame index)` request through the same `LatestOnlyJob`
and serialized decoder slot. There is no second frame scheduler or source owner.

Publication requires the current request revision, retained input identity,
source snapshot and both selected identities to match. A failed current request
keeps the displayed pixels and restores the changed selector to the last displayed
choice. Source replacement and shutdown cancel and drain admitted reads before
releasing the prepared file and source lease, in that order.

Preview selection remains independent of checked exports. Export still reads the
original entry bytes; selecting a later frame or lower mip does not substitute
displayed pixels into an export or change export order.

## Validation

Application implementation **9d9e8b9** pins Shared **69850e5**. Shared passes
Release and **76** focused frame/thumbnail cases; AWE passes portable Release and
**117** selected consumer cases, with no skips. The builds retain 106 Shared and
37 AWE existing warnings, none in changed files. Receipts are in canonical Shared
`TestOutput/archive-waveform-20260914/ImageFramesSharedBuild02`, `SharedTests02`,
`AweBuild01` and `AweTests01` (each uses the `ImageFrames` prefix).

`ArchivePreviewFrameTests` covers distinct pixels and unchanged bytes, malformed
later metadata, frame-count/storage limits, DDS isolation and latest-only
coordination. Existing first-frame, mip retirement and thumbnail tests pass
unchanged. Shared additionally verifies source origins, TIFF pointer masking,
composited frames and direct reads without whole-source staging. The initial
Shared failure and its corrected WebP layout boundary remain in the receipts.

The historical `ImageFramesAweGui01` did not complete: running AWE PID 40592 locked six Shared DLLs
at output copy (MSB3021/MSB3027). No successful GUI payload or new payload hashes
are claimed for that attempt. The later owner-authorized GUI pass at AWE
`45bd444` / Shared `0a5dd2d` passed locked Windows Release, actual GIF/APNG frame
selection, keyboard selection and live pseudo-localization retaining the selected
frame. Canonical Shared `docs/awt-image-native-gui-20260928.md` records that exact
payload and scope. Failure restoration, rapid replacement and wider lifecycle
coverage remain. These components do not complete broader media, consumer
migration or release acceptance.

### Files recovery follow-up — October 4, 2026

At application `886c49f5` / exact Shared pin `535f8b87`, Windows Release builds
with zero warnings/errors. Actual Files interaction retains the red first frame
and restores Frame 1 after a corrupt APNG second frame fails. A valid APNG can
then show its blue second frame. Consecutive selections and a same-folder source
Refresh retain the final green image without stale frame controls or diagnostics.
Native Close terminates the process, and all eight fixture files retain their
hashes and allow exclusive read/write opens. The process exit code was unavailable;
the raw harness assertion is retained rather than counted as a zero-exit pass.

Canonical Shared `docs/image-frame-selection.md` and its visual review page
record the built payload, script, screenshots and receipts. This does not verify
in-flight overlap, different-folder replacement, Textures failure recovery or
complete handle retirement. No runtime or pin changes accompany this check.

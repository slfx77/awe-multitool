# Archive image-frame selection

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

Build and test execution are pending. `ArchivePreviewFrameTests` adds focused
coverage for distinct stored pixels and unchanged bytes, malformed later metadata,
frame-count and decoded-storage limits, DDS isolation, and latest-only coordination
between frame and existing mip requests. Existing mip retirement checks remain
unchanged and exercise the same input drain.

GUI interaction has not been verified. No desktop interaction was performed for
this increment. Frame selection and failure restoration, rapid replacement,
viewport retention, localization, source replacement and window retirement still
require interaction evidence. This component does not complete broader media,
consumer migration or release acceptance.

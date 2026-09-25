# OMT gallery thumbnail persistence

This document retains the original September 14 candidate record. Current
loose-image caching and its verification are recorded in
[Media exports and loose-image thumbnail caching](media-jobs-and-loose-thumbnails.md).
The uncached loose-image boundary described below is historical.

The current fitter is shared: AWE **0a78e71** / Shared **2acb03a** delegates
integer enlargement and alpha-weighted reduction to `ImageThumbnailFitter`, with
cancellation inside pixel loops. Pixels and recipe identity remain compatible;
`CanvasThumbnailer` is now only a canvas adapter. Portable/Windows GUI Release
and **86/86** affected checks pass; see [the current archive integration](formats/archive-explore.md).

**Unvalidated implementation candidate.** This work starts from complete AWT
checkpoint `2cf7118eb64c173697bf0d9f890ef83b2b1a50e0` and pins Shared candidate
`eb9d8000fe93ba901c948268d4da5ee6e54733ed`. Neither candidate has passed C# build,
test or native GUI acceptance. The accompanying
`omt-thumbnail-cache-candidate.json` records exact source hashes and static checks.

This candidate connects `TexturesTab.PresentSource` to the shared persistent
thumbnail cache for opened `OmtTextureSource` inputs. It is the first TB3 consumer
increment. It does not complete thumbnail mode, audio/video artwork, actor
portraits, waveform presentation, or the remaining application migrations.

`MainWindow` owns a shared `ApplicationThumbnailCache` and passes it to the retained texture tab.
Its default directory is `Slfx77/AweMultitool/Thumbnails` below the platform's
per-user cache root. All future AWT artwork producers can use this same owner and
the shared 512 MiB application budget. Lazy initialization, reads and writes run
on the existing thumbnail worker. Storage failures preserve generated previews.
Initialization failures remain recorded for this window lifetime. Application
identities, platform paths, optional storage and clear/error handling live in the
shared implementation; AWT supplies only its invariant `AweMultitool` identity.

`OmtThumbnailProducer` validates source ownership and the leaf range. Eligible
requests copy only that leaf from the already opened container, then hash and
decode the same owned bytes. There is no file reread, whole-container copy or
whole-container hash. OmCv palettes, transparency and compression inputs are
inside the leaf; this recipe requires no external companion. Source generations,
localized captions and catalog-only header facts are not persistent identities.

The key includes an encoding revision, decoder/fitting recipe revision, source
path, occurrence path, origin, chunk ID, offset, length, source name, relative
directory, requested device-pixel size, explicit no-companion recipe marker and
SHA-256 of the actual leaf snapshot. Strings use strict UTF-8 and length prefixes;
path/name delimiters cannot alias different field partitions. Keys exceeding the
shared 64 KiB representation bound fall back to uncached output. Source paths are
retained conservatively; aliases may cause misses, never intentional merging.

Persistence eligibility is limited to a 16 MiB leaf, an 8192-pixel source edge,
64 MiB combined decoded surface and RGBA payload, and a 2048-pixel requested cell.
These are cache-pilot limits. Ineligible requests retain the previous uncached
`source.Decode` → `CanvasThumbnailer.Fit` behavior. Loose images also retain their
existing uncached behavior until they have a decoder adapter using the same read
for identity and pixels. This increment does not impose new format limits or
claim to harden the existing uncached decoder's allocation limits.

`CanvasThumbnailer` remains unchanged: small artwork uses integer nearest-neighbor
upscaling and large artwork uses alpha-weighted box downscaling. Cancellation is
checked between snapshot, cache, decode and fit stages; the existing decoder and
fitter do not accept cancellation internally. Shared `ThumbnailLoader` retains
its source-generation, realized-tile and preview ownership checks.

The texture filter flyout contains **Clear thumbnail cache**, using the existing
live localization bindings and automation ID `Textures.ThumbnailCache.Clear`.
Clearing runs through the existing background job owner. It does not replace the
source, current preview, checked state or realized thumbnails. Concurrent later
work can repopulate disk entries, as the shared cache contract specifies.

The 25 authored synthetic cases cover real OmCv decoding and fitting parity, a reopened hit that
must skip decoding, backing-buffer mutation after fingerprinting, deleted source
files, individual identity changes, delimiter ambiguity, malformed ranges,
cancellation, inaccessible/corrupt cache storage, eligibility fallback, retry
after decoding failures and source ownership through clearing. Test execution,
Windows GUI compilation and native interaction validation remain pending; source
review alone does not establish application readiness.

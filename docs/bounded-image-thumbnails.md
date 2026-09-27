# Bounded image thumbnails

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

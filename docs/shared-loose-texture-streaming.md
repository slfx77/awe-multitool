# Shared loose texture streaming

Runtime `69c114a` adopts canonical Shared `069452b` on September 28, 2026.
`LooseImageFile.Encode` now opens each loose model texture once and borrows it
through Shared normalization instead of copying the full non-PNG encoded file.
DDS retains its reader/top-mip policy. PNG retains original bytes and fingerprint
schema; other formats use the existing distinct observed-read fingerprint schema.
Model thumbnail keys already include the freshly prepared digest, so stale
non-PNG cache entries do not collide. Animation frames, metadata, dimensions,
alpha interpretation and CLI/export conventions remain.

Locked portable Release and 81 focused cases pass, no skips. Existing 37 build
warnings remain; changed files have none. Tests compare old/new encoded output,
preserve PNG/cancellation regressions, and verify BMP/DDS sources extended to
32 MiB allocate less than 8 MiB on the measured preparation thread, with and
without observed fingerprints. Decoded pixels and complete PNG outputs still
allocate. This is not a constant-memory guarantee for arbitrary images.

Locked Windows Release passes with zero warnings/errors. The actual rebuilt app
opens the five-record fixture archive and renders `models/own.grn` in the native
viewport with zero export checks and two explicit existing preview warnings.
PID55280 closed normally; PID18560 remains open. Shared receipts:
`TestOutput/archive-waveform-20260914/StreamTextureAweBuild01`, `Tests01` and
`Gui01` (the latter includes seven payload hashes and `interaction.json`).

Retained-source ASE companion buffering, private-corpus rendered fidelity,
in-flight GUI replacement, current callable reviews and platform/release gates
remain open. Other application source/pins are unchanged.

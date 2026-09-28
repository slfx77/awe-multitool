# Bounded retained ASE texture preparation

Runtime `f46be31`, verified checkpoint `24efa31`, exact Shared pin `1fac23d`.

`AseModelSourceTextures` replaces whole encoded companion arrays with Shared's
`SeekableInputSnapshot`: a read-only temporary file, bounded 64 KiB copying and
the exact whole-input SHA-256. Even seekable loose images use stable snapshots
so provenance and decoded appearance agree. Existing aggregate input/pixel limits,
source occurrences, donor precedence and ambiguity checks remain. PNG/APNG bytes
stay exact; ordinary images and DDS use streamed normalization/decoding.

`AseSourceTextureInput` keeps direct seekable OMT access and uses the same Shared
helper for forward-only containers. All acquired cursors and temporary files
retire with their preparation; the source remains borrowed. These are transient
files, not persistent backups. Prepared PNGs, decoded frames and the separate
conversion read cache still require memory.

Locked portable Release and 89 focused cases pass. The test-only disposal cleanup
then passes its 11 affected cases; final portable build has 14 existing warnings,
zero errors and no changed-file diagnostics. Virtual 16/32 MiB BMP companions
remain below 8 MiB current-thread allocation, with at most 64 KiB source requests.
Tests retain exact pixels/hashes, PNG bytes, source ownership, cancellation and
individual/aggregate caps despite absent or false size metadata.

Locked Windows Release has zero warnings/errors. Actual startup opens the existing
nine-record InstallShield fixture; selecting `ase/bennywalk.ASE` then Assets renders
the expected green companion-textured triangle. Preview focus remains independent
from zero export checks. The one-second clip is paused at zero; its existing
prepared-appearance warning remains explicit. PID31420 stays open for review.
Receipts and seven payload hashes are in canonical Shared's
`TestOutput/archive-waveform-20260914/SeekableSnapshot*`.

This Milestone 3 component is implemented and integrated, with scoped acceptance.
The earlier scene-grid destination selection was not completed before that process
closed. Its GUI batch export, private-corpus fidelity, broader replacement/lifetime
interaction, current callable reviews and platform/release gates remain open.

# Media exports and loose-image thumbnail caching

Audio and Textures now use Shared's `RecoverableOperation`, typed export presenter
and `RecoverableExportStatus`. Expected input or publication failures retain their
original error and captured source path while later items continue. Container
diagnostics include the original name and byte offset. Cancellation and unexpected
failures stop the job; completed outputs remain. Live language changes reuse the
retained terminal result rather than repeating writes.

Each GUI export retains its source snapshot through the destination picker and
job retirement. Source replacement while the picker is open rejects admission.
The established admitted-job policy remains: Audio catalog reload cancels its job;
Textures jobs use their independent decoder cache and may finish after navigation.
Input readers retire after the shared job drains.

This deliberately changes GUI failure reporting and Audio batch continuation.
CLI filenames, bytes, collision ordering and failure/exit conventions stay intact.
`TextureExportRequest.SkipExpectedFailures` defaults to the legacy behavior; GUI
requests disable it so the shared recovery adapter can retain the original error.
Prepared pixels and ordinary decoding use the same PNG writer as before.

`LooseImageThumbnailProducer` connects the existing Textures worker to the
application-owned `ApplicationThumbnailCache`, sharing its 512 MiB disk budget
and Clear thumbnail cache action with other artwork. It hashes and decodes the
same owned file snapshot. Keys include source/occurrence fields, recipe and device
size; same-size, timestamp-preserving file edits cannot reuse stale artwork.
There are no external companions in the current loose-image decoding recipe.

Encoded snapshots are capped at 16 MiB and persistent thumbnail edges at 2048
pixels. Larger inputs keep the existing streamed decoder and fitting path.
The existing decoder still controls decoded-image allocation; the encoded limit
is not a new decoded-pixel memory bound. Cache failures preserve previews, and
cancellation is checked between reads, cache access, decoding, fitting and storage.
Small images retain integer scaling; larger images retain alpha-weighted fitting.
Cache hits still read current source bytes, but avoid decoding and resizing.

Runtime `78731c1`, exact Shared `4dd6281`, passes portable Release (26 warnings,
zero errors) and **92/92** focused cases, including existing Audio/Canvas CLI tests,
10 recoverable-export cases and 18 loose-thumbnail cases. Coverage includes exact
WAV bytes and PNG pixels, success/failure/success ordering, previous destinations,
reader disposal, cancellation, reopened cache hits, content changes and unavailable
storage. `b1ffa95` moves a test fixture's path guard before creation to repair the
one new analyzer warning.

At `d449bf8`, exact Shared `4dd6281`, cleanup verification now passes:
`MediaRecoveryLooseCacheAwtBuild02` has 25 baseline warnings and zero errors;
`MediaRecoveryLooseCacheAwtTests02` passes **18/18** affected cases with no skips.
`MediaRecoveryLooseCacheWindowsBuild02` passes Windows GUI Release with 13 baseline
warnings and zero errors. The earlier **92/92** result remains the broader
historical test record; the later 18-case run verifies the cleanup's affected set.

The initial `MediaRecoveryLooseCacheWindowsBuild01` at `b1ffa95` timed out before
compilation at the default 4 GiB admission gate (3.59 GiB free afterward). Its
receipt remains historical; WindowsBuild02 supplies current build evidence at
`d449bf8 / 4dd6281`. Interactive failure-status/cache checks and release acceptance
remain open. Receipts are in canonical Shared
`TestOutput/archive-waveform-20260914/<RunName>/` using the run names above.

## Window codec registration

At `f82da2f`, the window composes one immutable `DecodedMediaProviderChain` and
injects it through the existing `WindowWorkflowContext`. Audio, Scripts dialogue,
Archive media and archive posters borrow that same registration. The three local
FFmpeg-only chains are removed. AWE can register game decoders through the
`MainWindow(IEnumerable<IMediaDecoderProvider>)` constructor without changing
individual panes or Shared's playback controls.

Windows native admission still runs first. Only unsupported native codecs enter
the optional Shared FFmpeg provider, followed by application providers in their
registered order. Registration neither launches FFmpeg nor discovers codecs.
Providers support concurrent opens and return independently owned decoders; the
chain adds no session or disposal owner. Asynchronous preparation captures the
borrowed registration before acquiring/transferring files and source leases.

Windows GUI Release passes at `f82da2f` / Shared `2acb03a`, with 13 unchanged
warnings and zero errors. Receipt: canonical Shared
`TestOutput/archive-waveform-20260914/CodecRegistrationWindowsBuild01/result.json`.
The default 4 GiB admission, isolated compilation, one node and locked restore
were retained. This is application wiring: no new codec, portable/CLI change,
interactive playback check or complete migration is claimed.

## Track continuity during codec fallback

AWE `137f737` pins canonical Shared `9adba9c`. When an already opened Windows
source reports a missing codec, the existing native session captures its selected
track occurrences before retiring the player. The decoded replacement must map
complete per-kind catalogs uniquely using known codec aliases, original geometry
and language. Per-kind Windows indices, FFmpeg absolute stream indices, labels
and unrelated native IDs never substitute for correspondence. Disabled audio or
video remains disabled. Ambiguous, incomplete or unsupported correspondence
reports failure instead of choosing the decoder's default soundtrack.

The last complete choice survives native failure clearing the observed catalog.
The replacement aligns selected tracks at the original timeline origin before
creating its native bridge; existing recovery restores position and intent only
while the same pane remains active. Its waveform comes from the restored selected
track's independent decoded cursor. Original FFmpeg container IDs and language
are retained as metadata, without changing stream IDs or output conventions.

`TrackFallbackAweWindowsBuild02` passes Windows GUI Release at `137f737` /
`9adba9c`, with zero errors and no changed-runtime-file diagnostics (35 existing
application/dependency warnings). The similarly named `WindowsBuild01` built the
previous pin after an abbreviated local-fetch ref failed; it does not verify this
increment. Shared's scoped portable checks pass 79 Core and 129 Media cases at
implementation `5f5bcb3`. Native runtime continuation is being checked separately;
these results alone do not complete playback or application migration acceptance.

### Native continuation and pending Shared candidate

Canonical Shared `443fb32` is a pending candidate; AWE still pins `9adba9c`
(runtime `137f737`). It adds a backend-aware native video-disable guard and
asynchronous player retirement that retains inputs until native close succeeds.
The unsupported native video None action is disabled before changing any track
or retiring its waveform; alternate-video switching and decoded omission remain.
The ineffective borrowed-surface workaround from `9f9d24c` was removed.

Shared Core Release and **81/81** focused cases pass at `443fb32`
(`TrackFallbackCoreBuild02`, `TrackFallbackCoreTests03`). The unqualified filter in
`CoreTests02` selected zero tests and is not evidence. Gallery Release passes
(`TrackFallbackGalleryBuild06`), with no changed-file diagnostics. This does not
supersede the earlier AWE consumer build or verify the pending candidate in AWE.

**Native acceptance remains failed.** `TrackFallbackNative01/02` stopped on
Windows rejecting video deselection before fallback. The corrected probe retains
selected French audio plus alternate video, verifies refusal without mutation,
and keeps the same waveform/position expectations. Runs `03` through `06` reached
the 65-second watchdog. Run `04` records the dispatcher blocked clearing native
`MediaPlayer.Source`; worker cleanup in `05` keeps the dispatcher responsive but
still does not finish. Run `06` stalls reading native playback Position after the
second rapid video-track change, before fallback starts. Progress logs and managed
stacks preserve those distinctions. None counts as successful recovery or GUI
acceptance, and the codec failure injection remains explicitly synthetic.

Resolve the native multitrack stall and rerun the existing assertions before
adopting this Shared candidate. Broader A/V synchronization, game-corpus fidelity,
interactive consumer checks and all remaining migration/release gates stay open.

### Pending native retirement continuation — September 25

AWE runtime `137f737` still pins Shared `9adba9c`. Canonical Shared candidate
`98a23ec` adds request draining before native closure (runtime `f22fb0e`), explicit
Windows H.264 profile admission, and a later custom-source detachment step.
Policy and probe-gate checks pass **68/68** and **5/5** at `6bf4ff5`; Gallery Release
also passes there. Shared `TrackFallbackNative10` passed **56** actual native and
fallback checks at `f22fb0e`, with source ownership and normal window shutdown.

Those scoped successes do not complete adoption: a corrected fault-injection
probe at `6bf4ff5` still times out retiring the audio-only bridge before its next
track replacement. The `98a23ec` closure candidate has not compiled yet because
`TrackFallbackGalleryBuild10` could not enter the unchanged 4 GiB memory gate.
No AWE source, pin, or GUI build is claimed for that candidate. Resume native
closure acceptance, then deliberately adopt and build the application and run
its actual Audio/Archive media probes. Canonical `WORKING-STATE.md` retains exact
receipts, the successful run, and the unresolved failures separately.

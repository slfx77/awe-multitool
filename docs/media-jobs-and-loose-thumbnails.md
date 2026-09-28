# Media exports and loose-image thumbnail caching

Current complete-action ownership, shutdown ordering and focused native export
evidence are recorded in [shared asset export ownership](shared-asset-export-ownership.md).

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

## Deferred waveform preparation

Audio, Scripts dialogue and Files use `WindowsFirstMediaInput` for both playback
and optional analysis. Their eager PCM-header probes and `WithWaveformSource`
overrides are removed. Shared opens an independent cursor for the selected native
or decoded audio track after playback admission, honoring the injected cache
directory and envelope options. Analysis no longer chooses a separate hard-coded
AWE cache location. Game WAVE metadata, final loop bytes, prepared-input ownership
and source-replacement guards remain application-owned.

The obsolete PCM file-factory adapter is removed. Eight golden PCM/loop cases
remain against Shared’s reader; 21 tests of the deleted factory admission/reopen
API are retired. Existing operation tests still cover immutable prepared audio,
dialogue identity, borrowed archive input and independent sample cursors. Native
format coverage requires actual playback checks; these portable tests do not
establish Windows codec coverage.

At AWE `1d941ed` / unchanged Shared `ac42ed0`, locked portable Release passes
with 14 existing warnings, Windows Release with zero warnings, both zero errors.
The focused run passes 130 cases; seven explicit corpus portrait cases were not
run. No changed-file diagnostics were reported. The actual Audio PCM probe passes
17 checks: 64,000 frames, non-silent envelope, cold generation, exact warm reuse
in the injected cache directory, native clock advancement, navigation stop/reset,
source replacement and complete window/input retirement. PID45576 exited zero.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/DeferredPcmPortraitAwe*`.
The historic probe identifier remains `awe-compressed-waveform`; this receipt
explicitly records PCM format tag 1. Scripts/Files native waveform interaction,
other native PCM formats and visual Files portraits remain acceptance gaps.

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

### Historical native continuation — Shared `443fb32`

At this historical checkpoint, Shared `443fb32` was not yet adopted; AWE pinned
`9adba9c` (runtime `137f737`). It added a backend-aware native video-disable guard and
asynchronous player retirement that retains inputs until native close succeeds.
The unsupported native video None action is disabled before changing any track
or retiring its waveform; alternate-video switching and decoded omission remain.
The ineffective borrowed-surface workaround from `9f9d24c` was removed.

Shared Core Release and **81/81** focused cases pass at `443fb32`
(`TrackFallbackCoreBuild02`, `TrackFallbackCoreTests03`). The unqualified filter in
`CoreTests02` selected zero tests and is not evidence. Gallery Release passes
(`TrackFallbackGalleryBuild06`), with no changed-file diagnostics. This does not
supersede the earlier AWE consumer build or verify the pending candidate in AWE.

**Native acceptance failed at this checkpoint.** `TrackFallbackNative01/02` stopped on
Windows rejecting video deselection before fallback. The corrected probe retains
selected French audio plus alternate video, verifies refusal without mutation,
and keeps the same waveform/position expectations. Runs `03` through `06` reached
the 65-second watchdog. Run `04` records the dispatcher blocked clearing native
`MediaPlayer.Source`; worker cleanup in `05` keeps the dispatcher responsive but
still does not finish. Run `06` stalls reading native playback Position after the
second rapid video-track change, before fallback starts. Progress logs and managed
stacks preserve those distinctions. None counts as successful recovery or GUI
acceptance, and the codec failure injection remains explicitly synthetic.

These failures required the subsequent native retirement repair below. Broader
A/V synchronization, game-corpus fidelity and migration/release gates remain open.

### Adopted native retirement repair — September 25

AWE **c27a6ff** adopts exact Shared **c35bceb**, runtime **98a23ec**. The shared
session drains accepted custom sample requests, detaches the drained decoded
source, closes the retired player, and only then releases input/decoder owners.
Windows-first H.264 profile admission and the selected-track fallback retain
source geometry, language identity, paused position and independent waveforms.

Shared Gallery Release passes at `c35bceb` (`TrackFallbackGalleryBuild11`).
`TrackFallbackNative13` and `Native14` each pass the same **56** checks on that
payload, including the corrected replacement-seek gate, rapid audio-only
replacement, pane departure, cancellation and normal window/input retirement.
Selected-track codec failure is deliberately injected; Windows opening and
FFmpeg decoding are real. The small-frame profile case exercises production
admission without changing the fixture. Prior `Native12` timeout and `GalleryBuild10`
admission failure remain historical receipts, not current acceptance results.

The actual application passes Release GUI build `TrackFallbackAweGuiBuild01`
(**35** existing warnings, zero errors), Audio `TrackFallbackAweWaveform01`
(**17** checks) and Archive `TrackFallbackAweArchive01` (**8** checks).
Audio verifies cold/warm waveform caching, native clock progress, navigation
stop/reset and prepared-input release. Archive verifies native/FFmpeg posters,
metadata, no tile autoplay and source/window retirement; it is not an interactive
Archive playback or A/V synchronization measurement. Both application runs exit
normally with no forced termination, against the built `c27a6ff / c35bceb` payload.
All checks retain the default 4 GiB admission gate and existing external fixtures.

Portable policy **68/68** and probe-gate **5/5** results remain scoped to `6bf4ff5`;
the later runtime change was native closure only. Receipts are in canonical Shared
`TestOutput/archive-waveform-20260914/`. These checks complete this adoption slice,
not full media fidelity, private-corpus coverage or application/release readiness.

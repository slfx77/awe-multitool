# Shared PCM loop export

`WaveLoopRenderer` now adapts AWE's game-loop policy to the existing Shared
`WaveExporter`. Shared owns finite PCM splicing, RIFF header writing, size checks,
bounded copying and source-position restoration. AWE no longer has a separate
implementation of those operations.

## Shared boundary

- `PcmWaveFormat` carries the original channels, sample rate, byte rate, block
  alignment and sample width. The adapter preserves the previous unsigned header
  casts; it does not infer or normalize these fields.
- `PcmWaveLoopPlan` accepts the captured data extent, half-open loop frame bounds
  and additional repeat count. `FileByteLength` supplies AWE's existing
  `GetRenderedLength` result without allocating an audio buffer.
- `WaveExporter.RenderLoop` produces the complete byte array for the existing
  `Render` convenience API. AWE first validates the captured payload slice to
  preserve its existing `ArgumentOutOfRangeException` for a truncated span.
- `WaveExporter.WriteLoopAsync` backs AWE's streaming `WriteAsync`, using one
  buffer of at most 64 KiB rather than allocating the repeated audio.

## Retained application behavior

`CanRender` still considers only the first authored loop: PCM, positive block
alignment, nonnegative start, end greater than start, and an inclusive end within
the complete sample-frame count. The adapter converts that inclusive end to an
exclusive bound using `(long)End + 1`. Loop type, additional loops and authored
play counts do not change the established preview policy.

`RepeatsFor` retains its existing duration calculation and default cap of 64.
Output remains the prefix through the first loop's inclusive end followed by the
requested additional copies of that loop. Original sample bytes are preserved;
the unused source tail and authoring chunks are omitted. The minimal PCM RIFF
retains its 44-byte header, unsigned chunk-length limits and optional zero pad.

The caller continues to own both streams. Streaming reads begin relative to the
source's incoming position, which is restored after success, cancellation or
failure. Output is appended at its current position; neither stream is flushed
or disposed. Partial output remains the caller's responsibility. AWE retains its
null-argument and cancellation validation order, and streaming failures continue
to be delivered through the returned task.

## Validation

Shared runtime `ccd30fa`, verified checkpoint `d45e72f`, passes Release with
45 existing warnings and none in changed files. All **22** focused exporter cases
pass, including the unchanged normalized PCM16 cases. The first test run exposed
a test stream's invalid `MemoryStream` inheritance; its retained receipt records
the failure and stopped wait. The corrected sequential fixture uses composition
and exposes early failures. Production code was unchanged by that repair.

AWE runtime `0745764` pins that exact Shared commit. Portable Release passes
with 37 existing warnings and none in changed files. The unchanged
`WaveLoopStreamRendererTests`, `WaveLoopRendererTests` and
`WavePcmFileSourceAdapterTests` pass all **51** selected cases with no skips. The
corpus cases include all 50 looped game sounds. Windows GUI Release passes with
**zero warnings/errors**; six built DLL hashes are retained. All build/test
handles are terminal. The GUI was compiled, not launched for this increment.

Receipts in canonical Shared's `TestOutput/archive-waveform-20260914/`:

| Receipt | Result |
| --- | --- |
| `SharedWaveLoopCoreBuild02` / `SharedWaveLoopCoreTests02` | Shared Release and 22 cases pass at d45e72f. |
| `SharedWaveLoopAweBuild01` / `SharedWaveLoopAweTests01` | Consumer Release and 51 cases pass at 0745764. |
| `SharedWaveLoopAweGui01` | Consumer Windows Release and actual payload hashes at 0745764. |

The first Shared build and test-fixture failure are retained separately as
`SharedWaveLoopCoreBuild01` / `SharedWaveLoopCoreTests01`. Tests were not weakened
to resolve that fixture failure. No application regression tests changed.
Actual loop playback, source replacement and pane/window retirement interaction,
other consumers and release/platform acceptance remain open. Existing historical
Media callable fingerprints do not certify the changed/new source; refreshed
review coverage remains part of Milestone 6. This component does not complete the
application migration or the broader six-milestone program.

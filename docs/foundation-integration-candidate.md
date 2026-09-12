# AWT combined foundation candidate

This isolated application worktree combines the existing browser/cache candidate `504e29e657f552e44b20d23d471aecdac70a4a84` with the native Models implementation from `15bc3145d87a8ac4a3a5d8be46551dc507847a4c`. It is rooted in the browser/cache candidate, and uses Shared integration commit `3566d8857a0809bc6e34c937dd502a365b4fa8da`.

Status: source integration prepared; **no application restore, build, test, native run, or adoption into the original application workspace has been performed for this combined tree**. Exact dependency lock updates require a successful coordinated restore. Earlier candidate validation and portable runner receipts remain evidence only for their recorded source and binaries; they do not establish the combined application's readiness.

## Reconciliation

Only the Shared gitlink and the Models/Textures cleanup block conflicted when applying the native candidate. The gitlink now selects the combined Shared implementation. The window retains the shared application thumbnail-cache owner and the existing texture list/thumbnail selector, selection, labels, filters, localization, and cache producer.

Window shutdown uses Shared `WindowLifetime`. It awaits Models disposal, including tracked conversion tasks and native source retirement. Models reports native retirement separately from conversion or browser failures, and the window releases graphics only after native retirement succeeds. It also awaits Textures disposal, which preserves the browser candidate's cancellation and preference-write drain. Both precede workspace and display-service teardown. Existing thumbnail worker cancellation behavior is preserved; this merge does not newly claim that its synchronous worker-disposal path awaits every outstanding decode.

Native startup now occurs in guarded Loaded initialization after window lifetime registration. An unavailable or existing report path and partial presenter setup close through the same ordered cleanup; Models drains the native control even when presenter construction never completed. Texture scans reject disposed or canceled requests before work and reject disposed or replaced requests before publishing their results, including while accepted view-preference writes are draining.

The integrated Shared `WindowLifetime` now accepts a close-admission callback. This application permits final window destruction only after Models reports successful native retirement and the graphics owner has been released. Failed native retirement leaves the window mounted through `IsCloseDeferred`; settings or diagnostic-write failures alone do not block closure. The new ownership check is wired, but successful native retirement, failure-injection behavior and application readiness still require application execution.

The native Models route remains opt-in through `--viewer-parity`. Ordinary launches, rich or unsupported scene fallbacks, and existing capture commands/assets remain unchanged. The route's reported Shared identity is updated to the combined pin. The solution and Windows-only project references include the shared Direct3D12 project; portable processing remains independent of the GUI backend.

The Audio pane now opts into the shared native waveform and removes its fixed 72-pixel player height. Its existing `NativeMediaSession` remains the playback owner. A small application adapter reads `WaveFile` metadata from the exact final bytes supplied to `PreparedMediaInput.FromWaveAsync`, including already expanded loops. It admits tightly packed PCM and IEEE float layouts to the shared `PcmStreamAudioSource`; compressed, extensible, ambiguous and unadmitted ranges remain playable through the existing native path without a waveform factory. Each waveform decoder owns an independent read-only `MemoryStream` restricted to the admitted data body, retaining the same immutable managed bytes without another whole-payload copy. Existing whole-WAVE extraction and loop preparation are unchanged and remain separate streaming work.

The recorded Shared pin includes the PCM and native-waveform APIs used by this audio wiring. Twenty-one portable adapter cases are authored, covering independent source cursors, final loop output, format admission, range boundaries, cancellation and allocation bounds. None have executed for this application tree; running the coordinated checks remains a prerequisite.

A real shared-cache concurrent-writer process run against the earlier `2715d86` integration failed with access denied and is being investigated. This application receipt does not treat cache concurrency as accepted; earlier synthetic or partial passes do not close that validation gap.

## Evidence boundaries

The existing files below are preserved byte-for-byte in their Git representation and remain historical receipts for their named candidate commits:

- `browser-modes-candidate.json` and `browser-modes-candidate.md`: browser/cache candidate `504e29e`.
- `omt-thumbnail-cache-candidate.json` and `omt-thumbnail-cache-adoption.md`: original thumbnail adoption `803942d`.
- `native-models-parity-candidate.json` and `native-models-parity-candidate.md`: native candidate `15bc314`.

Their recorded MainWindow/resource hashes or Shared pins must not be interpreted as the current integration state. `foundation-integration-candidate.json` records the current union of component source files and the combined pin separately. It also identifies prior receipt commits and conflict resolutions without rewriting the earlier evidence.

Next, perform the coordinated application restore and lock update, full portable suite, clean Windows build/publish, and actual native/browser interaction checks. In particular, test closing with both texture work and native preparation active; source replacement during decode/preparation; pane/settings return and camera retention; live localization; list/thumbnail selection and tooltips; and the native fixture's acknowledged frames, geometric inspection and final source/graphics release. The native readback, rendered comparison, richer materials/animation, and all wider program acceptance gaps remain outstanding as documented in the existing migration plan.

The current Shared pin includes independent waveform path geometry after its first native pane run failed. That source correction and this application pin still require compilation and native interaction checks; the earlier failed run is not accepted by updating the pin.

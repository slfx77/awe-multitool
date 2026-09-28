# Shared sixteen-bit PNG textures

AWE runtime `21a5200` pins Shared `efb7de1`. Admitted model textures retain
sixteen-bit PNG channel precision through the existing shared native preparation
and renderer. AWE adds no separate decoder, shader or resource owner. Windows
supplies RGB16, grayscale-alpha16 and RGBA16; the already pinned ImageSharp codec
recovers exact grayscale16 words. No new dependency is introduced.

Shared converts samples to linear float32, separating color and data interpretations
and preserving straight alpha. Authored mip levels remain; generated levels retain
the existing filtering policy. Float textures and temporary decoding storage use
bounded preparation, adapter capability admission and existing cancellation/drain
ownership. Ordinary eight-bit inputs retain their existing path. Original encoded
PNG bytes remain unchanged; this avoids eight-bit quantization without claiming
engine-wide losslessness. See the [Shared implementation and limits](../shared/Multitool.Shared/docs/native-png16-textures.md).

The authored-mip DDS exporter still refuses greater-than-eight-bit samples.
Animated PNG, ancillary color interpretation and other renderer/export limitations
are unchanged. This adoption does not complete AWE migration or browser retirement.

At `21a5200 / efb7de1`, current consumer evidence is:

- `Png16AweBuild02`: portable Release passes with 40 existing warnings.
- `Png16AweTests02`: all 18 affected cases pass, no skips.
- `Png16AweGuiBuild01`: Windows Release passes with zero warnings/errors.
- `Png16AweNativeCapture02`: native CLI output shows the textured triangle using
  explicit camera `(0, 0, 3)`, yaw/pitch zero and field of view 50 degrees.
- `Png16AweGui01`: the actual 1486×933 normal-size window displays the triangle
  with the Back view, without resizing or maximizing. Clicking returns an exact
  rasterized hit: generation 1, scene 0, node 0, occurrence 0, primitive 0,
  triangle 0. Export remains unchecked.

Shared's corresponding checks pass 57 Media cases, 38 preparation checks and
60 assertions across eight GPU captures, with zero graphics leases at retirement.
Consumer receipts are in canonical Shared
`TestOutput/archive-waveform-20260914/<RunName>/`.

`Png16AweNativeCapture01` exited zero with a blank image: the single-sided +Z
triangle faced away from the default -Z camera. Capture02 establishes the explicit
camera result. Initial desktop capture was black, and a monitor-capture attempt
returned `0x80070057`; refreshing the target/state recovered normal-size UI
without resizing. The cause remains unresolved, not a confirmed startup code bug.
A menu UIA target above the client was rejected; a bounded flyout screenshot then
allowed Back selection. PID18280 closed normally; a later process check confirms
it is absent after asynchronous retirement.
These observations do not establish wider private-game fidelity or release readiness.

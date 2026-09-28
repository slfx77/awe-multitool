# Shared sixteen-bit PNG textures

AWE runtime `f918746` pins Shared `09c87a2`. Admitted model textures retain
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

The shared authored-mip DDS exporter/importer now retains sixteen-bit channels
through DX10 RGBA16 UNORM storage. Mixed-depth chains promote eight-bit values
exactly; partial levels, transparent RGB and original PNG fallbacks survive.
The registered ModelWriter also converts direct DDS16 level zero to exact PNG16;
its PNG-only profile reports omitted lower levels. Higher-precision images remain
ineligible for RGBA8 material rewriting.
Animated PNG, ancillary color interpretation and other renderer/export limitations
are unchanged. This adoption does not complete AWE migration or browser retirement.

At `f918746 / 09c87a2`, all thirteen focused conversion/job/CLI cases pass. A real
ASE/DDS16 source exercises the registered GUI job and CLI, preserves exact output
channel values and source bytes, and retains JSON fields, failure exits and input
ownership. Unsupported float DDS produces no output. The initial run corrected
a new test's confusion between item `Unsupported` and feature-fidelity `Degraded`;
production reporting is unchanged. Locked portable Release passes with fourteen
existing test warnings; the first build also rebuilt SharpGLTF and reported forty.
Windows Release passes with zero warnings/errors. Receipts: `Dds16WriterAweBuild01/02`,
`Dds16WriterAweTests01/02`, `Dds16WriterAweGuiBuild01`. No new GUI/GPU run.

At `f15784a / 603b72a`, locked portable Release passes with 40 existing warnings,
and Windows Release passes with zero warnings/errors. All 22 focused Models and
thumbnail preparation, source-replacement/original-export and PNG/compressed-DDS
compatibility cases pass, no skips. The independent RGBA16 fixture checks exact
channel words, transparent RGB, a partial authored chain and the actual bound
material. Float/typeless layouts and a truncated tail remain explicit failures.
Receipts: `Rgba16DdsAweBuild01`, `Rgba16DdsAweTests01`,
`Rgba16DdsAweGuiBuild01`. No new GUI/GPU check is claimed; the prior rendering
evidence below retains its exact source.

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

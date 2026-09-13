# Audio duration availability metadata

This source candidate supports the existing shared audio-browser work. It adds
`AudioInfo.DisplayDuration`, a nullable `TimeSpan` populated during the existing
catalog parse. `WaveFile.DisplayDuration` is computed during that same RIFF pass.
Both properties have `JsonIgnore`; existing positional metadata, signed
`FactSampleCount`, `Duration`, `FrameCount`, CLI output and export bytes retain
their existing implementations. The new properties do not cause a file read or
sample decode when a tile caption or tooltip accesses them.

The display policy is deliberately distinct from the legacy duration fallback:

- PCM and IEEE float require a positive sample rate, consistent complete-frame
  alignment and declared byte rate. Their data length yields the frame count.
  An optional fact count must agree. Valid empty data is a known zero duration.
- Other recognized format tags require a usable unsigned fact frame count and
  positive sample rate/channel count. The count is interpreted once per channel.
  Zero frames require empty data; positive frames require nonempty data.
  A compressed byte-rate estimate without fact remains unknown for display.
- Missing, short, duplicate or observed truncated timing declarations, duplicate
  fmt/data chunks, timing chunks or their alignment padding outside the declared
  RIFF parent, invalid RIFF extents, invalid rates/alignment and contradictory
  fixed-frame counts yield null. The reader's established malformed-input
  behavior otherwise remains unchanged. This is not complete RIFF validation or
  compressed-sample validation, and a known declared duration does not establish
  decoder support.

Microsoft documents sample frequency per channel, frame alignment for PCM/float,
and average byte rate as a buffering quantity in
[WAVEFORMATEX](https://learn.microsoft.com/en-us/windows/win32/api/mmreg/ns-mmreg-waveformatex).
The existing legacy byte-rate fallback remains untouched. SDL's maintained
[fact-chunk documentation](https://wiki.libsdl.org/SDL2/SDL_HINT_WAVE_FACT_CHUNK)
describes sample-frame counts for compressed WAVE and compatibility handling for
zero or invalid counts. The conservative display admission above is this
application's policy; it does not change either library's decoding behavior.
Microsoft's [RIFF layout documentation](https://learn.microsoft.com/en-us/windows/win32/xaudio2/resource-interchange-file-format--riff-)
places subchunks and their word-alignment padding inside the parent RIFF data.
The display-only extent check covers fmt, data and fact even when the legacy
parser continues to read a supplied span beyond that declared parent boundary.

The supplemental fact count retains all UInt32 values even when the existing
signed `FactSampleCount` is negative after conversion. Frame-to-tick conversion
uses integer arithmetic: `UInt32.MaxValue * 10,000,000` fits within Int64, and
division uses an already validated positive rate. Thus there is no floating-point
NaN/infinity path or TimeSpan overflow. Sub-tick times truncate to a representable
tick; this affects only the new display property.

The 41 focused synthetic cases are authored and **unrun**. They cover fixed PCM
and float, known empty audio, recognized compressed tags with/without fact,
unsigned counts above Int32.MaxValue, contradictory counts, invalid metadata,
truncated/duplicate chunks, fmt/fact wholly or partly outside the RIFF parent,
excluded timing padding, existing legacy values and direct/nested JSON shape.
Catalog checks operate on supplied bytes and nonexistent source names; they do
not decode media or use a private corpus. Compressed fixtures contain synthetic
data and test declared metadata, not audio fidelity.

Source review hashes and callable costs are recorded in
`docs/complexity/audio-duration-metadata-v1.json`. Legacy duration/frame-count and
CLI/export/loop/decoder bodies are separately compared with base `12b4e87`.
The new metadata path adds constant storage and work per visited timing chunk;
the existing scan, payload reads, carving and parser allocations remain dependent
on source size. Their current whole-file buffering is not addressed here.

Builds, analyzer checks, these executable cases, affected existing audio suites,
private-corpus coverage and actual GUI captions remain pending. No Shared pin,
application UI, serialized output convention, decoder, recovery selection rule
or licensing term is changed by this increment. These additions remain under
AWT's existing repository license; no upstream implementation was copied.

# OMT sound (`Wave`)

**Status:** Solved. All 875 Jimmy container sounds parse and declare their own length exactly; the
same product path also routes all 4,298 standalone RIFF files in the later games.

## Summary

A `Wave` chunk is a complete RIFF WAVE file stored verbatim — no OMT wrapper, no framing, no
transformation. Extraction is a slice: `[offset, offset+size)` written out as `.wav`.

That makes the container side trivial, and it is why the format went unexamined for so long. The
interest is in what the payloads carry *besides* audio: this game's sounds were delivered with their
authoring metadata intact, including the loop points the music depends on.

**RIFF is little-endian**, unlike every other structure in this game. The surrounding container is
big-endian; a reader that reaches for the usual big-endian helpers here will get nonsense.

## Corpus census

875 sounds across 42 of the 100 containers, 63.6 minutes in total.

| | |
|---|---:|
| PCM (`wFormatTag` 1) | 874 |
| MPEG Layer-3 (`wFormatTag` 0x0055) | 1 |
| 8-bit | 546 |
| 16-bit | 328 |
| mono | 843 |
| stereo | 32 |

Sample rates: 11025 Hz (862), 8000 Hz (5), 44100 Hz (5), 22050 Hz (3).

The single MP3 is `bird1` in `soundeffects.omt`. It is the only payload with a `fact` chunk, which is
what supplies its frame count — a compressed stream cannot be timed from the byte rate.

Naming follows content: `soundeffects.omt` (251) and `loadsfx.omt` (103) hold effects, `music*.omt`
the score, and nine `voice*.omt` containers the dialogue, split by level.

## Standalone RIFF routing

The post-container installs ship complete RIFF files directly: 2,205 `.sbv` plus a root
`music.wav` in the Movie, 1,844 `.sbv` plus a root `music.wav` in Lights, Camera, Pants!, and 247
`.wav` in Nighty Nightmare. That is **4,298 standalone sounds** beyond the OMT corpus.

Their extensions are only candidate filters. `AudioFileIndex` enumerates `.omt`, `.sbv`, and `.wav`
case-insensitively, then `AudioCatalog` identifies RIFF and OMT from their bytes. The GUI exposes the
standalone set as a `Loose files` source with the same inspect, play, and export actions as a
container. The CLI accepts one loose file or a whole install tree.

Bulk output is rooted at `loose/` and preserves the source-relative directory tree while normalizing
the final extension to `.wav`. The relative path is part of the sound's identity: flattening by
basename would overwrite repeated scene dialogue. If two source extensions map to the same output
path, the later file retains its source extension as a suffix rather than replacing the first.
Container output is likewise collision-safe. The `loose/` directory is reserved, and OMT files with
the same stem receive `-omt` and then numeric suffixes instead of sharing a directory.

## Chunk layouts

| Layout | Count |
|---|---:|
| `fmt`+`data` | 595 |
| `fmt`+`data`+`LIST` | 220 |
| `fmt`+`data`+`smpl`+`LIST` | 42 |
| `fmt`+`data`+`LIST`+`cue`+`LIST` | 9 |
| `fmt`+`data`+`smpl` | 8 |
| `fmt`+`fact`+`data`+`LIST`+`DISP` | 1 |

A reader must walk the chunk list rather than assuming `data` follows `fmt` — in 280 of 875 files it
does not come last, and in one it does not come second.

## `smpl` — loop points

50 sounds carry a sampler chunk, and **all 50 declare a real loop**. Every one has `playCount` 0,
meaning loop forever; these are the background music beds.

Loop bounds are in **sample frames**, not bytes and not milliseconds. `bg arcade` in `musicmidway.omt`
loops frames 768–180,992, so it repeats from 0.07 s to 16.42 s of a 16.49 s file: the first 768 frames
are a lead-in played once, and the tail is trimmed to land on the beat.

A player that ignores these will restart each track from zero and audibly re-trigger the lead-in.

```
u32  manufacturer, product, samplePeriod, unityNote, pitchFraction
u32  smpteFormat, smpteOffset, loopCount, samplerDataSize      // 36 bytes so far
repeat loopCount:
    u32  identifier, type, start, end, fraction, playCount     // 24 bytes each
```

`unityNote` is 60 (middle C) and `samplePeriod` 90702 ns throughout, both defaults from the authoring
tool rather than meaningful values.

## `cue ` and `adtl` — markers

9 sounds carry cue points, paired with an `adtl` list holding each marker's label. The cue's sample
offset is the **sixth** field of the 24-byte record, not the second; the second is a play-order
position that only means anything for segmented streams.

## `LIST`/`INFO` — authoring credits

272 sounds carry an INFO list:

| Tag | Meaning | Example |
|---|---|---|
| `ICRD` | creation date | `2001-07-18` |
| `IENG` | engineer | `James Wheeler` |
| `ISFT` | authoring tool | `Sound Forge 4.5` |
| `ISBJ` | subject | (once) |

**`IENG` names six different people, not one.** James Wheeler cut 243 of them, Joe Abbati 21, Mark 3,
Will Pirkle 2, and two carry defaults that were never filled in — `User` and
`MUELAB VIDEO MACHINE 2`. Those last two are the tell that some assets came in from outside rather
than being cut for this game.

`ISFT` is Sound Forge 4.5 on 268, and `Sound Forge 4.0;Sound Forge 4.5` on 3 — files opened in the
older version and re-saved in the newer one.

Dates run **1996-05-01 to 2001-09-28** against a 2001-10-01 disc. The bulk sit in 2001, but the
earliest predates the project by five years, which together with the two default engineer strings
marks the licensed library material apart from what was recorded for the game.

The lone `DISP` chunk, on the MP3 `bird1`, holds the string `Eastern Whip-poor-will` — a sound-library
citation for a licensed effect.

## Honouring the loop points

A player must **not** watch the position and seek back on passing the loop end. Setting a media
session's position flushes and re-primes the decoder, so the seam is a gap of tens of milliseconds
plus a seek that is not sample-accurate — and no timer interval fixes it. On `bg arcade` the lead-in
is 768 frames, 70 ms, so the seek error is comparable to the whole lead-in.

Splice the bytes instead: emit `[0, loopEnd] + N × [loopStart, loopEnd]` as one plain RIFF and play
that. Nothing ever seeks, so the loop is sample-exact. This is always available, because **all 50
sounds carrying a loop are PCM** and no loop ends past its audio. `Core/Formats/Audio/WaveLoopRenderer.cs`
does this; the rendered copy drops `smpl`, whose frame numbers addressed the original.

## Open questions

- Whether the game reads `smpl` at runtime or carries its own loop table; the engine side has not been
  traced. The loop bounds are musically correct, so something uses them.
- `ISBJ` appears exactly once; its value has not been recorded here.
- Which sounds the two default `IENG` strings and the 1996 date belong to, and whether they identify a
  specific commercial library.
- Whether any `Wave` chunk is referenced by more than one `SoundIndex`, which would change how a
  browser should present duplicates.

## Evidence trail

- Census taken directly from the 100 shipped containers: every `Wave` chunk parsed, its declared RIFF
  length compared against its chunk size (875 of 875 agree exactly), and its optional chunks tallied.
- Loop bounds validated against frame counts — no loop in the corpus ends past the end of its audio.
- Pinned by `WaveCorpusTests`, which asserts the format census, the length invariant, and the loop
  bounds; a regression surfaces as a count mismatch rather than a silent misparse.
  `WaveLoopRendererTests` additionally asserts that all 50 loops splice, and that the frames after a
  join are byte-identical to the frames at the loop start.
- Corrected on 2026-08-19: the INFO section previously claimed a single engineer across all 271
  credited sounds, and a 2001-04-27..2001-08-15 date range. Both were wrong — six engineers appear,
  and the dates reach back to 1996. The error surfaced by reading a credit in the GUI that did not
  match what the documentation said, which is an argument for surfacing metadata rather than only
  summarising it.

# Recovering deleted assets from OMT free space

**Status:** Working. 651 payloads found in the retail corpus's free space, none overlapping a live
chunk; 53 of them are content that exists nowhere else in their container.

## Summary

An OMT container is edited in place. When the authoring tool deletes a chunk, or rewrites one at a
different length, it releases the old byte range and records it in the trailing free-block list — but
it never clears the bytes. The superseded payload stays in the shipped file until something else
happens to be written over it.

Across this game's 100 containers that leaves **6,969,701 unreferenced bytes**, and a third of that is
still-intact game content: art and audio that was cut or replaced during development and then shipped
on the disc by accident.

This is a property of the container format, not of this game. Any `0MF2` file edited more than once
is likely to carry the same residue.

## Where the orphaned bytes are

Two sources, which overlap heavily but neither contains the other:

- **The free-block list.** 69 of 100 containers carry one; 978 blocks in total. This is the
  container's own record of what it released.
- **Unreferenced gaps.** Byte ranges covered by neither the 8-byte file header, nor any live chunk,
  nor the directory itself. A container can hold released bytes its free list never recorded.

A carver must take the union. Computing gaps alone misses blocks the writer recorded but later
re-covered; reading the free list alone misses everything the writer forgot.

## Recovering a payload

Scan each unreferenced range for the payload magics — `RIFF`, `OmCv`/`OmMC`, `3DSP` — and then **run
the real decoder** on each candidate. Signature matching is not enough on its own, and validation is
what makes the difference between a recovered asset and a coincidence.

Two details matter:

- **Scan every offset in the range, not just its start.** A later write can reclaim the front of a
  freed block and leave its tail intact, so a recoverable payload often begins partway in.
- **Take the length from the payload, not the range.** RIFF declares its own size; `OmCv` gives
  `headerLength + bufferSize`; `3DSP` reports bytes consumed once parsed. The containing free block is
  frequently larger or smaller than the asset inside it.

## Most of what you find is not a discovery

651 payloads decode cleanly out of free space. Only **53** are content that exists nowhere else in
their container. The gap between those two numbers is the whole difficulty of this technique, and a
carver that reports the first number is lying about the second.

| | Count |
|---|---:|
| Payloads decoded from free space | 651 |
| — byte-identical to a live chunk in the same file | 590 |
| — decode perfectly but contain only silence | 8 |
| **Unique content recovered** | **53** |

The 590 duplicates come from relocation, not deletion. Rewriting a chunk often writes the new copy
elsewhere and frees the original range; if the content did not change, the freed copy matches the live
one exactly. It is a stale copy, not a cut asset.

The 8 silent ones are empty buffers the editor left behind — often a dozen consecutive 992-byte files
with identical headers. Structurally perfect, entirely without signal.

**Both must be detected by content, not by heuristic.** Duplicates are found by hashing every live
chunk whose length matches a candidate and comparing; silence by testing whether the audio body is a
single repeated byte value (0x00 at 16-bit, 0x80 at 8-bit).

Neither is discarded outright — a silent buffer where a sound was expected is itself a finding, and a
duplicate dates a relocation. The `carve` verb reports unique content by default and counts the rest;
`--all` shows everything.

### What is genuinely recoverable

| Kind | Unique |
|---|---:|
| Meshes (`3DSP`) | 29 |
| Canvases (`OmCv`) | 18 |
| Sounds (`RIFF`) | 6 |
| **Total** | **53** |

424,108 of the 6,969,701 unreferenced bytes are unique content — 6.1%. The rest is duplicated or
headerless payload tails that cannot be identified.

The recovered audio is 6 clips: three effects in `soundeffects.omt` and one line each from
`voicepowerplant`, `voiceretroland` and `voiceship`, together about 12 seconds.

**Uniqueness here is per container.** A payload absent from its own file's directory but present in
another container still counts as unique — the `voiceship` clip is one such case. Whether a find is
new to the *game* is a different and more expensive question, and is not what this tool answers.

## Verification

The load-bearing check is that **no find overlaps a live chunk**. If the range arithmetic were wrong,
the carver would cheerfully re-report live data as a recovery and every count above would be
meaningless. All 651 finds were tested against every live chunk in their container: zero overlaps.

The duplicate flag is verified in both directions — every find flagged as a duplicate must match a live
chunk byte for byte, and every find not so flagged must match none. A one-directional check would let
the headline number drift back up without anything failing.

Each find is also re-decoded from the exact bytes reported, using the same reader that handles a live
chunk.

## Open questions

- The unidentified bulk of the orphaned bytes. Some is certainly headerless payload tails; whether any
  is a format not yet recognised is unknown.
- Whether any recovered asset is *referenced* by a `.gam` entity pointing at a chunk id no longer in
  the directory — which would date the deletion relative to the level data.
- `3DSP` finds are validated structurally but have not been rendered; some may be degenerate.
- Cross-container uniqueness, which would separate content cut from the game from content merely moved
  between files.

## Evidence trail

- Free-block lists and gap coverage computed directly from the 100 shipped containers.
- Recovery run on 2026-08-18: 651 payloads, 0 live-chunk overlaps, all re-decoded from their reported
  extents; 590 duplicates and 8 silent buffers identified by content comparison, leaving 53 unique.
- An initial run reported 548 "recovered assets" before duplicate detection existed. That number was
  wrong by an order of magnitude, and it looked entirely plausible — which is the argument for
  verifying finds against live content rather than trusting a successful decode.
- Pinned by `OmtCarverTests`: the free-block census, the no-overlap invariant, two-directional
  duplicate checking, and that every find re-decodes.

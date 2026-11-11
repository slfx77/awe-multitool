# AWE common-workflow handoff — October 23, 2026

## November 11 Windows publication

Runtime source `b9f0a218781463979e1ac7a57e16744856a1034b` and exact Shared
`1733868e9acce5af76b8e813e53f2ebd9c292db7` pass a fresh locked Full Windows
publish with SDK 10.0.401: 19,185 warnings, zero errors, 5m47.64s. Eight owned
assembly/PDB pairs match their source. This establishes the production graph's
current diagnostic baseline, not warning remediation or GUI/Linux acceptance.

The first output bundled the native image DLL. The project now excludes
`Magick.Native-*` from the existing single-file bundle so a recipient can replace
that library beside the executable. Packaging-only re-publication reused the
qualified Full assemblies with `NoBuild=true`: six dependency warnings, zero
errors, 10.94s. All eight assembly/PDB hashes stayed unchanged; 92 external
license/notice files match their build inputs. The corrected executable is
105,059,122 bytes, SHA-256
`8171398ea401a1afa176ce2d442f376bba47b9f516e5aa2c8efe567fd23a9808`.

Published `--no-gui --help` and `canvas --frame 0` pass. The retained 6,939-byte
ImageMagick rose fixture produces PNG SHA-256
`88c98cb853924211aa045a503152e3e3bd9c27dafbff29671a9d20706b6484bc`.
One already-built modified receiver was then substituted only in this generated
publication: its initializer marker was observed and its PNG matched exactly.
The original stock DLL was restored and its hash checked. No native rebuild,
package-cache mutation or GUI interaction occurred.

Records are in `TestOutput/resume-canonical-pin-20261111/windows-delivery`,
including publish logs, source/PDB results, `published-files.json` and
`published-receiver-result.json`. Output is
`C:/dev/Multitool/_local-delivery-20261111/AweMultitool/win-x64`.
The matching source-material attachment and movable layout still require their
separate qualification; broader application, licensing and release gates remain.

## Historical common-workflow checkpoint

Canonical AWE main `d96115d8913dad0ffe0d8d4cab68cd2a8cac1db1` consumes exact
recorded and working Shared `a8c1b056685f29e8dfcc7379baa23f87bd3bae6d`.
Applicable common controls, ownership and portable operations are adopted across
all nine routes below. This completes the common implementation pass; it does
not establish consolidated application acceptance or release readiness. The
existing six milestones, original requirement identifiers and TB1–TB6 remain.

## Route dispositions

| Route | Implemented/adopted; retained application adapters | Remaining scope |
| --- | --- | --- |
| Files / Explore | Shared browser, Contents, images/media, native models, checks and export jobs; exact nested OMT shape selection and archive occurrence adapters. | Selector, replacement and checked-export interaction; broader model fidelity. |
| Models | Shared native viewer, inspection, camera/animation controls, thumbnails and GUI/CLI model jobs; game readers and compatibility paths retained. | Advanced animation/export fidelity, verified portraits, cache and restored-camera acceptance. |
| Levels | Shared native scene, plan map, inspector and `LevelExportOperation`; world/layer/story interpretation remains AWE-owned. | Broader game rendering and composed-export parity; picker, replacement and shutdown acceptance. |
| Scenes / Gen4 | Shared map/layer presentation, catalog tables, details and export jobs; coordinates, chapters and collision remain adapters. | Keyboard/copy/resize, large-catalog lifecycle, DPI and game-specific visual acceptance. |
| Textures | Shared gallery, checks, image/mip/frame/palette controls, scheduling and GUI/CLI `TextureExportOperation`. | Replacement, failed adoption, pending decode/shutdown and broader image/theme acceptance. |
| Audio | Shared native transport/waveform, gallery/artwork, bounded preparation and GUI/CLI `AudioExportOperation`; existing reload-cancels-export policy retained. | Broader formats/artwork/loops, multichannel waveform and backend acceptance. |
| Scripts | Shared tables, Contents, details and native dialogue playback; portable script/TSV/voice operations and explicit grammar/voice adapters. | Contents, picker/replacement/shutdown acceptance; additional verified voice bindings. |
| Recovery | Independent inputs, shared results/gallery/previews and export ownership; portable carving and source adapters retained. | Recovered previews, cancellation and forced cleanup/retry acceptance. |
| Game setup | Independent pane, shared workflow/results/progress/cancellation and portable `GameSetupOperation` through GUI/CLI adapters. | Picker/action/cancellation, source independence and shutdown acceptance. |

No missing generic common extraction was identified in the current route review.
Compatibility viewers and capture paths remain until their replacements qualify.
Advanced fidelity and deferred acceptance continue independently of NMT migration.

## Repairs and qualified evidence

The former compatibility pin was `961d172d91d25cc6adff7758d39ae64e3f98d3d6`.
All sixteen runtime files changed by its eleven unique commits have identical
Git blobs at the canonical checkpoint. Gallery/Copy, range cancellation, source
retirement and export cleanup behavior is preserved. Centered waveform seeking,
native help/statistics, inspection, source-geometry bindings and bounded texture
preparation are adopted. Optional distance filtering is not enabled automatically;
package versions and lock contents are unchanged.

Nine scalar JSON additions in five export-preparation files now create explicit
nodes, removing reflection-disabled exceptions without changing indices, clocks
or ordering. The frozen GLB oracle uses its capture-era fingerprint only for empty
`NativeStates`; nonempty declarations are refused. All 67 source and 67 deployed
reference files retain their hashes; no expected GLB was generated or renamed.

Full runtime / Tests / Windows builds pass with 11 / 23 / 42 warnings, zero errors
and no repaired-hunk findings; dependency diagnostic debt remains. All **287 scoped
case executions** pass: 129 common/native-admission, 92 export regressions, one
oracle refusal and 65 BFBB cases. Eighteen producer/deployment bindings and 3,375
physical source documents qualify. Passed work was retained rather than repeated;
earlier failures remain historical. [Exact qualification](validation/shared-refresh-20261023.json).

**Current native pixels pass:** two production 512-square BFBB captures show the
default viewer facing front/image-left and the cold base portrait facing
front/image-right (69,179 PNG bytes). Owners, logs and lease retired normally.
[Committed native receipt](../../Multitool.Shared/docs/validation/awe-current-native-20261023.json).

**Named current GUI checks pass:** the original four-second mono MP3-in-WAVE shows
the seekbar vertically centered over the waveform, halfseek and paused navigation;
the original BFBB base viewer and gallery visibly face the intended directions.
Three reviewed PNGs total 612,255 bytes. The first model attempt stopped on an
inappropriate Audio-group automation fallback; the repaired selector waits for
the actual model leaf. This was a test-runner repair, with no product change or
repetition of passed audio/build/test work. All three temporary app processes
closed normally; CLI/readers, leases and matching holds retired.
[Committed GUI receipt](../../Multitool.Shared/docs/validation/awe-current-gui-20261023.json).

These named checks do not qualify listening, other codecs/games/routes,
multichannel waveforms, persistent-cache provenance/invalidation, restored cameras,
anatomy/gaze/idle or outfit/scroll residuals. Consolidated GUI/lifecycle acceptance,
advanced GLB/Blender fidelity, diagnostics/callable reviews, licensing, platform
publishes and release readiness remain open. Raw bounded evidence remains under
`../../Multitool.Shared/TestOutput/awe-shared-refresh-20261023/`.

## Original requirement traceability

The original brainstorming sources are
[`BMT-NMT-AMT_Notes.txt`](../../Feedback/BMT-NMT-AMT_Notes.txt) and
[`npc_thumbs.txt`](../../Feedback/npc_thumbs.txt), currently at
`C:\dev\Multitool\Feedback\BMT-NMT-AMT_Notes.txt` and
`C:\dev\Multitool\Feedback\npc_thumbs.txt`. Earlier request spellings
`C:\dev\MultitoolFeedback\npc\_thumbs.txt` and
`C:\dev\Multitool\Feedback\BMT-NMT-AMT\_Notes.txt` are retained as historical
references, not current file locations. Accepted native UI, Windows-first codecs,
programmable rendering and portrait-orientation corrections take precedence.

## Canonical Shared adoption — November 11, 2026

AWE now consumes canonical Shared `1733868e9acce5af76b8e813e53f2ebd9c292db7`.
The previous consumer-only changes were reconciled with their canonical
implementations before advancing the pin. This adopts the shared native-image
codec and independent GLB scalar-texture preparation without changing AWE's
application routing or introducing a separate foundation branch.

The initial focused run passed 199 of 204 cases. Five failures exposed invalid
padded-BMP file-length fields and a reflection-dependent JSON test fixture.
Those fixtures now describe their actual lengths and construct explicit JSON
nodes; cache hits, bounded allocations, stream retirement and unknown-required-
extension refusal retain their original assertions. The four affected classes
then passed all 59 cases with no skips. The corrected locked portable/test build
passed with 20 warnings and zero errors; the Windows build passed with 52 warnings
and zero errors. Existing dependency/analyzer warnings remain open.

Logs are under `TestOutput/resume-canonical-pin-20261111`. This checkpoint does
not extend the earlier named GUI or visual receipts to the new build; integrated
GUI, animated export fidelity and final Windows/Linux delivery remain open.

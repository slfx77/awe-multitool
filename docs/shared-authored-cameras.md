# Shared native authored cameras

Application runtime checkpoint: `2b5a89704230f649391ed68ac08f76974a26772a`.
Exact Shared pin: `6bd2d2fe2644befef26fd508684f7de5e169f67c`.
The pin adopts source-identical camera files through canonical Shared `4e89ef41`,
preserving the previous consumer base for unfinished Granny writer changes.

Models uses Shared's existing View menu to select authored camera placements by
original scene node. It follows the existing sampled animation, retains the free
camera, and preserves authored lens aspect, infinite perspective far, signed
orthographic extents and zero orthographic near. Invalid bases report an error
without silently repairing the camera. Geometric inspection uses the displayed
camera, and capture state version 3 preserves exact authored lens fields.

## Initial integration verification at d07cd98

- Locked Full-analysis Windows Release builds with 762 warnings and zero errors.
- Canonical Shared passes 156 focused Core and 93 portable native-policy cases.
- The actual AWE GUI selects perspective and mirrored orthographic cameras,
  follows parent animation, refuses a reflected basis, restores the free camera,
  and highlights the correct node through rasterized inspection.
- Three AWE native CLI captures replay perspective and orthographic version-three
  states. These use acknowledged GUI camera values and explicit unlit lighting;
  GUI clipboard-command automation and pixel-exact comparison were not performed.
- The GUI closes normally, with zero retained graphics leases and no owner cleanup
  failure or dropped trace events.

The actual screenshots and receipts are in the canonical Shared checkout under
`docs/awe-visual-review-20260930.html#authored-cameras` and
`TestOutput/archive-waveform-20260914/AuthoredCameraAwe*`. The tracked summary is
`docs/validation/native-authored-cameras-20260930.json` in that checkout. These are
synthetic unlit landmark checks, not game-content fidelity or release acceptance.

## Camera polish verification at 2b5a8970

Context-aware guidance replaces free-camera movement instructions while following
an authored camera. Empty selection commands collapse so expanded localized
guidance fits the card. Incremental locked Full Release succeeds with Core 195,
native 104 and application zero warnings; zero errors. Actual screenshots verify
the prompt in English and pseudo-localization. System default language is restored.

UI Automation retains source, pose and lens across Settings language changes and
return to Models at zero. Opening another folder clears the previous authored
selection. A deliberately invalid animated basis pauses playback, disables capture
and recovers by seeking to zero or four seconds without reselecting the camera.
The copied GUI capture command replays through the native CLI with its exact lens,
two-second pose and 553 by 439 dimensions. Normal GUI shutdown retains zero graphics
leases and reports no owner cleanup errors.

Canonical evidence: `AuthoredCameraPolishAweBuild02`, `AuthoredCameraPolishAweGui02`,
`AuthoredCameraPolishAweUi04/interaction-acceptance.json`, and
`AuthoredCameraCopiedReplay02`. The visual review has a new `#camera-polish` section.

## Remaining component work

Physical keyboard automation remains unverified because Windows refused foreground
activation. GUI Save image picker interaction and nonzero-time language changes
isolated from navigation remain open. Earlier harness failures are retained in
the canonical component record; they were corrected with exact popup ownership
and navigation expansion, not application changes.

All previous AWE migration, Granny writer, portrait, quality and platform gates
remain open. No other application's pin changed, and nothing was published.

## Earlier source-camera preservation evidence

The following historical checkpoint predates the interactive selection above. Its
source/import/export evidence is retained; its missing-selection statement describes
that earlier build. Current normal-size startup passed for the new fixture.

### Authored cameras in native model preparation

Runtime `c302a11` adopts canonical Shared `b428bad` through the exact submodule pin.
GLB input cameras remain indexed independently of the interactive viewing camera.
AWE metadata decoration, scene union, archive preparation and source-document copies
preserve the complete camera table and node references. Raw GLB export still returns
the retained original bytes; richer conversion uses the common Shared writers.

The focused 49-case consumer run passes, covering native preview/capture admission,
precise/null lenses, duplicate names, animation, legacy matrix/TRS decoration, scene
union and archive preparation. Locked portable Release passes with 40 warnings;
Windows Release passes with zero warnings/errors. Shared's component record retains
the separate Core, GLB, Blender and Python checks and their exact source checkpoints.

Actual AWE opens the synthetic camera-bearing GLB, renders its triangle in
`Models.Native.Viewport`, and returns the exact rasterized triangle identity on click.
Source navigation is enabled and the export checkbox remains independent. PID36784
closed normally and is absent. Receipts: canonical Shared
`TestOutput/archive-waveform-20260914/AuthoredCamerasAweGui01`, including payload hashes.

Initial capture/activation showed underlying/black content until maximization;
normal-size startup presentation remains open. GUI PNG publication, private-game
camera fidelity and authored-camera selection UI were not tested or added here.
Other fidelity checks remain active; this does not retire all browser paths.

[Shared scope and results](../shared/Multitool.Shared/docs/authored-scene-cameras.md).

### Camera source inspection

Runtime `1af373b` adopts Shared `b8178f5`. Opening the picked node's source now
shows its authored camera index/name, projection, exact lens values and separate
camera/lens metadata. The interactive camera and export checks remain unchanged.
Actual AWE interaction displays the fixture's perspective lens: 0.75 radians,
near 0.125, far 400 and viewport-dependent aspect. The selected triangle stays
highlighted. PID61952 closed normally and is absent.

Shared's 43 focused camera/source-inspection cases and AWE's 43 capture cases pass.
Locked Windows Release has zero warnings/errors; portable Release retains 40
existing warnings. Receipts: `LegacyCaptureLensCore*`, `CaptureAdmissionAwe*` and
`CameraInspectorAweGui01` in canonical Shared's existing evidence directory.
Initial underlying/black capture and a monitor-capture error recovered after
maximization; normal-size startup remains unresolved.


## Responsive native command layout - September 30

Runtime `e0de00df` adopts exact Shared pin `177aea09`, with four source-identical
layout paths from canonical `c534cd43`. The retained source, camera and render
controls wrap inside the native preview card instead of losing the movement
selector under long captions. Existing menus, automation IDs and owners remain.

`NativeCommandAweBuild01` passes locked Full incremental Windows Release: existing
104 shared WinUI / 104 native warnings, zero application warnings and zero errors.
`NativeCommandAweUi04` passes actual English/pseudo/restored layout and Fly/wireframe
retention. Source request, sample revision, camera pose and lens remain unchanged.
`NativeCommandAweGui01` closes normally with zero graphics leases, owner failures
or dropped events. Core/Media dependencies retain their prior payload hashes.
The first three UI receipts preserve corrected popup/outline harness failures.

The actual screenshots and limits are in canonical Shared's
`docs/awe-visual-review-20260930.html#native-commands` and
`docs/native-command-layout.md`. The scene is a synthetic layout fixture;
physical keyboard, narrow/wide breakpoints, RTL, high contrast, text scaling,
map-mode reflow and release acceptance remain open. This does not close the
remaining AWE animation export, game fidelity or migration work.

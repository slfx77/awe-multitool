# Shared native authored cameras

Application runtime checkpoint: `d07cd9829c144a7d6df3fbdfde0737aebfc495fd`.
Exact Shared pin: `91d6b0c6c46e59a1b45f90601f5633afb1ffb5f7`.
The pin adopts source-identical camera files from canonical Shared `04324be6`,
preserving the previous consumer base for unfinished Granny writer changes.

Models uses Shared's existing View menu to select authored camera placements by
original scene node. It follows the existing sampled animation, retains the free
camera, and preserves authored lens aspect, infinite perspective far, signed
orthographic extents and zero orthographic near. Invalid bases report an error
without silently repairing the camera. Geometric inspection uses the displayed
camera, and capture state version 3 preserves exact authored lens fields.

## Verified checkpoint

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

## Remaining component work

Update the generic movement hint while following an authored camera. Exercise
physical keyboard access, live localization, source replacement, invalid animated
basis recovery and capture-command copy/replay in the actual application.
Core arithmetic, basis and serialization tests do not substitute for these flows.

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

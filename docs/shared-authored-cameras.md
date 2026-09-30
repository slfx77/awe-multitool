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

# Shared numeric animation adoption

## Current numeric spline adoption

Main AWE **03fb56d** pins Shared **0d3a9a52d3398f69e3c1f736b9f9ae1f96d312df**,
including numeric B-spline runtime **02be711**. The shared GLB writer now converts
independent scalar morph B-splines of degrees zero through three, including compact
controls and original controller clocks. Analytic conversion bounds and existing
packing/allocation limits apply; unsupported precision still refuses publication.
AWE application implementation remains **fa19b8b**. This changes the exact pinned
dependency and does not claim that all AWE readers emit every new track type.

Checks at **03fb56d / 0d3a9a5**, through the unchanged 4 GiB coordinator:

- `NumericSplineAweBuild01`: portable Release passes, 46 warnings and zero errors.
- `NumericSplineAweTests01`: **1,567 passed**, zero failures; 132 explicit corpus
  cases excluded. Mesh, Granny, scene/map, model operation and CLI classes retain
  the same selected coverage as the previous adoption below.
- `NumericSplineAweGui01`: Windows GUI Release passes, zero warnings and errors.

These used existing restore assets; the GUI was compiled, not launched. Native
property updates, Euler/property/Squad writer integration, excluded corpus checks,
clean restore/publish and platform acceptance remain open. Other application pins
and Bethesda's preserved worktree were not changed.

## Previous scalar-target adoption

September 26, 2026. Previous AWE adoption **65c071d** pins Shared
**b68090126a053c10fb61e21f09f2b572ad3be60a**, superseding `b288b59`.
Application implementation remains **fa19b8b**; this adoption changes the exact
Shared dependency, without editing the submodule's source.

The pin includes numeric curve contracts, Euler/individual-morph and typed property
pose outputs, PC Float32 Gamebryo Squad sampling and independent scalar morph GLB
lowering. Existing AWE scene readers and operations continue using the same shared
services. It does not claim that AWE readers emit all new track types or that the
native renderer consumes animated material properties.

Checks at **65c071d / b680901**, through the unchanged 4 GiB coordinator:

- `MorphTargetAweBuild01`: portable Release passes, 46 warnings and zero errors.
  No changed Shared morph/clock-file diagnostic was emitted.
- `MorphTargetAweTests01`: **1,567 passed**, zero failures; 132 explicit corpus
  cases excluded. The selected mesh, Granny, scene/map, model operation and CLI
  classes exercise existing animation, export and inspection behavior.
- `MorphTargetAweGui01`: Windows GUI Release passes, zero warnings and errors.

Receipts are in canonical Shared's `TestOutput/archive-waveform-20260914`.
The checks used existing restore assets and did not launch the application.
Native interaction, clean recursive restore/publish, excluded fixtures and platform
acceptance remain open. Other application pins were not changed.

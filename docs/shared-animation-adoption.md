# Shared numeric animation adoption

September 26, 2026. Main AWE adoption **65c071d** pins Shared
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

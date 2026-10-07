# Granny 2 placement and controller binding

The native AWE adapter no longer requires model and animation-group initial
placements to be equal. The qualified LCP controlled-sampling path binds the
original bone tracks without applying a group-to-model placement correction.
The model's existing outer presentation placement remains separate. Original
frames, authored inverse binds, clip ordinals and raw curves are retained.

`Gr2AnimationReader` now preserves the exact `AccumulationFlags` field. Every
matching source group is retained, including groups with no bound tracks.
Native admission accepts the qualified mode-zero values `0` and `2`. Mode-one
values `1` and `3` also use the original local curves when all three retained
loop-translation components have positive-zero bits, the periodic/root references
are known null, and the original duration is finite and positive. Missing metadata
does not imply zero. Other cases report the original group ordinal and hexadecimal
flags. Native appearance cache keys use the v8 zero-root-motion profile.

This extends the existing explicitly selected Granny 2.4.0.10 preparation policy:
unit weight and speed, finite clocks in the noncycling clip interval, fixed outer
placement. It does not infer the game's runtime from its filename or claim its
controller selection. Periodic movement, nonzero loop vectors, root extraction,
controller blending, cycling and repeated `UpdateModelMatrix` behavior remain
unsupported. Admitted mode-one clips declare this policy in their metadata.

The reader retains exact loop floats and original referenced addresses without
dereferencing motion records. A dormant pointer that cannot be resolved keeps
motion metadata unknown while preserving the existing compatibility reader.

Raw placement presence remains required for bound tracks. An unbound group
contributes no local track; native mode zero finalizes untouched bones from their
rest frames. Missing original frames, invalid authored inverses, conflicting
bindings and incomplete noncycling curve domains retain their explicit refusals.

## Original-runtime evidence

The source is the September 16, 2005 PC Final of *SpongeBob SquarePants: Lights,
Camera, Pants!* Its original `granny2.dll` is version 2.4.0.10 pre-release,
SHA-256 `bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33`.
The executable SHA-256 is
`c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742`.

`LcpNativePlacement02` invokes the original public DLL functions in six isolated
x86 processes. It compares original placements, changed model placement,
changed group placement, both changed, and a child-only binding before/after
both changes. The mutations affect decoded in-memory headers only; original
files and skeleton/track data remain unchanged, and headers are restored before
release. Each case samples 42 bones at zero and one-half second in PC24 and PC53
with an explicit identity actor root.

Each of the four placement comparisons is bit-identical across 2,856 local-frame,
2,688 world-matrix and 2,688 skin-composite lanes. The all-track baseline animates
14 bones, including the root. The child-only Pelvis track is constant over these
two clocks; this is not a test of a varying child-only curve. Original source
flags are `2`; flags `0` use the same branch in the static control-path analysis.

Bounded EXE/DLL disassembly corroborates the measured behavior. The model and
group placement getters are separate from ordinary control binding and local
sampling. Default control mode selection tests masks `0x1` and `0x4`; the latter
mode changes root translation/orientation. Root-vector extraction and applying
those vectors to the actor matrix are separate operations.

`LcpNativePlacement01` produced a complete native baseline, then its PowerShell
wrapper misread the process exit status. The corrected wrapper retains the
process handle and records the native exit code; the baseline matches the
second run bitwise. This was a reporting failure, not evidence of a native crash.

The captures qualify this revision's ordinary controlled-sampling path. They do
not establish other DLL revisions, retargeting, cyclic/root-motion behavior,
the game's external actor placement, rigid GPU deformation or rendered-pixel
parity. Animated GLB and Blender conversion remain separate unfinished work.

[Current validation record](../../Multitool.Shared/docs/validation/granny2-native-placement-binding-20261001.json)
links exact implementation, payload and check results. Source review is in
[the scoped callable inventory](complexity/granny2-placement-binding.json).

## Focused application validation

Current AWE implementation `b3613aa` pins Shared `056372df`. Rigid attachments
now declare an exact skin and palette ordinal through `SceneRigidSkinBinding`.
Their identity-local nodes receive the current selected skin-composite matrix
before descendants are composed. Stored inverse binds remain in the source
palette; the adapter does not manufacture vertex weights for rigid geometry.

The locked Full portable graph builds successfully. All 154 focused application
cases pass without skips, including the original static corpus export and a
reader-to-evaluator rigid-binding case with backward and repeated seeking.
The graph emits 552 dependency warnings; the application has no warnings, and
the test build retains sixteen existing warnings. Neither build has errors.
[Rigid-binding receipts and limits](../../Multitool.Shared/docs/validation/rigid-skin-binding-20261001.json)
identify the committed source and actual payloads. Original CPU matrix and
buffer evidence does not establish D3D8 GPU point/normal or rendered-pixel parity.
No Windows rebuild or new GUI/capture is included in this increment.

The earlier placement-only implementation is `029b4167`; test/comment corrections are
`f02e3d2`, with the same Shared pin `0478fea3`. Full isolated portable Release
compilation has zero application warnings/errors. The corrected Full test build
has sixteen existing warnings, zero errors, and all 153 focused cases pass with
zero skips. These include the production reader/adapter/evaluator, backward
seeking, both fallback entry points, strict admission and the original static
corpus writer. The application and unchanged Shared payload hashes are retained.
No Windows rebuild, new render or GUI acceptance is claimed here.

The initial test compile used double literals for the float playback API; the
correction changes test literals only. Four older tests then correctly exposed
the obsolete placement-refusal expectation. They now retain the same fallback
and strict-entry coverage using unsupported encoded controller flags; native
acceptance also covers different placements. Historical failures stay recorded.

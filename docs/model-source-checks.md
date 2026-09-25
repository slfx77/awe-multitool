# Model source checks

The native Models source-check workflow uses the same Shared inspection operation
as the portable commands. Choose an assessment for the focused original model;
checked batch exports and successful preview preparation are independent.

| Assessment | Portable equivalent | Work performed |
| --- | --- | --- |
| Inspect | `mesh info` | Read source metadata and writer plans without decoding pixels |
| Validate | `mesh validate` | Validate the normalized document without writer plans or pixel decoding |
| Writer fidelity | `mesh fidelity` | Prepare the source and resolve the selected writer's fidelity without creating output |

Inspect and Validate allow unknown source units. Writer fidelity requires explicit
positive source meters per unit and uses the selected conversion format and
scale. Original OMT shape ordinals and explicit Granny animation choices follow
the same reader policy as conversion. No assessment writes a model or runs Blender.
A reader completing successfully does not mean every writer can reproduce the
source; pending, unsupported, degraded and failed results remain distinct.

Shared presents summary metadata, textures, source coverage, material preparation,
layers and each requested writer's fidelity in bounded native pages. Duplicate
names preserve source order and identities. Paging does not rerun readers or
retain geometry, input streams or source leases. Existing structured controls
provide text selection and live localization; machine identifiers and diagnostic
source text remain invariant.

AWE captures the exact source lease and reader settings before execution.
Selection/source replacement cancels obsolete read-only checks and rejects their
late results. Cleanup completes independently of cancellation before the input
lease retires. Export jobs keep their separate lifetime and confirmed-write counts.

Implementation is in progress. Focused presentation/ownership tests and locked
portable/Windows Release builds are required before recording this increment as
verified. Actual native interaction, keyboard/localization, source replacement,
cancellation and broader application/rendering acceptance remain open.

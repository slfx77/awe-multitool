# Model source checks

Current complete-action ownership and actual source-inspection evidence at `092c29c`
are recorded in [Files and Models ownership](shared-files-and-model-check-ownership.md).
The earlier baseline below retains its original validation scope.

Models > Source checks uses the same Shared inspection operation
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

Implemented at AWE `8a0f2a8`, with native-only analyzer cleanup through `ca2493e`,
pinning canonical Shared `9aefa5d3112c469d885a2f9b9a6b822c50418027`.
Shared owns the paged presentation and native control; AWE supplies original-source
interpretation and its existing window/selection lifetime. The main checkout
contains this integration; no source was edited inside the submodule.

Verified September 25, 2026:

- Shared Core Release and 25 presentation/structured-document tests pass at `9aefa5d`.
- AWE portable Release and 32 inspection/validation/fidelity and CLI cases pass
  at `8a0f2a8`, including retrying failed cleanup after selection cancellation.
- Windows GUI Release passes at `ca2493e`, with 13 existing warnings, zero errors
  and no new source diagnostics. The portable build has 47 warnings: the prior
  25 plus 17 imported SharpGLTF and five pre-existing Shared generator warnings
  re-emitted when adopting the new pin. NuGet vulnerability data was unavailable.

Receipts are in canonical Shared `TestOutput/archive-waveform-20260914/`:
`NativeChecksCoreBuild02`, `NativeChecksCoreTests01`, `NativeChecksAwtBuild01`,
`NativeChecksAwtTests01`, and `NativeChecksWindowsBuild03`. Checks used locked
restore, isolated one-node compilation and the default 4 GiB admission threshold.
The earlier builds preserve the subsequently corrected test/UI analyzer findings;
Windows build 02 had 15 warnings, not the briefly recorded 13.

Actual native interaction, keyboard/localization, source replacement, cancellation
and broader application/rendering acceptance remain open. Builds and portable
tests do not establish those interaction results or complete migration readiness.

# Shared GLB reflection adoption

## Current source-scale follow-up

September 28, 2026. AWE runtime `ea371acd245936bdf525f19265f5675a92bbc14d`
pins canonical Shared `33f64e8793067b4c566f9a2bd5fc41568a2f973f`.
The implementation landed in Shared `853b6f1`; `33f64e8` changes only a Blender
test assertion. No application source or consumer submodule source was edited.

Shared retains an optional reader-declared pre-facing rest-world billboard
scalar, including signed zero, separately from its matrix. GLB and Blender use
the same fidelity classifications and retain clips. GLB scalar evidence may use
the existing version-two exact-text reference table; Blender adds metadata
without a package-version bump. Native admission rejects declared nonpositive
scalars and missing sampled-scale separation before replacing the working preview.
Absent declarations preserve previous behavior.

Locked portable Release and **82/82 selected export/CLI checks** pass, with
37 existing upstream/test warnings, zero errors and no skipped cases.
Separate Shared checks pass: Core 64, Media 47 and Blender 87. Receipts are in
canonical Shared `TestOutput/archive-waveform-20260914/BillboardSourceScale*`.

Locked Windows Release passes with **zero warnings/errors**. The actual rebuilt
app opens five archive records and renders native `models/own.grn`, with zero
export checks selected and its two explicit preview warnings visible. PID43552
closed normally; PID32520 remains open in Assets. Seven payload hashes and the
interaction receipt identify this build in `BillboardSourceScaleAweGui01`.
An initial monitor-capture failure recovered after reselecting the window. This
startup check does not establish nonpositive-scale engine parity. Only this
documentation changed during the build; runtime source and pin were committed.

BMT's reader still needs to supply the per-occurrence scalar. Negative/zero
engine-facing behavior and sampled signed-scale animation are not implemented
by this retention/admission change. See Shared `docs/billboard-source-scale.md`
for exact schemas, bounds and the remaining adapter work.

## Previous evidence and orientation follow-up

September 28, 2026. Tested AWE runtime `71040de` pins canonical Shared
`a1103ec21a29f7b32ddac1c00a7c56de7979758d`. Repeated long GLB billboard evidence
uses a version-two exact-text reference table, and Blender omits reflection-only
normal losses for proven positive rigid instances. Both writers use the Core
transform-orientation proof; unsupported curve/deformation/facing cases remain
explicit. No Blender package version, application CLI contract, game reader or
GUI implementation changes. AWE has no parser of the changed GLB carrier.

Locked portable Release and **82/82 selected export/CLI checks** pass with no
skips; 37 existing upstream/test warnings remain. Locked Windows Release has
**zero warnings/errors**. The rebuilt app opens the five-record archive and
renders native `own.grn`, with zero export checks selected. PID11596 closed
normally; rebuilt PID43552 remains open in Assets. Seven payload hashes and the
interaction result are recorded in canonical Shared
`TestOutput/archive-waveform-20260914/ReflectionEvidenceAwe*`.

Shared's separate checks pass: Media 46, Core 12 and Blender 91. The synthetic
200-node billboard carrier shrinks from 896,730 to 70,120 UTF-8 bytes without
changing evidence or source-node identities. This is storage/export evidence,
not BMT corpus or rendered-reflection parity. The corresponding Shared document
is `docs/reflection-and-billboard-evidence.md`; it documents reference resolution
and conservative qualification limits. Other application pins remain unchanged.

## Previous winding-lowering checkpoint

September 28, 2026. AWE runtime `d105ecc` pins canonical Shared
`6d0b57a693a6d437a00ac0821998bdf16c786a48` through its recorded submodule.
Shared owns the actual exporter implementation; no submodule source was edited.

The writer now implements declared fixed-sign `DrawnWinding` culling with
per-placement index variants. It preserves hierarchy, animation targets, morphs,
complete skin bindings and prepared vertex channels. The document declaration
remains metadata; placement rows identify actual conversion and unresolved cases.
Game adapters still supply explicit reflection policies; no AWE format is inferred
to have Bethesda's engine rule. The common CLI/output contracts are unchanged.

Sign changes, singular transforms, camera-facing behavior, skinned `AuthoredFront`
and reflected lighting qualifications remain explicit. See Shared's
`docs/glb-reflected-face-lowering.md` for exact scope and bounds. No claim is made
that all model conversion, native rendering or application migration is complete.

Validation at this exact runtime and pin:

- Locked portable Release succeeds with 37 existing upstream/test warnings,
  zero errors and no new changed-file warnings.
- **82/82** selected model-export and Granny CLI cases pass with explicit corpus
  cases enabled and no skips: attributes, complete skins, rigid exports, clips,
  normal recovery, output identities and CLI behavior.
- Locked Windows Release succeeds with **zero warnings and errors**.
- The actual rebuilt application starts, opens the existing five-record archive
  fixture, and shows its native `own.grn` preview with zero export checks.
  Prior PID41000 closed normally; rebuilt PID11596 remains open for review.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/GlbReflectionAwe*`.
The GUI launch records seven actual payload hashes. Shared's writer checks are
separate synthetic evidence, including actual serialized geometry and clips;
the GUI smoke check does not establish reflected rendering parity or BMT corpus
coverage. Other applications' pins and publication state are unchanged.

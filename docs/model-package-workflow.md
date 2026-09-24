# Model package preparation

`mesh package` reads an original model through AWE's registered Shared source
adapters and writes a portable Blender import ZIP. It does not discover Blender,
probe its version or launch it.

```text
AweMultitool mesh package model.ase exports/model.zip --source-meters-per-unit 0.01
AweMultitool mesh package models.omt exports/shape.zip --source-meters-per-unit 1 --omt-shape-ordinal 17
AweMultitool mesh package game/models/body.gr2 exports/body.zip --source-root game --source-meters-per-unit 1 --granny-animation-source ./clips/idle.gr2
```

The two positional arguments name one original input and one exact `.zip` output
file. Directory/archive expansion is outside this route. `--source-root` retains
a containing folder for companions without changing the selected input path or
interpreting the output relative to that folder. Omission retains the input's
containing folder.

`--source-meters-per-unit` is required and must be finite and positive. It declares
the model's physical units. The independent `--scale` multiplier defaults to one;
the package records the meter conversion and output multiplier in its root
transform. Original geometry streams remain in source coordinates.

`--omt-shape-ordinal` selects the original shape-directory occurrence. Granny
selection uses the existing `--granny-own-animation`,
`--granny-animation-source` and `--granny-animation-occurrence` options. An omitted
animation selection keeps the rest pose. Explicit external clips must resolve
within the retained source, and conflicting own/external selections fail before
execution. The selected reader rejects options belonging to another format.

AWE supplies its existing readers, source options, memory estimates and cache.
Shared owns source probing, memory admission, package preparation, staged output
publication and resource cleanup. The original source remains retained until
returned input/cache cleanup handles receive another retirement attempt.

Existing output is skipped by default. `--overwrite` explicitly permits
replacement. The command prints Shared's text outcome, source/output information
and planned fidelity accounting. Success and an existing-output skip return zero;
failure returns one; cancellation returns 130. There is no JSON or report-file
contract for this route. A cancellation arriving during terminal text reporting
does not replace the operation's already completed outcome.

The ZIP carries `manifest.json`, geometry streams, supported image payloads and
native metadata admitted by the shared Blender package implementation. The
manifest retains planned fidelity rows, including unresolved or unsupported
features. A successful package is evidence of package creation only: it does not
prove Blender import, animation reproduction, `.blend` creation or rendered
parity. Use `mesh convert --format blend` for actual Blender conversion and its
separate dependency requirements.

`ModelPackageCommandTests` checks routing, defaults, invalid selections, shared
failure reporting and early cancellation. `ModelPackageWorkflowTests` checks
captured source/animation identity, unit/shape ownership, conversion-equivalent
memory estimation, and a production ASE package using the checked-in two-triangle
fixture. Its synthetic memory observer keeps that bounded integration fixture
deterministic; the application retains the normal runtime memory gate. These
tests do not claim a private-corpus or rendered-output acceptance result.

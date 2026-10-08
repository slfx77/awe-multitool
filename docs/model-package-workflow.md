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

## Native Models action

Models > Export offers **Prepare Blender package** through the same
operation. The focused original model is independent of checked batch exports and
successful preview preparation. Its source lease, physical units, output scale,
replacement policy, exact OMT shape ordinal and explicit animation choices are
captured before the destination picker and retained through job retirement.
The chosen folder receives `<original filename>.blender.zip`, or
`<original filename>.shape-<ordinal>.blender.zip` for an OMT shape. The package
always uses Blender options regardless of the conversion format selected above.

The existing export job owns progress, cancellation and shutdown. The result
separates publication, an existing output left intact, unsupported content,
cancellation and failure. Published bytes remain reported even if cleanup fails.
Failed readers and caches retain their original source owner across repeated
cleanup failures. The pane retries that retained owner explicitly before another
export or during shutdown; successful releases are not repeated. JSON export uses
the same ownership path, while preserving its refusal to publish after an original
dump or cleanup failure.
Action labels and status captions use the application catalog; the detailed
report uses the existing invariant CLI fields.

Implementation: AWE `2c9934a`, with test-only asynchronous ZIP reads in
`4132bbd57649080a4e0e0e0af9cacb83d19c32d5`. Shared remains pinned to
`d3e1a1ad01227c35b8976ebbf013d23ba89d3f86`; no Shared runtime changes were needed.

Verified at `4132bbd / d3e1a1a` using locked restore, isolated one-node compilation
and the default 4 GiB admission. Canonical Shared receipts are under
`TestOutput/archive-waveform-20260914/`:

| Receipt | Result |
| --- | --- |
| `NativePackageAwtBuild02` | Portable Release passes; 25 existing warnings, zero errors |
| `NativePackageAwtTests01` | 38 package, job and adjacent JSON/CLI cases pass; zero failures/skips |
| `NativePackageWindowsBuild01` | Windows GUI Release passes; 13 existing warnings, zero errors |

The six new package-job cases exercise actual Shared packaging through AWE's
registered ASE reader: committed ZIP accounting, skips without reads, preparation
failure preserving prior bytes, cancellation stopping the queue, and cleanup
retry with both successful and throwing completion observers. Small checked-in
fixtures use deterministic memory observations; production admission is unchanged.
The first portable build found two test-only synchronous ZIP-read warnings,
corrected before the recorded final checks. NuGet vulnerability data was unavailable.

Native interaction remains open: source replacement during the picker,
cancellation/retry, keyboard access, localization and result presentation. No
native window was launched. Blender import and rendered parity remain separate
acceptance work; the overall migration and release gates remain incomplete.

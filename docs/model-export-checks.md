# Model export checks

Current complete-action ownership, shutdown ordering and focused native export
evidence are recorded in [shared asset export ownership](shared-asset-export-ownership.md).

Implementation: AWE `cceb71ad8acf0b162ac41bc786486e7e8b343a9f`, consuming exact
Shared `d3e1a1ad01227c35b8976ebbf013d23ba89d3f86`.

## Behavior and ownership

Model export checks are independent of preview focus, search, view mode and
container expansion. Checking an OMT container includes every scanned model,
including children never expanded. Individual exclusions survive hidden and
collapsed rows. Check visible includes only visible leaves; Clear checks removes
all rules. Original directory ordinals distinguish duplicate names and chunk IDs.
The initial directory scan supplies this metadata; checking and expanding do not
reread model payloads.

Shared `AssetSelectionCatalog` owns recursive rules, exclusions, deduplication
and immutable captures. AWE `ModelCheckSelection` supplies exact source/occurrence
identities and rejects conflicting provenance. Shared `ThumbnailTile` and
`ThumbnailGallery` own nullable group checks and committed-state restoration,
including AWE's custom native list template. Independent direct-file inputs use
the same catalog with their existing lifetime; no extra BrowserSession is created.

Export checked captures requests and a folder source lease before the destination
picker. Retirement rejects new captures and stale checkbox events; an admitted
job retains its requests and source ownership until work drains. Direct inputs
retain their captured paths. Both checked and all exports use the existing
serialized model operation and preserve successful outputs with per-item failures.

Checked export uses batch defaults. Selected-preview animation/collision options
remain specific to selected-preview export. Export all retains its existing
top-level standalone-model scope; checking a container is the explicit way to
include its embedded models in a batch. Existing CLI behavior is unchanged.

`ModelBatchExportLayout` reserves all destinations together through the existing
portable naming policy. Embedded ordinals participate before allocation, so an
OMT shape and a loose model named like its generated output cannot overwrite one
another. Original requests remain unchanged, standalone names retain their prior
policy, and planning creates no output directories.

## Verification and remaining acceptance

Canonical Shared receipts under `TestOutput/archive-waveform-20260914/`:

| Check | Exact source | Result |
| --- | --- | --- |
| `ModelChecksCoreBuild01` / `ModelChecksCoreTests01` | Shared `2aa25da` | Release passes; 44 selection cases pass, including four new independent-lifetime cases |
| `ModelChecksAwtBuild02` / `ModelChecksAwtTests01` | AWE `cceb71a` / Shared `d3e1a1a` | Release passes; 67 cases pass, zero skips/failures, including 17 model-selection and four batch-path cases |
| `ModelChecksWindowsBuild02` | AWE `cceb71a` / Shared `d3e1a1a` | Windows GUI Release passes; 13 existing warnings, zero errors |

Locked restore, isolated one-node compilation and default 4 GiB admission were
used. Portable build reports 25 warnings, including unavailable NuGet
vulnerability data; no new source diagnostic remains. Earlier portable build
reported S4456, corrected by eager metadata registration in `c049146`.
`d3e1a1a` changes WinUI only after the Shared Core check.

Actual native interaction remains unverified: mixed checks in both modes,
keyboard focus, filters/expansion, preview independence, live localization,
source replacement during picker/export, cancellation and partial failures.
Private-corpus geometry/material/animation export fidelity and broader release
gates remain open. Native desktop interaction is unavailable in this session.
Automatic verified Granny 2 idle binding for portraits is separate unfinished
work; this increment does not change animation or portrait behavior.

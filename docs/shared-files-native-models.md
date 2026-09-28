# Shared native model previews in Files

Current animation-source runtime: `60a9403c86fc7602dc36899add8c7ab6549369e3`;
exact Shared pin: `8b0ff66a5ef6d018a3e5763d89cc8c995178e466`.

Files now offers bind pose, this file's animations, or an explicitly selected
source record for prepared Granny 1/2 models. The native source search lists
authored paths with original occurrence indices, keeping duplicate names distinct.
Search uses Shared's latest-only worker over bounded metadata; typing does not
open a candidate. The existing Granny readers validate selected bytes and clips.
Root-relative options retain the exact selected occurrence instead of guessing a
neighboring file with the same name.

These controls feed the existing portable preview operation and Shared native
animation transport. They reuse source leases, cancellation and scene retirement,
retain the camera during same-model animation changes, and reset source options
when the focused record or source generation changes. Live localization binds the
retained controls, including unopened choices. Checked original exports and
thumbnail preparation remain independent of the preview's animation choice.

Implementation `3083cb4` passes portable Release and **59/59** focused cases,
including 16 new animation-option cases. Its 15 warnings include one new CA2012
warning corrected by `5d4bc82`; the other 14 are in unchanged tests. Locked Windows
Release at `5d4bc82` passes with two new S108 warnings; `60a9403` adds the
cancellation rationale and compacts source controls into the Preview toolbar.
Guidance moves to an accessible tooltip; actionable messages remain inline.
Final locked Windows Release passes with **zero warnings and errors**.

Actual Gui01 checks the own one-second matrix clip and seeking, distinguishes the
malformed and valid root `idle.gr2` occurrences from their neighboring duplicate,
shows an explicit failure for record 2, then recovers through valid record 4.
The shared two-second external clip visibly changes at zero, midpoint and end;
its native slider uses normalized 0..1000 positions. Gui02 verifies the compact
header, accessible help, stable choice IDs and Tab/Up/Enter selection. Data/Assets
navigation retains the chosen source and returns stopped at zero. Export checks
remain independent. Each launch records seven payload hashes for its actual build.

Receipts: canonical Shared
`TestOutput/archive-waveform-20260914/FilesAnimationAweBuild01`,
`FilesAnimationAweTests01` and `FilesAnimationAweGui01/02`.
AWE PID43936 remains open for review; PID55000 closed normally before the rebuild.
Private-game fidelity, numeric rendered-pose/camera oracles, in-flight replacement,
live localization, narrow layouts/DPI and migration/platform/release gates remain.

Previous thumbnail runtime: `84817aaebebb2aace5039d1de0080237162d5e4e`; exact Shared pin:
`8b0ff66a5ef6d018a3e5763d89cc8c995178e466`.

Files now supplies static native thumbnails for admitted OMT, ASE, Granny and
self-contained GLB models through the existing Shared producer and 512 MiB
application cache. It reuses the retained source and existing model preparation,
sampling the authored timeline or first clip at zero, otherwise the rest pose.
Generic full-model framing does not invent an actor face anchor or idle binding.
Exact source occurrences, companion reads, appearance recipes and capture settings
participate in cache identity. Source replacement drains work and native capture
before releasing its leases; checked exports remain independent of preview focus.

The initial GUI rendered artwork but exposed disabled persistence for forward-only
archive streams. Shared now hashes those actual decoder reads using captured
lengths and logical offsets, without buffering the payload. Existing seekable
fingerprints remain unchanged. The real compressed-cabinet regression verifies
stable repeat keys and invalidation after a same-length companion-only mutation.

Shared Release/52 focused cases and AWE portable Release/66 focused cases pass.
The final analyzer cleanup also passes its 16 affected Shared cases. Final locked
Windows Release passes with 23 existing warnings and zero errors. Actual GUI
checks render all six cabinet model thumbnails, create six 96x96 disk entries,
and retain byte-identical files after restart without alternate cache identities.
Loose GLB and textured OMT artwork also render. A one-sided OMT fixture faces away
from the default camera; collision-only content keeps its diagnostic fallback.
The earlier check/mode/selection evidence remains tied to its original payload.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/FilesModelThumbnail*`.
`Gui02` records seven assembly hashes, cache file hashes, launches and interactions.
PID27256 subsequently closed normally before the animation-source build above.
Initial repaired compiler/analyzer/fixture findings and the cache failure remain
recorded. At that checkpoint Files Granny clip selection remained unimplemented;
the current increment above adds the chooser with scoped synthetic GUI acceptance.
Private-game fidelity, wider lifecycle/GUI,
callable reviews and remaining migration/platform/release gates stay open.

Previous companion-preview runtime: `ddc3400067d05ca8c166ef83476e1ab78ef30f51`; exact Shared pin:
`7a2ec8218804d43b78c82dc5c4a5486c4a97b1d7`.

Files now prepares ASE and Granny models with companions inside the retained
folder/archive source. A borrowed metadata view maps authored paths to exact
original archive records, including duplicates. Existing ASE donor/material and
Granny geometry/skin readers feed the same Shared native presenter. Shared's new
Preview purpose decodes pixels without inventing physical units or relaxing
conversion rules. Original exports remain separate and unchanged.

Portable Release and 180/180 focused cases pass (14 existing warnings; none in
changed files). Locked Windows Release passes with zero warnings/errors. Actual
GUI checks show source-local green ASE artwork and seeking, blue Granny 2 artwork
with a rasterized original-record pick, and the white one-bone Granny 1 fixture.
Same-name ASE occurrences render their distinct geometry and retain distinct pick
identities. Checking the first for export does not change preview focus; selecting
the second keeps that check. Source navigation shows the exact second record.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/FilesCompanionAwe*`.
`Gui01` retains seven payload hashes and interaction evidence. The original
interface omission, OMT duplicate-name lookup defect and fixture setup failures
remain recorded alongside repairs. PID56976 closed normally; PID58268 is open on
the second duplicate, first checked, Properties collapsed. All handles are terminal.

At this companion-preview checkpoint, Files Granny previews used bind pose;
explicit animations remained selectable in
Models, and the portable operation accepts exact clip options. Files model
thumbnails and a Files clip chooser were still outstanding and are addressed by
the later increments above. Private-game parity, wider GUI/lifecycle checks,
current callable reviews and full migration/release gates remain outstanding.
Implementation details: canonical Shared `docs/awe-files-native-models.md`.

Previous compact-layout runtime: `902fc7cb8799096e0d03215651407c878f898a58`; exact Shared pin:
`47aac1fbde7f2a704e8092337f21980e098d4630`.
The warning InfoBar keeps its summary and count visible while a native **Details**
flyout exposes all selectable, scrollable diagnostic text. Leaving the pane,
replacing/canceling the source or disposing the control dismisses the flyout;
language changes update its retained controls without scene work.

Files properties now use a native Expander with separate session-only choices:
Assets starts collapsed, Data starts expanded, and explicit **Open source** opens
the relevant properties. Collapse does not replace the source, selection, camera
or playback owners. Restarting restores the defaults.

`CompactSceneAweGui02` locked Windows Release passes with 23 existing warnings
and no errors. Actual GUI checks confirm expanded Data properties fill the
available height and Assets starts collapsed. Complete warning text wraps without
clipping; mouse and Enter open Details and Escape dismisses it. Stock light-dismiss
consumes the first outside click, with the next click navigating to Data. No
warning remains there; returning to Assets retains its collapsed state and the
same OMT occurrence.

Rasterized picking selects `records/00000001`. **Open source** expands properties;
collapsing the header preserves that exact pick and highlight while recovering
viewport space. The header used a coordinate click because the UIA Expander
target landed in its content. PID56976 remains open in Assets, properties collapsed,
with the second shape picked. No portable rerun was needed for these UI-only changes.

Receipts `CompactSceneAweGui01/02` are under canonical Shared's
`TestOutput/archive-waveform-20260914`. Initial GUI findings at `0864de2` remain
recorded: centered Data properties and clipped flyout text. The final Expander
stretch and root-bounded flyout width repair those issues. Narrow-window/DPI, long
localization and source-retirement dismissal checks remain open. Earlier results
below describe their original checkpoints.

## OMT integration checkpoint

Runtime checkpoint: **1511ba7**; exact Shared pin **d2596c5**.
Files now prepares OMT shape occurrences with their container-local material and
canvas companions through the existing Models appearance builder. The portable
`archive.prepare-model-preview` operation borrows the original source and returns
owned Shared geometry/images. Duplicate IDs retain exact directory identity;
ambiguous companions fail explicitly. No container copy or second renderer.

Locked portable Release passes with 14 unchanged-file warnings; all 56 focused
cases pass. Windows Release passes with zero warnings/errors. Actual Files OMT
rendering, separate same-name picks, localized source properties and independent
export checks pass. That interaction left PID29616 on the second shape with the
first checked for export; it subsequently closed normally. The OMT warning and
metadata crowded the viewport at this checkpoint; the compact presentation above
repairs the observed layout. The separate Models source-detail catalog fix
compiled but was not exercised in this Files interaction.

Receipts in canonical Shared: `TestOutput/archive-waveform-20260914/`
`ArchiveOmtModelAweBuild01`, `ArchiveOmtModelAweTests01/02` and
`ArchiveOmtModelAweGui01`. The first test invocation rejected an invalid wildcard
filter before execution; the corrected explicit class selection passed.

## Earlier GLB checkpoint

Runtime checkpoint: `f168087` (implementation `5627cc4`). Exact Shared submodule:
`d2596c5d3ef0ec37dd6a689b326befe1ed9b3d73`. Shared runtime is unchanged.

Files now recognizes self-contained GLB bytes and uses the existing bounded
Shared importer and native scene controls. Original source/occurrence identity,
click inspection, camera controls, source properties and native retirement are
retained. Known oversized GLBs are rejected before materialization; original
Contents/export remain independent. Metadata is bounded only for native models.

Portable Release and 53/53 focused preview cases pass at `5627cc4`, including
15 model cases covering duplicate compressed/uncompressed cabinet records,
geometry, immutable result ownership, malformed input, unsupported DDS
interpretation, byte limits and cancellation. There are 14 unchanged-file warnings.
The subsequent change affects only GUI layout, catalog selection and footer text.
Final Windows Release at `f168087` has zero warnings/errors.

Actual GUI checks confirm loose and archived GLB rendering, rasterized triangle
inspection with distinct same-name occurrence identities, readable source-node
labels, independent export checks, Preview/Contents switching, and clearing then
reopening a model after source refresh. The initial GUI's cramped viewport and
untranslated source labels are recorded and repaired. That checkpoint's PID62504
closed normally before the OMT build above.

Receipts in canonical Shared:
`TestOutput/archive-waveform-20260914/ArchiveModelAweBuild01`,
`ArchiveModelAweTests01`, `ArchiveModelAweGui01`, `ArchiveModelAweGui02`.
Launch receipts hash the actual seven-assembly payload; interaction records
separate both tested runtime checkpoints.

Still open: ASE/Granny companion-aware Files previews, model thumbnails, animated
GLB/language/decode-replacement GUI evidence, private-game parity, wider native
fidelity and release/platform gates. Models source-node catalog selection is
repaired at the OMT checkpoint above. Full AWE
migration and the six-milestone/TB1–TB6 program remain incomplete.

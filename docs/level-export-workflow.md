# Levels export workflow

## Shared action ownership — September 28, 2026

Levels now uses the existing Shared `ExclusiveWorkflowOperation` for export and
independent destination browsing. It replaces the local busy flag and export use
of preview-task tracking. Original level identity, layer/story options, overwrite
and scene-preservation choices remain captured before picking; the source lease
spans the complete action. Shutdown stops admission, cancels work and drains both
actions before retiring presenters and controls. A completion bridge ensures an
unexpected cleanup failure cannot leave the public shutdown task pending.

AWE runtime `e639aee`, unchanged Shared pin `2efa1a6`, passes locked Windows
Release with zero warnings and zero errors. Receipt: canonical Shared
`TestOutput/archive-waveform-20260914/MapOwnersAweGuiBuild01`. This batch changes
WinUI composition only; portable operations, CLI behavior and XAML are unchanged.
No new GUI interaction or portable test run is claimed. Pending-picker source
replacement/shutdown, cancellation and actual exports remain interaction checks.

## Export behavior

The native Levels inspector now has retained Details and Export panes. Its toolbar
Export command opens the inspector even when collapsed. Changing inspector panes
leaves the current scene, camera and source selection in place. Export assembles
the selected level/scenario, sky or exact prop from its original source; it does
not save the active viewport's preview payload.

Both the GUI and merged `mesh` CLI path execute `LevelExportOperation`, registered
as `level.export-glb`. AWE owns OMT/scenario interpretation and assembly. The
operation delegates publication to the existing model operation and Shared GLB
encoder/atomic publisher; the GUI uses Shared's `ExportJobPresenter` for scheduling,
progress, cancellation and terminal presentation. Split-shape CLI export retains
its existing model-operation route.

**Preserve scene and actor animations** is enabled by default in the GUI. It uses
the same complete composition as native Levels: resolved placed actors retain
verified idle clips, independent rebased rigs, all skin influences and source
presentation metadata. Terrain, sprites, collision and sky still follow the
captured workflow options. Exact props use their original directory occurrences.
The operation builds from retained original input; it does not capture a transient
pose or serialize the viewport's current playback frame.

The CLI exposes the same operation policy through `mesh --preserve-scene`. Its
existing default output stays unchanged, and the new option is rejected with
`--split`. Turning the GUI choice off selects that historical interchange path.
The result panel records the chosen policy. Composed exports include their measured
clip count; the legacy route leaves that field absent because it does not measure
a comparable count. Its default summary value must not imply zero exported animation.

Composed GLB preserves separate actor clips, not a baked simultaneous playback
sequence. Compatible viewers must interpret independent loop selection, matrix
animation and billboard/flipbook/sky/additive metadata. Ordinary glTF viewers may
play only one clip or ignore presentation extensions; retaining the clips does
not claim equivalent game playback. Unsupported preparation still reports a
failure rather than silently flattening back to the old static assembly.

Before the destination picker yields, the GUI captures the original source path,
scenario, exact prop ID and all-entry directory ordinal, collision/entity/editor
icon/sky choices, story progress, scene-preservation choice, filename stem and overwrite setting. The entity
choice supplies both sprite and entity-mesh assembly options. Later selection,
layer or story changes do not alter the admitted request. A prop ordinal identifies
its original directory occurrence before filtering/sorting; an accompanying ID
must agree, and a prop request cannot also select a scenario.

GUI overwrite defaults to off: an existing destination is preserved and the
publication failure is reported. The CLI retains its replacing behavior through
the operation's default overwrite policy, along with its existing scenario
selection, output naming, pre-write assembly reports, warnings and exit accounting.
The GUI stem uses the scenario entity stem or container name; prop stems include
the original shape ID and available directory ordinal.

A GUI source lease spans picking, assembly, encoding, publication and retirement.
Source replacement during the picker rejects admission. Replacement or explicit
catalog reload cancels admitted work and revokes stale result presentation; explicit
Cancel and shutdown also drain the job before its resources retire. Merely changing
the preview selection or inspector pane does not cancel the captured export.
An operation-owned OMT reader closes on success, failure or cancellation; the CLI's
borrowed reader remains caller-owned and usable. Cancellation before atomic
publication leaves the previous output intact; a completed publication is not
hidden by a later cancellation check.

An empty assembly returns no output path and creates no output directory. The GUI
reports that outcome separately from a written GLB. Its structured result retains
captured options, source/scenario/prop identity, assembly counts, warnings and any
confirmed output path or failure. Assembly diagnostics remain available when a
later write fails. Display labels and terminal messages follow language changes
without rerunning assembly or export.

With scene preservation disabled, the route keeps the established interchange
policy: additive effects use the existing brightness-as-alpha approximation. Matrix animation keys remain in explicit versioned metadata;
complete playback requires a compatible consumer. Existing sky, billboard and
flipbook tags likewise do not guarantee equivalent behavior in ordinary glTF
viewers. Export does not imply native rendering or interchange fidelity acceptance.

**Historical static-export verification.** September 25, 2026: implementation `f3d0018`, corrected portable test
checkpoint `aa6070d`, final native source `b5614ee`; unchanged Shared pin
`81161a7a3b1980ddac5fca5496c521ca0c99f606`. Portable Release and all 48 affected
operation/CLI/preview tests pass at `aa6070d`; Windows GUI Release passes at
`b5614ee`. Zero errors, failed tests or skipped tests. Final builds retain the 25
portable-test and 13 GUI warnings, with no new diagnostics in changed code.

Receipts are in canonical Shared's `TestOutput/archive-waveform-20260914/`:
`LevelExportAwtBuild02`, `LevelExportAwtTests02`, `LevelExportWindowsBuild02`.
The first test run recorded two incorrect source-shape-count assertions (the
fixture contains four, including collision and missing-material shapes); these
were corrected before the passing run. The first builds' new analyzer warnings
were resolved, including explicit source cancellation for the result panel.
All runs used locked restore, isolated one-node compilation and default 4 GiB
admission. No private game source or installed game was modified.

Actual native interaction, localization/resizing and real scenario/sky/effect
export fidelity remain acceptance work. No GUI interaction was available in this
session. This increment does not complete Levels migration or broader application,
platform and publish gates.

## Composed-output implementation

The application now routes the explicit composed policy through its existing
`ModelPreviewPreparation` / `ModelExportOperation` and Shared writer. Borrowed OMT
preparation retains the original reader through discovery and complete assembly;
source and job cancellation cover publication without retiring caller-owned input.
The existing summary/observer and atomic overwrite/empty-output behavior remain.

The root `aweAnimationTimeline` version 1 metadata retains the ordered native
timeline selections: original `sourceClipIndex`, optional standard glTF
`animationIndex`, nullable `intervalEndSeconds`, `loop` and `weight`. Source indices
also identify matrix-only clips in Shared's matrix sidecar; display names never
bind clips. This records the existing simultaneous playback policy without baking
clips together. Ordinary glTF players need not apply it. AWE's Models preparation
now restores this policy into the existing native timeline, and ordinary native
capture uses the same selection, intervals and weights. Original GLB bytes remain
authoritative for passthrough export. Import requires valid source indices and
corroborating canonical sidecars for matrix/presentation-only clips; malformed or
ambiguous policies refuse instead of falling back to clip-name matching. Unknown
revisions retain an explicit native unsupported reason. These consumer changes
pass the focused build, readback and native capture checks below; interactive
Models-pane acceptance remains open. Typed native source payloads
are not a lossless GLB archive; this output retains the supported presentation and
its explicit appearance/animation metadata.

Generated `aweMatrixAnimations` version 1 aliases additionally retain their
canonical `clip` source index. Native import uses it to distinguish equally named
placed clips, checking every redundant duration, standard association and track.
Older aliases without this field retain the existing unique-name and collision
checks. The retained browser ignores the added field but still rejects duplicate
matrix labels; this change does not establish browser parity for those cases.

Initial implementation **5d0c12c3211138bfe9aa221609b8ceaff719a1e3**; earlier code/test
checkpoint **e8f6e6d1f26dad5eb2bf1d27fdb596412df01cd3**, unchanged Shared pin
**c35bceb4fdce9ec4a8c0217fd81117436e11aebd**. All implementation and test changes
are committed in the main AWE checkout. No submodule source was edited.

Portable Release `LevelComposedAwtBuild03` passes at **b71bb85**, with **25 existing
warnings**, zero errors and no changed-file diagnostics. The initial admitted
build exposed two test API mistakes (vertex argument order and node child-property
name) and an overload-order warning; these were corrected before that passing
build. `LevelComposedAwtTests01` passes **75/78**, zero skips, with explicit corpus
cases enabled. The remaining three failures were new fixture assumptions: a
matrix mode outside the retained AWE alias protocol, and an assertion requiring
multiple animated Granny actors in the staged Level 3c population. The corrected
fixtures use the supported NextKey mode and still require actual animated actors,
then compare every exported clip, target, skin binding and influence. Existing
regression assertions were not weakened.

## Current verification — September 25, 2026

Native timeline reopening is implemented at **9dd6e7b**. Fixture corrections and
alias validation cleanup are **cd45cb5 / ad52814**; GUI count/note presentation is
**b4322b7 / c41f468**. Shared pin remains **c35bceb**. The main application checkout
contains the implementation; no submodule source was edited.

All **114 unique selected cases** have passing evidence across the focused runs
below, not one rerun of every case at the final documentation commit. Explicit
corpus execution includes Jimmy vs. Negatron's Level 3c and compares every actual
placed actor clip, joint binding, inverse bind matrix and full influence list.
Tests preserve legacy defaults, duplicate-index handling, malformed declarations,
cancellation, cache byte identity, independent intervals/weights and rest-only
selection. Indexed alias tests do not relax the older indexless ambiguity checks.

| Receipt | Source | Result |
| --- | --- | --- |
| `LevelComposedAwtBuild05` / `Tests02` | `ef13330` | Build passed; 110/114 tests passed. Three new tests used an invalid empty presentation clip; one wrongly assumed legacy export contained no animation. |
| `LevelComposedAwtBuild06` / `Tests03` | `cd45cb5` | Build passed; 46/47 affected tests passed. The timed fixture now has a real two-frame flipbook. The remaining new corpus assertion wrongly assumed legacy export had no skins. |
| `LevelComposedAwtBuild07` / `Tests04` | `ad52814` | Build and 12/12 level-export tests passed, zero skips. Legacy retains rest-pose skins and OMT morph channels; it omits placed actor joint-animation tracks. |
| `LevelComposedWindowsBuild01` | `b4322b7` | Windows GUI Release passed; one new result-note style warning remained. |
| `LevelTimelineNative01` | `b4322b7` | Five actual native CLI captures exited successfully; all six pixel/negative-control checks passed. |
| `LevelComposedWindowsBuild02` | `c41f468` | Windows GUI Release passed after the result-note cleanup; 13 existing warnings, zero errors. |

The final portable build has 25 existing warnings and zero errors. Both new
slice warnings (alias conditional and GUI result-note nesting) are fixed. Older
unrelated diagnostics remain part of the quality milestone. All runs used the
maintained coordinator, default 4 GiB admission, isolated one-node compilation
and locked restore. Earlier admission timeouts remain historical evidence; they
no longer prevent verification of this slice. No check remains live.

The native receipt uses independent self-contained GLBs with two duplicate-named
clips over separate colored triangles. At absolute time 1.5 seconds, only source
clip 1 loops over its declared one-second interval. Its rendered pixels exactly
match an independently authored static pose at 0.5 seconds. An explicitly empty
selection exactly matches the static rest pose. Removing the declaration and
playing both clips changes the image; every image contains both triangles.
`pixel-comparison.json` records the pixel hashes and coverage. These are native
Direct3D12 captures, not browser or mocked renderer output. Peak memory was not
captured by this harness. The later `c41f468` change only rewrites the result
panel's note selection; it does not change the captured playback/renderer path.

Receipts and small synthetic fixtures are under canonical Shared's
`TestOutput/archive-waveform-20260914/`. No private corpus was copied or modified.
Actual Models/Levels GUI interaction, resizing/localization/source replacement,
full material/engine fidelity and platform/publish acceptance remain open. The
retained browser still rejects duplicate matrix labels. These focused results do
not complete application migration or the six-milestone program.

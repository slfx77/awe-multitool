# Levels export workflow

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
The result panel records the chosen policy and retained clip count.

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
still await the focused build and interaction checks below. Typed native source payloads
are not a lossless GLB archive; this output retains the supported presentation and
its explicit appearance/animation metadata.

Generated `aweMatrixAnimations` version 1 aliases additionally retain their
canonical `clip` source index. Native import uses it to distinguish equally named
placed clips, checking every redundant duration, standard association and track.
Older aliases without this field retain the existing unique-name and collision
checks. The retained browser ignores the added field but still rejects duplicate
matrix labels; this change does not establish browser parity for those cases.

Implementation **5d0c12c3211138bfe9aa221609b8ceaff719a1e3**; latest code/test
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

Those fixture corrections are **not yet verified**. `LevelComposedAwtBuild04`
timed out at the **4 GiB** admission gate before compilation; the initial `Build01`
did likewise. The next steps are the portable build, rerunning
`AweGltfTimelineMetadataTests` / `LevelComposedExportTests` with explicit corpus
cases enabled, and the Windows GUI build. Native GUI interaction, full
effect/engine fidelity and release/platform checks remain separate gates.
All receipts are under canonical Shared's `TestOutput/archive-waveform-20260914/`.

Native reopening implementation **9dd6e7b** additionally consumes the declared
timeline in Models and ordinary native capture, and generates/validates indexed
matrix aliases. Its new roundtrip/schema tests and Windows consumer build have
not run: available RAM remains below the maintained 4 GiB admission threshold.
Source is committed and reviewable in main AWE; `git diff --check` passed. No
Shared runtime or pin changed. The next focused test selection includes
`AweGlbTimelineReaderTests`, `AweGlbIndexedMatrixAliasTests`,
`SharedGltfMatrixExportTests`, `AweGltfTimelineMetadataTests`,
`LevelComposedExportTests`, `ModelPreviewPreparationTests` and the existing capture
policy tests. The indexless-name collision regression still checks the same
failure; its fixture explicitly removes the newly generated `clip` field so it
continues exercising the legacy format. Indexed collisions have separate tests.

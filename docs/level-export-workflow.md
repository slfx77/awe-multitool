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
clips together. Ordinary glTF players need not apply it, and importing the policy
into other viewers remains separate integration work. Typed native source payloads
are not a lossless GLB archive; this output retains the supported presentation and
its explicit appearance/animation metadata.

Implementation checkpoint: **5d0c12c3211138bfe9aa221609b8ceaff719a1e3**, unchanged
Shared pin **c35bceb4fdce9ec4a8c0217fd81117436e11aebd**. The main checkout contains
all source and tests; no submodule source was edited.

`LevelComposedAwtBuild01` timed out at the maintained **4 GiB** admission gate
before compilation started. It reports no compiler or test result. Portable
compilation, the focused operation/CLI/preparation/timeline tests (including the
available Level 3c corpus), and Windows GUI compilation are pending. The older
passing receipts above do not establish this new mode. Native GUI interaction,
full effect/engine fidelity and release/platform checks remain separate gates.

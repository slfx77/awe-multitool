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

Before the destination picker yields, the GUI captures the original source path,
scenario, exact prop ID and all-entry directory ordinal, collision/entity/editor
icon/sky choices, story progress, filename stem and overwrite setting. The entity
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

This route preserves the established interchange policy: additive effects use the
existing brightness-as-alpha approximation, rather than the preview's additive
blend behavior. Matrix animation keys remain in explicit versioned metadata;
complete playback requires a compatible consumer. Existing sky, billboard and
flipbook tags likewise do not guarantee equivalent behavior in ordinary glTF
viewers. Export does not imply native rendering or interchange fidelity acceptance.

Verification is pending for this implementation checkpoint. Exact committed source,
Shared pin, targeted operation/CLI tests, Windows build and GUI interaction results
will be recorded after execution. This increment does not complete Levels migration
or the broader application acceptance gates.

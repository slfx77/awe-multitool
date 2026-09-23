# Window workflow context

The persistent folder panes and Archive now receive their existing window's
workspace, localization, native pickers and status services through
`WindowWorkflowContext`.
Shared WinUI owns `WindowWorkflowServices`, including the stock picker setup and
explicit HWND ownership. `ExploreWorkspace` still owns AWE's source-opening policy;
`BrowserSession` and the shared catalog loader retain their existing ownership.

`MainWindow` binds the panes after XAML construction and before activation.
Binding does not scan, select a destination or recreate a view. First-`Loaded`
setup still initializes Audio/Textures search toolbars before source loading;
Models can join the same source load through its existing native parity route.
Audio and Textures subscribe and unsubscribe the exact injected display language.

Folder input pickers update Explore. Model input filters remain `.grn`, `.gr2`
and `.glb`; animation selection remains `.gr2`. Direct model opening retains its
existing pane-local catalog behavior. Export pickers only return destinations.
Canceled pickers do nothing, and late results are rejected when the pane or window
is closing. Retained status callbacks also reject writes after window retirement.

`UiText` is a thin facade over Shared's localization binding implementation.
Declarations made during XAML construction or before a label is parented wait on
that target until its actual window controller is available. Raw source values
cancel pending display bindings, including equal-value writes made through
`SetRaw`. Detached camera menus receive explicit ownership before first opening.
The retained model viewers borrow and unsubscribe the exact window language.
There is no remaining `MainWindow.Instance` or global `UiText.Language` fallback.

Archive retains its selected references and source lease before opening the
native export picker. The picker uses the actual window owner; cancellation and
shutdown reject late output before writing. Replacement of Explore's source does
not retarget the already prepared job. The native ASE presenter's diagnostic
callback also uses the injected owner and preserves both inspection and optional
trace failures if reporting the trace itself fails.

These changes do not complete workflow registration, shared panel composition,
viewer extraction, or release readiness. Existing browser-backed model and level
rendering remains until the corresponding native fidelity gates pass.

The scoped source review is in `validation/workflow-context-review-20260914.json`.
The subsequent global-removal and bootstrap review is in
`validation/window-localization-review-20260914.json`.
Build and desktop evidence must identify the committed application and Shared pin;
previous catalog/waveform receipts continue to apply to their original checkpoints.

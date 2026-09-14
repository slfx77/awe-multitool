# Window workflow context

The seven persistent folder panes now receive their existing window's workspace,
localization, native pickers and status services through `FolderWorkflowContext`.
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

The constructor-time `UiText` fallback remains, as do fallback bindings for newly
created detached labels. Archive's export picker, the retained model viewers and
the native presenter's reporting helper still have global dependencies. They are
subsequent extraction work; this checkpoint does not establish singleton-free UI,
complete workflow registration, shared panel composition or release readiness.

The scoped source review is in `validation/workflow-context-review-20260914.json`.
Build and desktop evidence must identify the committed application and Shared pin;
previous catalog/waveform receipts continue to apply to their original checkpoints.

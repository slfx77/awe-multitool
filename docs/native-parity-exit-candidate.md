# Native developer-route startup exit candidate

Status: **unvalidated source candidate** based on AWT `c08963cf985219653bd3ef3f82bbd8160db5b4d3`, retaining Shared `3566d8857a0809bc6e34c937dd502a365b4fa8da`. No SDK, portable test, native application, or GUI execution has run for this change. Build admission still requires at least 4 GiB of free physical memory. This narrow increment does not establish native parity or complete the application migration.

`--viewer-parity <fixture.ase> --report <fresh.jsonl>` is the existing explicit developer route. It remains outside normal command help. Normal GUI invocations, CLI commands, capture behavior, source ownership, and native-to-browser admission fallback retain their existing contracts.

The Windows route now records setup and initial fixture-load failure before requesting ordered `WindowLifetime.CloseAsync` cleanup. Partial trace, graphics, and presenter owners still reside in the window before subsequent construction can fail. The existing native-retirement predicate continues to defer window destruction when prerequisites remain retained. `GuiEntryPoint` returns the recorded outcome only after `Application.Start` returns; there is no process termination shortcut.

Secondary failures from the trace and the status/console reporter are caught independently only on this already-failed parity startup path. Each reporter is attempted even if the other fails. The window retains these secondary exceptions and attempts an independent standard-error diagnostic; failure of that last sink is also retained without escaping the loaded event. Resource cleanup is outside this containment, and the existing native fail-fast policy remains intact.

The initial fixture uses the same Models conversion and presentation code with failure propagation enabled only for that explicit initial request. Missing, malformed, unreadable, and empty fixtures reach startup cleanup after source leases and preview tasks unwind. Ordinary selection keeps its existing in-pane errors. Deliberate source replacement or window-close cancellation does not become a failed startup. Unsupported native admission still permits the documented browser fallback.

The initial Models request distinguishes its canceled source/selection token or superseded selection from an unrelated `OperationCanceledException`. Real cancellation remains benign; unrelated cancellation becomes an explicit startup failure. Ordinary selections retain their previous cancellation handling.

| Exit | Developer-route meaning |
| --- | --- |
| `0` | The interactive application ended without a recorded startup failure. This includes a browser fallback or cancellation; it does not establish successful native presentation. |
| `1` | Invalid route arguments or a portable executable's unsupported Windows requirement, as before; additionally, a caught Windows setup or initial fixture-load failure followed by ordered window closure. |
| Other nonzero | Existing unexpected runtime/fail-fast behavior. Native exceptions remain unhandled by default where they were unhandled before this change. |

An automated parity harness must independently bind the actual executable and source inputs, require admitted native preparation and acknowledged frames, verify the expected normalized-document/source identity, inspect camera and picking results, and require completed source/graphics retirement with a drained trace and no lost events or failures. Exit zero alone satisfies none of those checks. Pixel parity still requires matching visual evidence or supported native readback; generated JSON is insufficient.

Source review verified the route-only condition, per-invocation reset, closure ordering, cancellation branch, and default-false fixture propagation. `git diff --check` passes. No portable outcome class was introduced merely to test a Boolean: the changed behavior depends on the real WinUI application loop, loaded event, Models conversion, and mounted retirement, so the following native checks remain pending:

- Existing report or missing report directory: preserve existing files, emit the startup diagnostic, retire partial owners, and exit `1`.
- Failure of trace serialization, status reporting, or console reporting while handling startup failure: attempt independent diagnostics, retain secondary exceptions, complete ordered retirement, and exit `1` without a diagnostic exception escaping the loaded event.
- Missing, malformed, and empty initial ASE fixture: record the failure, release the conversion source lease, complete mounted retirement, drain the report, and exit `1`.
- Valid fixture: keep the session interactive, require independent actual native/frame evidence, and return `0` after ordinary close.
- Unadmitted rich fixture: preserve the browser fallback; do not count exit `0` as native acceptance.
- Close or replace the source during initial preparation: preserve cancellation and source retirement without a false startup failure.
- An unrelated cancellation from initial fixture preparation while its source/selection remains current: record startup failure and exit `1` after ordered retirement.
- Ordinary GUI load errors and existing portable/Windows CLI commands: retain their prior behavior and exit conventions.

The six historical browser/cache/native candidate receipts and the combined `c08963c` source manifest remain unchanged. The accompanying JSON records only this increment's four source files and its static-review limitations.

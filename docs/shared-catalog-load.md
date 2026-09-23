# Shared catalog-load adoption

AWE now uses `Slfx77.Multitool.Core.Browsing.BrowserSourceLoad` from the exact
Shared submodule commit `281c7ababbbcf8d6ae3a1b92e5488fd418a00f38`.
`App/Helpers/SharedFolderBinding.cs` already imports that namespace; removing its
application-local type makes all seven folder panes use the shared implementation.
Archive retains its existing explicit source binding.

The eight original catalog-load cases and their fixture moved to Shared Core
Tests without weakened assertions. Shared adds one canceled stale-request case
and strengthens cleanup joining. Its full suite passes 647 cases with six explicit
Windows symbolic-link skips at this pin. AWE's ordinary portable suite therefore
contains eight fewer cases; they remain maintained and executed in Shared.

This removes common source coordination, not game source interpretation. The
existing ExploreWorkspace/BrowserSession, current-snapshot admission, persistent
panes, synchronization context, direct model opening and preview lifetimes remain.
Workflow context injection and remaining singleton removal are later components.

Baseline AWE source: `8e0aadc8d4690b6257564651eedeb07504abeeb1`. The architecture
route map remains bound to that checkpoint. Current consumer builds and native
source-load checks are required after this adoption; shared test success alone
is not consumer acceptance. The existing program, original requirement IDs and
TB1-TB6 remain in scope. No original checkout, public remote or release changed.

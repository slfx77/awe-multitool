# Game setup

Game setup exposes the existing Jimmy Neutron: Boy Genius `fix` workflow through
a native pane and one registered portable operation. Its game folder, options,
supplied files and job are independent of Explore. Changing sources or panes does
not retarget or cancel an admitted job; closing the window cancels and drains it.

Choose the installed game directory, then preview changes or explicitly apply
them. Select restoration to put executable backups back and remove the installed
support files. Restoration always keeps `.orig` backups. A preview reports intent
and writes, replaces and removes nothing.

Restore removes the named launcher, configuration and component files even if
they were already present before setup or were later edited. Preview lists those
decisions before the user chooses to apply them; it does not change this existing
CLI removal policy.

The existing selection rules remain: no individual step flag means the complete
setup, while the disc-check and launcher flags narrow those steps. Explicitly
supplied DDrawCompat and JimmyHook files are still processed with narrowed steps.
Restoration takes precedence over setup choices. The wrapper and hook are optional
inputs supplied by the user; the operation does not download or bundle them.

The operation retains the existing patch-byte checks, x86 component validation
and replacement policy. Force allows an unknown executable hash and replacement
of existing support files, but never bypasses the required patch bytes or overwrites
an existing executable backup.

Both GUI and CLI execute `game.setup` through `AweOperations`. Native presentation
uses Shared layouts, jobs, localization and structured details. File actions are
ordered, and a failure stops further work while retaining earlier results and
changes. Cancellation occurs between complete file actions; it does not interrupt
a patch/backup pair or imply rollback. Dry-run outcomes remain separate from
confirmed writes.

CLI spelling, options, default selection, terminal text and failure exit code are
preserved. Two deliberate behavior improvements apply to both frontends:
cancellation is observed between files, and completed support-file results remain
visible if a later file in the same group fails.

Implemented at `fa58e03`, with test cleanup at `6b66823` and native presentation
fixes through `c19c72f`. The Shared pin remains
`9aefa5d3112c469d885a2f9b9a6b822c50418027`.

Verified September 25, 2026:

- All 36 setup, existing installer, CLI and capability-report cases pass at
  `fa58e03`. The 14 new operation/CLI cases pass again at `6b66823` after fixture
  cleanup; no cases failed or skipped.
- Portable Release passes at `6b66823` with 25 existing warnings and no errors.
- Windows GUI Release passes at `c19c72f` with 13 existing warnings, no errors
  and no new source diagnostics.

Canonical Shared receipts under `TestOutput/archive-waveform-20260914/` are
`GameSetupAwtBuild02`, `GameSetupAwtTests01`, `GameSetupAwtTests02`, and
`GameSetupWindowsBuild04`. Earlier receipts retain the corrected test analyzer,
native input-group XAML and redundant null-forgiving findings. Checks used locked
restore, isolated one-node compilation and default 4 GiB build admission.

Actual native interaction, keyboard/localization, input selection and shutdown
behavior remain separate acceptance work. Tests modify isolated temporary copies,
not installed games. This increment does not complete the wider migration or
release gates.

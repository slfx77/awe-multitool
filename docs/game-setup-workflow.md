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

Implementation is awaiting focused synthetic operation/CLI tests and portable and
Windows Release builds. Actual native interaction, keyboard/localization, input
selection and shutdown behavior remain separate acceptance work. Implementation
checks do not operate on an installed game.

# Original-asset operation candidate

This is an unvalidated application integration candidate based on
`5ebc0c1f6c0780274169bd2892eaa0c5f1db181d`. The accompanying JSON records the exact
Shared commit, source hashes, preserved callers, and review limits. No SDK restore,
build, tests, publish, or native application checks have run for this increment.

Both `archive-browse` and the Archive pane call `CabinetExportService.ExportAsync`.
That service now adapts the cabinet catalog entry to an executable operation in
Shared. `AweOperations` registers one stateless `OriginalAssetExportOperation`
under `asset.export-original` and dispatches the same request through the shared
typed registry. The application no longer contains a second implementation of
this service's copy, length check, SHA-256, temporary-file publication, directory
alias checks, or no-overwrite handling.

The original source stream is copied without media conversion. This matters for
formats whose original payload contains metadata or compressed audio: normalized
WAVE export is a separate operation and cannot preserve every original RIFF chunk.

| Contract | Application behavior retained |
| --- | --- |
| Identity | Exact catalog record reference, including duplicate authored names. |
| Output planning | The complete cabinet catalog determines sanitized relative paths, directory spelling, and collision suffixes before an export subset is selected. Shared validates that plan without choosing different names. |
| Result | Existing `CabinetExportResult` fields, original authored path, byte length, and lowercase SHA-256. CLI JSON and command registration are unchanged. |
| Existing output | Refuse existing case-equivalent files and linked descendants; publish through a temporary file without overwriting. Earlier successful outputs remain. |
| Ownership | GUI retains its captured browser lease; CLI owns its source through the command. Shared borrows that source and disposes the streams it opens. |
| Cancellation | The export token remains independent of source replacement or preview cancellation. |
| Failures | Existing callers continue their per-item reporting and exit conventions. Existing cabinet length/output diagnostics are retained in the extracted implementation. |

Two compatibility findings were corrected during review. A valid U+00A0-only
filename survives the cabinet planner and must also survive shared path validation.
Malformed IS7 unsigned lengths can become negative catalog lengths; the adapter
preserves their `NotSupportedException` classification so the CLI continues its
batch and emits all per-item JSON. That invalid-size check now runs before output
directory creation and destination-conflict checks. This deliberate validation
timing change avoids passing an invalid request to Shared; existing destination
files remain untouched. Three new, unrun application regression cases use a real
synthetic IS7 header, including a success/failure/success CLI batch and this
preflight behavior. The existing cabinet tests remain unchanged.

The private registry is populated once before either entry point uses it and is
not mutated during jobs. Capability discovery and the other media/recovery
operation migrations remain separate work. This increment does not remove their
application-owned implementations or claim complete GUI/CLI operation parity.

The shared copy loop has a 64 KiB buffer. Its directory checks also enumerate
existing names; their cost depends on directory contents and path depth.
`InstallShieldAssetSource` still materializes a bounded cabinet entry, up to its
existing 256 MiB stored/decoded limit, before returning a stream. Removing that
source allocation requires a separate reader change. The selected output root is
trusted as before; path checks do not establish protection against concurrent
replacement of directories by another filesystem writer.

The donor implementation retains its MIT attribution and license in Shared's
operation notices. No imported code is relicensed by this extraction. The
application's existing license and distributed dependencies remain unchanged.

The narrow source review checks the actual GUI and CLI call chains, their
unchanged regression fixture, source leases, output planner, and result mapping.
The JSON binds those checks and reviews the three new or changed application
methods' complexity. Source parsing is not compilation; the installed parser
does not fully recognize modern C# collection expressions.

Acceptance still requires a coordinated locked restore and ordinary application
build, the unchanged cabinet browsing tests and affected portable suite, Windows
and Linux CLI export checks, and native Archive interaction during source
replacement and cancellation. Required platform publishes and notice checks also
remain open. Build admission retains the 4 GiB free-memory requirement.

Earlier browser, cache, native, and combined-source receipts remain byte-for-byte
historical records. This increment does not apply their prior results to the
new source or Shared pin. The startup exit correction in its parent remains a
separate unvalidated native behavior change.

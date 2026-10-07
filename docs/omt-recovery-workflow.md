# Independent OMT recovery

Implemented September 25, 2026. AWE runtime `29ce23c155b97f21f9b39d9799d9434e72597266`
consumes unchanged Shared `43d07892e6e95da5f755eb09b8ebda07b04f9c11`.

Recovery > OMT carving has its own file/folder input, kind and duplicate/silence
options, destination, results and jobs. Scanning is read-only. It does not change
Explore's source or automatically open recovered output. Navigation and language
changes retain the pane and its jobs; window shutdown cancels and drains work
before closing retained files.

The native list and structured details show Wave, Canvas and Shape candidates,
source paths, offsets, lengths, free-block/gap provenance, duplicate/silence flags
and expected source failures. Search changes visibility only. Export selected
uses the retained selected occurrence; Export all includes candidates hidden by
search. Shape export preserves raw data and does not imply preview support.

Each nonempty successful scan retains its original file handle until replacement
or shutdown. Pathname replacement cannot retarget an admitted export. Results
borrow these handles; exports must drain before their owner retires. Empty and
failed sources close immediately. Memory retains findings and source handles,
not complete container payloads.

Native output planning preserves source-relative directories under the chosen
destination. Sanitized folder collisions receive distinct ordinal suffixes,
reserving natural names before suffixing. Selected/all exports use the same plan.
Existing matching output files are replaced, as stated beside the export controls.
Expected item failures retain successful outputs and expose original diagnostics.

Shared owns the browser layout, search projection, property presentation, owned
preparation, recoverable jobs, progress and staged raw/PNG writers. AWE owns OMT
interpretation and its occurrence/destination adapters. `CarveContainerScan` is
the common GUI/CLI per-container measurement/filter path. CLI `carve` retains its
names, options, filtering order, counts, flat output convention and failure
boundaries; the registry adds portable `archive.scan-recovered`.

Directory CLI recovery reserves the flat folder names for its complete captured
input list before opening containers. The first occurrence keeps its original
stem; later case-insensitive collisions use `~2`, `~3`, and so on, skipping stems
owned by other inputs. For example, two nested `bank.omt` files and `bank~2.omt`
produce `bank`, `bank~3`, and `bank~2`. This repairs silent cross-container
overwrites while preserving ordinary unique-stem paths and input/report order.
The CLI and native GUI reuse the same suffix reservation; their flat and relative
layouts remain distinct. Names belonging to skipped or empty inputs stay reserved.
Planning creates no output and does not open containers; list-only skips it.

## Validation

Receipts are in canonical Shared's existing
`TestOutput/archive-waveform-20260914/` directory.

| Receipt | Source | Result |
| --- | --- | --- |
| `RecoveryGuiAwtBuild02` | `c2b724c / 43d0789` | Portable Release passes, 25 existing warnings, zero errors |
| `RecoveryGuiAwtTests01` | `c2b724c / 43d0789` | 50 pass, zero fail; one explicit private-corpus case not run |
| `RecoveryGuiWindowsBuild04` | `29ce23c / 43d0789` | Windows GUI Release passes, 13 existing warnings, zero errors |

The 18 new cases cover filtering/accounting, read-only scans, missing/malformed
and unsupported inputs, retained-handle replacement, disposal, pre-cancellation,
relative output bytes and sanitized collisions. Existing CLI/carver/export and
capability tests also pass; existing carving compatibility assertions are unchanged.
Changes after `c2b724c` affect native presentation only; portable code/tests are
identical. All runs use locked restore, isolated single-node compilation and the
default 4 GiB admission gate.

Earlier receipts remain historical: the initial portable build at `c697730`
passed with six additional findings subsequently addressed; `WindowsBuild01`
at `59b51b4` failed on Grid.IsEnabled, repaired with a native ContentControl.
`WindowsBuild02` and `03` passed with additional presentation diagnostics repaired
at `29ce23c`. `CarveScanResult.Dispose` has a narrow S3877 exception: it attempts
all releases before reporting cleanup failures to its owner instead of hiding them.

Actual GUI interaction remains open because native desktop automation was
unavailable for this increment. Next checks are file/folder selection, scan and
export cancellation, pane switching with independent Explore playback/source
changes, search-hidden selection, source replacement, partial output failures,
keyboard access, resizing, language changes and window closure during work.
The explicit corpus case, current Linux/macOS checks, publishing and the wider
M1–M6/TB1–TB6 migration/release gates remain open.

# Shared preview scheduling and Models camera retention

The latest-result coordinator now lives in canonical Shared Core/Concurrency.
AWE's duplicate runtime and tests have been removed; the original regression
cases are maintained beside Shared's new lifetime cases. All six AWE consumers
(Archive, Audio, Gen4, Models, Scenes and Textures) instantiate that implementation.
Existing overlapping scans and caller-context preparation keep their behavior.

Textures selects one preparation slot. Superseded requests waiting for it do not
open sources or allocate pixels. The admitted preparation acquires the exact
source-generation lease, decodes on the thread pool, and releases the lease before
the shared job reports completion. Shutdown cancels and drains all admitted work,
including older work that ignores cancellation. Existing authored DDS mip
interpretation, full-resolution exports, viewport/channel preferences and source
replacement checks remain unchanged. This bounds concurrent decodes, not the
maximum size of one legitimate decoded image.

Models retains its native camera and mode while changing animation, collision
visibility or an explicit Granny clip. Retention requires the same model object
and source snapshot; an intermediate canceled recomposition retains the earlier
capture. Fresh source/model selections frame normally. Browser compatibility
fallback retains a camera only while that exact browser view still owns it.
Native-to-browser transitions frame normally. Old prepared exports become
unavailable immediately while the replacement prepares.

The extraction carries owned AWE source under the existing 0BSD terms. It adds no
codec, dependency, feature flag or copied application license. Source provenance
is in Shared's Core/Concurrency/NOTICE.md.

## Acceptance

Shared runtime is `b2417dddab087e3ff169720d4091893775be4afb`; the tested
checkpoint and exact application pin are `38addc60297df22649b21893d041abcfe2244bef`.
AWE portable code is tested at `aee1f07a77ff938648c5d384140fcf88eff779e6`;
GUI cleanup is tested at `b3b39f96b8aac3b7ac4e7d786e22ee5ecb928c50`.

Receipts are in canonical Shared's `TestOutput/archive-waveform-20260914/`:

| Run | Result and scope |
| --- | --- |
| `SharedLatestJobCoreBuild02` | Release passes; 45 existing warnings, none in the moved/new scheduler files. |
| `SharedLatestJobCoreTests01` | 22/22 migrated and new scheduler cases pass. |
| `SharedLatestJobAweBuild01` | Portable Release passes; 37 existing warnings, none in changed files. |
| `SharedLatestJobAweTests01` | 35/35 affected archive mip, texture mip/preparation and OMT lifetime cases pass. |
| `SharedLatestJobAweGui02` | Windows GUI Release passes with zero warnings/errors; six actual payload hashes retained. |

The first Shared build's four test-array warnings and GUI01's three async-disposal/
parameter-order warnings were repaired; their receipts remain. The final AWE
cleanup changes only GUI code, so its portable suite was not repeated. All
processes are terminal. No memory override, copies of payloads, backups or public
publication were used.

The GUI was compiled, not launched for this increment. Actual option-changing,
rapid cancellation, mip selection and window-close interaction remain separate
acceptance steps; compilation does not prove them. Broader engine/corpus fidelity,
other applications, release/platform checks and the complete six-milestone program
remain incomplete.

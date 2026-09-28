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

Implementation is committed before focused tests and the Windows GUI build.
Results and exact source/payload identities will be recorded here after execution.
Actual option-changing, rapid cancellation, mip selection and window-close GUI
interaction remain a separate acceptance step; compilation does not prove them.
The complete AWE migration and six-milestone program remain incomplete.

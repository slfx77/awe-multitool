# Granny 2 preview capability fallback

Runtime code: `2f3b9264970d66515f67d6979e9ae9c7f2b7a11c`. Test-only correction: `840d184e74ed642bcf7622f611adb8a95b378a02`. Shared gitlink remains `5260952a1d0fcb618a4e59be7aaa697581f77db3`.

`Gr2ModelAppearanceBuilder.PrepareCore` now catches `NotSupportedException` from native `Compose` only. It checks cancellation, copies the existing compatibility document, appends the exact exception message to `NativePreviewLimitations`, and retains the compatibility clips and computed frame count. The original prepared owner is unchanged. The concrete covered refusal is: “Granny 2 differing group/model placements require qualified native binding.”

Source preparation and native metadata capture remain outside this catch, as do native preparation publication and deferred encoding. `InvalidDataException`, arithmetic failures, and cancellation propagate. Direct `Build` and `Inspect` remain strict; supported native composition still publishes the typed Shared scene. Existing early limitation handling remains unchanged.

This restores preparation of the existing compatibility viewer content; it does not qualify original-runtime binding for differing model/group placements. It adds no placement correction or source-curve change. Typed raw-Granny-2 GLB/Blender export remains an open integration boundary at this pin; compatibility encoding is not evidence of native export fidelity. No actual GUI interaction, browser encoding, full export, or release validation is claimed here.

[AweGranny2CapabilityFallback01](../../Multitool.Shared/TestOutput/archive-waveform-20260914/AweGranny2CapabilityFallback01/result.json) completed both Full builds: app zero warnings/errors; tests 16 existing warnings, zero errors. Five new cases passed and two failed because the test compared distinct immutable `SceneTransformBasis` objects using reference equality; the reported node/matrix values matched. The prior 88 cases were not reached. The originally executed test blob SHA-256 was `ebb10ee3414c4cabc159f18245a8d2e395d999b19b9bf22d0161fa4334591fc4`.

The correction compares basis counts and each `NodeIndex`/`PostTransform`, checks independent mutable-list ownership, and preserves all other clip checks. [AweGranny2CapabilityFallback02](../../Multitool.Shared/TestOutput/archive-waveform-20260914/AweGranny2CapabilityFallback02/result.json) passes all **95 cases** (7 new, 87 prior source cases, and the retained four-slot appearance case), with zero failures/skips. Its Full test-only build has 16 existing warnings and zero errors or changed-file findings. The completed application build at `2f3b926` and all five Shared/vendored dependencies retain their exact hashes; runtime sources and restored graph inputs remain unchanged. Tests identify `840d184e`; the normal 4 GiB admission gate remains. No application or dependency rebuild was needed after the test-only correction.

All check processes are terminal. This is portable preparation/integration evidence; Windows GUI, browser encoding, native binding parity and final export acceptance remain outstanding.

## Scoped source and complexity review

Status: **source-reviewed**, limited to the callable entries below; no whole-file or repository quality claim. P identifies runtime source at `2f3b926`; T identifies corrected tests at `840d184e`. Hashes are SHA-256 of exact committed Git blob bytes, not normalized working-tree text.

| ID | File | Git blob | SHA-256 |
| --- | --- | --- | --- |
| P | [Gr2ModelAppearanceBuilder.cs](../src/AweMultitool/Core/Formats/Mesh/Sources/Gr2ModelAppearanceBuilder.cs) | `07a72768296fad659d81e4b4998ba33337b1d9c9` | `fb194bc68f592615aeb3f1d0d46184a367527ebbf0c2b062b4fae1205094e091` |
| T | [Gr2ModelPreparationFallbackTests.cs](../tests/AweMultitool.Tests/Core/Formats/Granny/Gr2ModelPreparationFallbackTests.cs) | `7d444e03878579354ee26e9129f25608c48781bb` | `ffe5e7ee9377b57a0de5124ead0172832d1b8ecb81832ba69fa484584d651ff3` |

Let C be clip count, T be total compatibility channel count, K be total compared channel samples/bases, and N be scene node count. Collection counts are constant-time; fixed-width scalar/matrix operations are constant-time. Preparation, decoding, metadata capture, composition, validation, copying, and deferred encoding retain their existing external costs and limits; they are not treated as constant-time operations.

| Source | Callable | Time / additional space and review boundary |
| --- | --- | --- |
| P | `PrepareCore` | Frame reduction O(C + T), O(1) live iterator state. Added catch/cancellation/append is O(1) plus existing legacy-copy and preparation-constructor costs. The owned compatibility copy scales with copied geometry, images, hierarchy, and clips; partial native allocations may coexist until collected. Five contained lambdas: three lazy frame selectors and two deferred browser encoders; selector bodies are constant-time or lazy enumeration construction, encoder bodies delegate existing copy/encoding work. |
| T | `PlacementRefusalRetainsCompatibilityPreparation` (2 cases) | Fixed synthetic fixture; bounded repeated preparation/copy/refusal calls plus `AssertClip`. One assertion lambda delegates the existing rig preparation. |
| T | `DirectNativeEntryPointsRetainRefusal` (2 cases) | Fixed fixture; one strict Build/Inspect call per case. Two lambdas: assertion action delegates that call; empty texture provider is O(1). |
| T | `CancellationIsNotConvertedToFallback` | Fixed fixture and two pre-canceled calls; two assertion lambdas. Cancellation must propagate without publishing fallback. |
| T | `NonfiniteSourceDataIsNotConvertedToFallback` | Fixed malformed fixture; one assertion lambda invokes preparation and expects the source error. |
| T | `QualifiedSourceStillPublishesNativeScene` | Fixed fixture; one preparation and O(N) node predicate scan, O(1) scan space. Its one predicate lambda is O(1). |
| T | `Model` | Delegates the existing fixed synthetic model fixture; bounded allocation, no corpus input. |
| T | `Animation` | Delegates the existing fixed synthetic clip fixture and parser; bounded allocation, no corpus input. |
| T | `AssertClip` | O(T + K) sequence comparisons, O(1) explicit loop state; assertion-library diagnostics/allocations are external. Checks copied compatibility content without asserting native topology or export equivalence. |

The new test class has five test methods, seven cases, three helpers, and seven contained lambdas. Fixture sizes are fixed, so test work is bounded; this is not a benchmark or a general parser-complexity review.

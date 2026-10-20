# Archive image retirement failures — source checkpoint

**SOURCE ONLY — UNBUILT / UNEXECUTED.** Base AWE source is 3fa18acc12a90e83691e6a74f4cb0ff2e047f3d2; exact Shared pin remains 3f35ea72f41c3da85a5e177b79feee786f32e930.

The Files/Archive multi-frame and mip preview owns its prepared file before its original source lease through ArchiveImagePreviewInput. Previously, a cancellation-callback error followed by owner-retirement failure lost the callback error because the owner await ran in a finally block.

RetireObservedAsync now captures the callback failure, drains every admitted read, and independently attempts ordered owner retirement. It passes a sole exception unchanged to the existing completion task, preserving identity and its throw stack. When both fail, ordinary await/catch receives an AggregateException containing the original cancellation failure followed by the original owner failure. The cancellation framework's own aggregate is preserved.

The prepublished retirement task, reentrant joining, closed read admission, read-fault normalization and prepared-file-before-source ownership are unchanged. Semaphore/CTS disposal still requires a clean attempt. Failure references are local to each attempt; successful explicit retry does not replay historical callback failures or completed prerequisites.

One new theory authors exactly three cases: callback-only, owner-only and combined failures. It reuses the existing owner/file/DDS fixtures, keeps an actual prepared-file read open while cancellation runs, verifies callback reentry joins the published task, and observes failures through an awaited task rather than Task.Exception. It checks zero early owner attempts, retained file/source on failed prerequisite cleanup, source-last release, successful explicit retry and no repeated callback/owner release. The five original test methods/six cases and existing DDS helper remain unchanged; the class now declares nine cases across six test methods.

The changed runtime callable is [RetireObservedAsync](../src/AweMultitool/Core/Operations/ArchiveImagePreviewInput.cs:121) at lines 121–148. The new test is [RetirementPreservesIndependentFailuresAndRetriesAfterHeldRead](../tests/AweMultitool.Tests/Core/Operations/ArchivePreviewMipTests.cs:161) at lines 161–299. The [scoped ledger](complexity/archive-image-retirement-failures-20261020.json) records exact raw source/callable hashes and byte ranges.

New runtime storage is constant: exception references and at most one two-element aggregate. Existing read/task, callback and remaining-prerequisite traversal is O(R + C + P); actual callback scheduling, codec/read completion, file retirement and source release remain external. The three small tests use 148-byte DDS inputs and bounded asynchronous waits; no timing, allocation or whole-process memory result is claimed.

Two C# files parse with zero tree-sitter ERROR/missing nodes, and focused source/API review found no concrete blocker. Syntax parsing is not compilation or execution. SDK/analyzer acceptance, all nine declared cases, source/payload binding, native GUI and release qualification remain unverified. Historical preview receipts retain their original source.

| Source | Raw SHA-256 |
| --- | --- |
| ArchiveImagePreviewInput.cs | d7f7f9d880d2c27363445caa77e0f6fc77a1504ed5007609be338f8c646a506e |
| ArchivePreviewMipTests.cs | 957685cca6e028bfda7facd8af9f2c5a516be5517e14589edb1939042d34dd48 |

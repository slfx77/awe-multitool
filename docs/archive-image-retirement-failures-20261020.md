# Archive image retirement failures — source checkpoint

**TEST ANALYZER CORRECTION — SOURCE ONLY / UNBUILT / UNEXECUTED.** Runtime source checkpoint b5e394bc584829caaafedb28e6ddf8105283e3c5 compiled in R1; exact Shared pin remains 3f35ea72f41c3da85a5e177b79feee786f32e930.

The Files/Archive multi-frame and mip preview owns its prepared file before its original source lease through ArchiveImagePreviewInput. Previously, a cancellation-callback error followed by owner-retirement failure lost the callback error because the owner await ran in a finally block.

RetireObservedAsync now captures the callback failure, drains every admitted read, and independently attempts ordered owner retirement. It passes a sole exception unchanged to the existing completion task, preserving identity and its throw stack. When both fail, ordinary await/catch receives an AggregateException containing the original cancellation failure followed by the original owner failure. The cancellation framework's own aggregate is preserved.

The prepublished retirement task, reentrant joining, closed read admission, read-fault normalization and prepared-file-before-source ownership are unchanged. Semaphore/CTS disposal still requires a clean attempt. Failure references are local to each attempt; successful explicit retry does not replay historical callback failures or completed prerequisites.

One new theory authors exactly three cases: callback-only, owner-only and combined failures. It reuses the existing owner/file/DDS fixtures, keeps an actual prepared-file read open while cancellation runs, verifies callback reentry joins the published task, and observes failures through an awaited task rather than Task.Exception. It checks zero early owner attempts, retained file/source on failed prerequisite cleanup, source-last release, successful explicit retry and no repeated callback/owner release. The five original test methods/six cases and existing DDS helper remain unchanged; the class now declares nine cases across six test methods.

The changed runtime callable is [RetireObservedAsync](../src/AweMultitool/Core/Operations/ArchiveImagePreviewInput.cs:121) at lines 121–148. The new test is [RetirementPreservesIndependentFailuresAndRetriesAfterHeldRead](../tests/AweMultitool.Tests/Core/Operations/ArchivePreviewMipTests.cs:161) at lines 161–300. The [scoped ledger](complexity/archive-image-retirement-failures-20261020.json) records exact raw source/callable hashes and byte ranges.

New runtime storage is constant: exception references and at most one two-element aggregate. Existing read/task, callback and remaining-prerequisite traversal is O(R + C + P); actual callback scheduling, codec/read completion, file retirement and source release remain external. The three small tests use 148-byte DDS inputs and bounded asynchronous waits; no timing, allocation or whole-process memory result is claimed.

R1 compiled the b5e394bc runtime with Full analyzers: 11 warnings, zero errors, 38.78 seconds and zero findings in the changed runtime document. The test build compiled with 25 warnings, zero errors and 59.40 seconds, but quality acceptance correctly rejected one S5034 and two CA1861 findings in the new theory. Neither tests nor binding ran. R1 and its external seal 767ccf5dce54bf53b18e0ac34704078a9b782e1f45324c7ab93949e881ecce7b remain unchanged.

The original inline conversion already consumed each returned ValueTask once; S5034 did not demonstrate a runtime ownership bug. The source correction makes that consumption explicit by storing the ValueTask before converting it once to Task, then uses that Task for later observations. Two ordered Assert.Collection calls replace the constant-array arguments. The nine cases, six methods, exception identity, held read and ordered ownership assertions remain unchanged. This corrected test source is unbuilt and unexecuted; the next qualification rebuilds only the test project, reusing the actual accepted R1 runtime and unchanged dependencies. Native GUI and release acceptance remain open; historical receipts retain their recorded source.

| Source | Raw SHA-256 |
| --- | --- |
| ArchiveImagePreviewInput.cs | d7f7f9d880d2c27363445caa77e0f6fc77a1504ed5007609be338f8c646a506e |
| ArchivePreviewMipTests.cs | ecd6d2af0303aeea86158160be26cd053cffc6a14c3f9f483098972f14955762 |

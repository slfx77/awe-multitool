# Model inspector and gallery retention — partial consumer acceptance

AWE **cfe84f8**, exact Shared **2ab6abe0** (canonical repair **f8d6795d**), now
preserves List scroll while changing outfit: **100% → 100%**, with unchanged
viewport and no compensating scroll. Independent export checks and active
thumbnail selection/outfit also pass. The unchanged eleven-check batch reaches
**4 passed / 1 failed / 6 unreached**: returning from thumbnails to List resets
scroll **100% → 0%**. The previous batch never reached that check, so this is not
a proven newly introduced regression. Whole-batch acceptance remains open.

The current Windows build passes **788 warnings / 0 errors in 4m51.89s**, with
**16 actual source/PDB bindings**. The three owned ScrollTrace S3358 sites are
no longer emitted; existing warning debt remains. No portable tests were repeated.
Default diagnostics were explicitly off. PID8040 closed normally, exit0, absent,
lease released, no forced termination or cleanup failures.

A separately coordinated, no-build trace run used the identical payload and
checker. It passes the first two checks, then an active-gallery UIA query fails
within check3, before any mode-return measurement: **2 passed / 1 failed / 8 unreached**. Its
73 bounded trace records do not diagnose mode return because that step was not
reached. PID53184 also closed normally with exit0/absence/released lease and no
forced termination or cleanup failures. Both original runs are retained; no test
predicate or tolerance was weakened. Future interaction checks will be batched.

- [List after outfit: scroll retained](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/actual-01/01-list-scroll-retained-after-outfit.png)
- [Selected outfit in thumbnails](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/actual-01/02-active-gallery-selected-outfit.png)
- [Default-off actual result](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/actual-01/result.json), [mode-return failure image](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/actual-01/failure-before-restoration.png), and [trace-run result](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/actual-02/result.json)
- [Current binding](../../Multitool.Shared/TestOutput/awe-gallery-provisional-extent-20261019/source-correspondence.json) and [hashed receipt](validation/model-inspector-retention-20261019.json)

Images show a rear-facing source rest/bind pose, selected outfit4 and five preview
warnings. They establish no portrait, idle/animation, engine-shading or saved-file
fidelity. Broader GUI, lifecycle, platform, quality/licensing and release gates stay open.

## Historical inspector and trace evidence

AWE `32cc51a5`, at exact Shared `83e74586`, retains the existing model inspector
target/workflow across same-model preview cancellation and recipe reload. Actual
source/row retirement still invalidates those details. This implements the
lifecycle change; it has **not repaired the outfit-change scroll defect**.

At that executed source, the Full Release portable build passed **15 warnings /
0 errors in 1m54.91s**; all **13 focused cases across eight methods** passed with
zero failures/skips. Windows passed **44 warnings / 0 errors in 1m57.72s**,
including a **new actionable S4275** in `SelectedRow.set`; it is not waived.
Actual PE/PDB correspondence covers 15 Windows documents plus three separate
portable/test/deployed occurrences, with the tested payload matched.

The first GUI attempt stopped before outfit selection because root supplied the
wrong expected label (`./outfit4_Model.GR2`). It provides no product scroll claim.
The corrected attempt kept the same script/predicates and produced **one pass,
one failure and nine unreached**: List scroll still moves from **100% to
91.94630872483222%**, with unchanged 80.92189500640205% viewport size and the same
selected `SB_Model` visible. No compensating scroll occurred. Its cleanup reports
**no failures**, unlike the earlier missing-selector result; this does not turn
the failed batch into a pass.

Root reviewed the actual corrected screenshot: outfit4 is visible on the same
rear-facing bind/rest model; the UI reports five warnings, 1296 triangles,
118 bones and 0 clips. This proves no idle/portrait, animation, engine-shading or
saved-export fidelity. PID 55404 closed normally with exit 0, absent process,
released coordinator lease and no forced termination. The peer window was
returned at 15:07; lifecycle closure is separate from GUI/resource acceptance.

The setter/M6 repair was committed as **`37678553`**, raw source `deec7729`,
review `ae2144c0`; root compared all 14 nonsetter callable bodies unchanged. It
was unbuilt at the initial report. Results above remain tied to `32cc51a5`; the
later Windows trace successor below verifies that S4275 was no longer emitted.

- [Corrected actual failure](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-02/result.json) and [screenshot](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-02/failure-before-restoration.png)
- [Input-error attempt](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-01/result.json), [focused cases](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/case-result.json) and [source correspondence](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/source-correspondence.json)
- [Normal closure](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/launch-01/launch-state.json) and [hashed component receipt](validation/model-inspector-retention-20261019.json)

Older gallery failures remain unchanged. Nine GUI checks, broader lifecycle and
fidelity, platform publishes, quality/licensing and release acceptance stay open.

The bounded observation successor **AWE `fdf9b15e` / Shared `1a2cad41`**, freeze
`2fd86458`, has now executed: Full Release Windows passed **791 warnings / 0
errors in 4m46.38s**, with **16 actual Windows source bindings**. No portable
cases were rerun; the original 13-case result remains historical. The build no
longer emitted the setter S4275, but introduced **three actionable, unwaived
S3358 warnings** in `ThumbnailGallery.ScrollTrace.cs` (line 92, columns 1494,
1569 and 1872).

The unchanged eleven-check GUI batch again reached **one pass, one failure and
nine unreached**, with **100% → 91.94630872483222%** scroll, unchanged viewport,
selected `SB_Model` still visible and zero cleanup failures. The **72 retained
trace records** identify the cause: sequence 38 captures offset **149** at
extent/viewport **781/632**; sequence 45 temporarily reports **769/632**, maximum
**137**. Sequence 47 consumes pending 149; sequence 48 clamps it to **137**,
clears the pending restore and gets `ChangeView=false`. At sequence 49 the
extent returns to **781**, maximum **149**, but offset stays **137**. This proves
the pending restore was consumed against a provisional extent. No Bring record
or external superseding invalidation appears in the critical **38–48** interval;
this makes no claim about BringIntoView elsewhere.

Both bounded output drains completed without errors or truncation. PID **33376**
closed normally with exit 0, absent process, released lease and no forced
termination; root returned the peer window before analysis. The Shared repair
is now source checkpoint `f8d6795d`, adopted through exact compatibility pin
`2ab6abe0` in this application checkpoint. It retains pending targets through
provisional extent contraction when viewport geometry is unchanged; real resizing
still permits clamping. It also flattens the three diagnostic ternaries. This
candidate is **unbuilt and unexecuted**. Diagnosis does **not** establish a repair,
passing GUI batch, idle/animation, engine or exported-file fidelity.
The initial CRLF source-only compatibility attempt remains historical.

- [Trace successor actual failure](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/scroll-observation/actual-01/result.json), [screenshot](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/scroll-observation/actual-01/failure-before-restoration.png) and [bounded trace](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/scroll-observation/launch-01/stderr.log)
- [Current Windows binding](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/scroll-observation/source-correspondence.json) and [normal closure / output-drain receipt](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/scroll-observation/launch-01/launch-state.json)

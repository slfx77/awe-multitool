# Model inspector retention — actual scroll failure remains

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

The subsequent setter/M6 repair is now committed as **`37678553`**, but remains
**unbuilt and unexecuted**. Its raw source is `deec7729`, review `ae2144c0`;
root compared all 14 nonsetter callable bodies unchanged. All build/test/GUI
results above belong to `32cc51a5`, not this successor. Verify the warning repair
and continue tracing actual scroll behavior before claiming consumer parity.

- [Corrected actual failure](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-02/result.json) and [screenshot](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-02/failure-before-restoration.png)
- [Input-error attempt](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/actual-01/result.json), [focused cases](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/case-result.json) and [source correspondence](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/source-correspondence.json)
- [Normal closure](../../Multitool.Shared/TestOutput/awe-model-inspector-retention-20261019/launch-01/launch-state.json) and [hashed component receipt](validation/model-inspector-retention-20261019.json)

Older gallery failures remain unchanged. Nine GUI checks, broader lifecycle and
fidelity, platform publishes, quality/licensing and release acceptance stay open.

A subsequent, still unexecuted observation candidate consumes exact Shared
`1a2cad4133ab0359ba56ab77ab9e18f811536e1e`. Its three canonical blobs add bounded,
opt-in scroll observations and their review; no scroll repair or portable change
is claimed. Fresh LF checkout bytes match canonical source. The original initial
CRLF review and source-only compatibility attempt remain historical.

# Narrow analyzer exceptions

These exceptions preserve intentional behavior. Each suppression surrounds only
the relevant expression; none disables analysis for a file or project.

| Rule | Location | Reason and limit |
| --- | --- | --- |
| S2292 | `CanvasGalleryItem.DisplayCatalog` | Public construction is init-only. Later catalog changes use `SetDisplayCatalog`, which refreshes captions and metadata. An auto-property would either prevent those updates or expose a setter that bypasses their notifications. |
| S6966 | `TexturesTab.LoadAsync` thumbnail drain | The UI resets source ownership and presentation without yielding. Workers must finish before `RetireSource` releases their input. Simply awaiting here permits selection/source events within that reset. Shared decoders do not depend on UI dispatch, but their drain still contributes synchronous latency; an asynchronous redesign must detach the complete old presentation and retain its exact owner first. |
| S1244 | `CaptureCommand` portrait option validation | Camera values are compared with exact CLI defaults, not approximate geometry. A tolerance would silently accept small camera overrides that are incompatible with portrait mode. |

The remaining GUI diagnostics recorded in `LevelComposedWindowsBuild02` were
addressed through explicit display branches, cancellation comments, concrete
private return types, an explicit tile snapshot method, removal of redundant
null suppression, and cancellation-token parameter ordering. These edits preserve
CLI and lifecycle behavior. Build evidence is recorded in Shared's working state;
this document does not establish complete analyzer or migration acceptance.

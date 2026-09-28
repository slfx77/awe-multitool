# Models filters and archive DDS mip previews

Current runtime **4f40ced1c4082bf64a533f94717dfed18acef6fe** consumes Shared
**b0bb283a423742e778ccc11375d6ac80a49e0701** through its exact submodule pin.
All application work is in the canonical AWE checkout.

## Implemented behavior

Models uses Shared's native Filters dropdown with ASE, Granny 1, Granny 2,
OMT shapes and GLB checkboxes. Counts include cached shapes in collapsed OMT
containers without reopening files. Search and type visibility share the existing
hierarchy projection in List and Thumbnail modes. Hiding a row does not change
its focused preview or checked export state. Live localization updates captions;
source retirement resets type choices. The implementation is a thin GUI adapter
in ModelsTab.Filters.cs, with no second filtering controller.

Archive/Files uses the existing shared image control to select authored DDS mip
levels. Channels, zoom and pan remain intact during a level change. A valid
multilevel image retains the materialized original and source lease; ordinary
images and top-only DDS previews release those prerequisites immediately.

One decoder runs at a time. Superseded requests cancel, stale results cannot
publish, and input retirement drains admitted reads before deleting the prepared
file and releasing the source. Failed owner release remains available for retry.
Malformed lower chains leave tolerant mip-0 pixels visible with a diagnostic;
a selected-level failure restores the displayed choice. Original-entry exports,
checks and thumbnail recipes remain independent of the preview level.

The same Shared pin also admits two-sided AuthoredFront skins in the native
renderer. Models/thumbnail/capture paths already use its material gate. There is
no application copy of the new culling behavior. Single-sided skin culling remains
unsupported; the source declaration is retained.

## Validation and limits

- Portable Release at **8c322a1** passes with 14 existing reported warnings and
  no changed-file warning. All **111** selected archive/image/native/capture
  cases pass, including six new authored-mip and lifetime cases.
- Windows GUI Release at **4f40ced** passes with **zero warnings and errors**.
  The intervening change is GUI-only: redundant null annotations and an explicit
  owner snapshot before cleanup mutates its set. Portable source is unchanged.
- Shared's runtime passes Release, 33 focused native cases, and actual GPU
  lighting/inspection checks from both sides with complete shutdown retirement.

Canonical Shared receipts are under TestOutput/archive-waveform-20260914:
NativeBrowserAweBuild02, NativeBrowserAweTests01 and NativeBrowserAweGui02.
The GUI receipt includes six actual payload hashes. Build01's test-overload and
analyzer failures, plus Gui01's three corrected warnings, remain as historical
receipts. No source edits were made while the corresponding builds ran.

The AWE GUI was compiled, not launched for this increment. Actual filter/mip
keyboard, language, resize and source-replacement interactions remain pending,
as do broader game/engine fidelity, clean recursive publish and platform gates.
This does not complete AWE migration or the six-milestone program.

# Source-alpha inspection in Scenes

Scenes now sends actual source-pixel coverage to Shared's native map inspector.
Transparent sprite pixels do not select their placement. Translucent contributors
remain selectable in front-to-back order; opaque pixels occlude placements behind
them. Clipped art retains its original source-pixel coordinates.

`SceneCompositor` captures immutable two-bit coverage from the same decoded RGBA
images used by composition. `SceneRasterCoverageCache` shares masks for repeated
art and caps unique coverage at 16 MiB per composition. Placements retain neither
the art library nor its mutable color buffers. Budget exhaustion retains an explicit
bounds fallback that does not claim exact pixels or hide known contributors.

`SceneMapPresentation` uses Shared `MapRasterInspection`; source generation,
catalog identity and original body ordinals remain the inspection identity.
Filtering/recomposition preserves that domain when its mapping is unchanged;
source replacement creates a new domain. Layer visibility, picking tolerance,
clipping and the 64-result bound use the shared implementation. Coverage fields
are excluded from existing serialized placement output. Composition and mask
capture observe cancellation.

## Verified checkpoint

Runtime application source **fa19b8b** (feature **c7d96b7**), Shared pin
**b288b597e0024f5e8d51e9db58854be357396102**:

- Portable Release: passes, 24 existing warnings, zero errors.
- Selected Scenes, scene-map presentation, Mesh, Granny and model-export cases:
  **1,450 passed, zero failed, 132 explicit corpus cases excluded**.
- Windows GUI Release: passes, zero warnings and errors.

The eight new adapter cases use independently encoded tiny TGA inputs through
real art decoding and composition. They cover alpha/occlusion, repeated art and
occurrences, clipping, source replacement, disposal, fallback, JSON shape, bounded
mask admission and cancellation. Existing scene/model assertions remain intact.

Receipts are `RasterMapAweBuild02`, `RasterMapAweTests01` and `RasterMapAweGui01`
in canonical Shared's `TestOutput/archive-waveform-20260914/`. Checks used the
normal 4 GiB gate, isolated compilation, one node and existing restore assets.
Shared's separate model/clock checkpoint passes all 444 selected Models cases.

Native interaction, the excluded corpus cases, clean restore/publish and other
platform acceptance remain open. No desktop input occurred in this slice.

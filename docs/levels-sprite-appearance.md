# Direct Levels sprite appearance

Composed Levels build resolved sprite quads, materials, images and placements directly in Shared scene types. The public legacy assembly and export route remains available. Entity visibility, canvas lookup, tint, alpha classification, aspect ratio and placement continue to use the existing game rules.

`LevelSpriteSceneBuilder` collects one complete sprite document for `LevelSceneComposition`. Equal database/chunk/tint recipes reuse their original quad; different recipes retain independent images even when labels match. Images use the existing bounded `ModelAppearanceImages` registry. Sprite samplers retain repeat wrapping on both axes, and billboards retain the centered +Z-facing quad with axial +Y facing.

All eight atom frames remain in the same document, with one group per placed pickup and the authored `16384f / 20f` millisecond period. The existing `AweFlipbookPlayback` supplies the presentation clock; Shared presentation admission rejects incomplete groups. Composition scopes group identities without changing frame numbers or periods. No legacy sprite document or whole-scene adaptation is involved.

Granny level templates now read through `SourceFileRead` with `GrannyModelLoader.MaximumSourceBytes` and the preparation cancellation token. Existing game path and texture resolution are unchanged; oversized encoded inputs are refused before allocation.

Focused tests compare direct sprites with legacy appearance and camera-facing transforms, exercise recipe sharing and equal image labels, retain exact flipbook boundaries and reverse seeks, reject incomplete groups, and verify image ownership and cancellation. Build and test execution belongs to the coordinated validation checkpoint.

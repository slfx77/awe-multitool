namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Captures source interpretation and preparation choices independently of mutable browser rows.</summary>
/// <param name="Source">The exact reader selected by existing source detection.</param>
/// <param name="Path">The model or selected ASE animation path, retained without normalization.</param>
/// <param name="DisplayName">The model label used by the existing reader.</param>
/// <param name="ChunkId">The OMT shape occurrence, or -1 for a standalone source.</param>
/// <param name="IncludeCollision">Whether the selected OMT shape includes collision geometry.</param>
/// <param name="AnimateOwnAnimation">Whether the selected Granny file uses its own animation clips.</param>
/// <param name="AnimationPath">An explicitly selected same-generation Granny animation, never inferred from nearby files.</param>
/// <param name="PrepareNativeGlb">Whether direct GLB bytes also need shared scene import; false preserves raw batch export.</param>
/// <param name="OmtDirectoryOrdinal">An exact all-entry OMT directory position; null preserves the legacy first-ID selection policy.</param>
/// <param name="IsCharacter">An explicitly qualified character role for full-model artwork framing; unknown sources remain props.</param>
/// <param name="BfbbOutfitSource">One explicit source-relative outfit selection, or null; thumbnail preparation must use its retained source catalog.</param>
/// <param name="BfbbOutfitOccurrence">The optional exact outfit occurrence, retained independently from its authored path.</param>
/// <param name="ExplicitBindPose">An explicit animation opt-out; false leaves source-qualified default thumbnail selection available.</param>
public sealed record ModelPreviewRequest(ModelSource Source, string Path, string DisplayName,
    int ChunkId = -1, bool IncludeCollision = false, bool AnimateOwnAnimation = false,
    string? AnimationPath = null, bool PrepareNativeGlb = true, int? OmtDirectoryOrdinal = null,
    bool IsCharacter = false, string? BfbbOutfitSource = null, string? BfbbOutfitOccurrence = null,
    bool ExplicitBindPose = false);

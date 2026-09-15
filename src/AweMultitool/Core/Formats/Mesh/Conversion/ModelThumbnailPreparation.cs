using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Owns a prepared model and the digest of the exact primary and companion reads that produced it.</summary>
/// <param name="Model">Complete prepared content, independent of the retired file resolvers.</param>
/// <param name="ContentHash">Owned digest, or null when the bounded identity profile was exceeded.</param>
/// <param name="IdleBinding">Verified engine registration for this exact source's sole self-contained animation, or null.</param>
internal sealed record ModelThumbnailPreparation(ModelPreviewPreparation Model, byte[]? ContentHash,
    GamAnimationBinding? IdleBinding = null)
{
    /// <summary>Gets the exact single clip selected by the idle adapter, or null for the existing authored rest fallback.</summary>
    internal int? CaptureClipIndex => IdleBinding is null ? null : 0;
}

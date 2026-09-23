using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Owns a prepared model and the digest of the exact primary and companion reads that produced it.</summary>
/// <param name="Model">Complete prepared content, independent of the retired file resolvers.</param>
/// <param name="ContentHash">Owned digest, or null when the bounded identity profile was exceeded.</param>
/// <param name="IdleBinding">Verified source registration for the prepared external idle, or null for source rest artwork.</param>
/// <param name="UnavailableIdlePath">A registered automatic clip that could not be prepared; the original model remains usable.</param>
internal sealed record ModelThumbnailPreparation(ModelPreviewPreparation Model, byte[]? ContentHash,
    GamAnimationBinding? IdleBinding = null, string? UnavailableIdlePath = null);

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Owns a prepared model and the digest of the exact primary and companion reads that produced it.</summary>
/// <param name="Model">Complete prepared content, independent of the retired file resolvers.</param>
/// <param name="ContentHash">Owned digest, or null when the bounded identity profile was exceeded.</param>
internal sealed record ModelThumbnailPreparation(ModelPreviewPreparation Model, byte[]? ContentHash);

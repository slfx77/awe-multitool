using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

public sealed class ModelTexture
{
    public required string Name { get; init; }

    /// <summary>Already-encoded PNG. Nothing downstream sees raw pixels.</summary>
    public required byte[] PngBytes { get; init; }

    /// <summary>Authored lower mip levels in source order; the existing PNG remains level zero and extraction's output.</summary>
    public IReadOnlyList<SceneImageMipLevel> MipLevels { get; init; } = [];

    /// <summary>Source chunk id, used to deduplicate textures shared across materials.</summary>
    public int SourceChunkId { get; init; } = -1;

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>
    ///     Whether the decoded image contains any pixel that is not fully opaque. This is what tells a
    ///     material it needs alpha testing.
    /// </summary>
    public bool HasTransparency { get; init; }

    /// <summary>
    ///     Whether any pixel's alpha is strictly between 0 and 255.
    /// </summary>
    /// <remarks>
    ///     False for every OMT canvas by construction — the container stores a colour key, so the
    ///     decoder emits 0 or 255 and nothing between — and that is why alpha testing was always the
    ///     right mode for the first two generations. The later games ship loose Targas with real alpha
    ///     ramps, and a soft edge run through a mask gets a hard cutoff at half opacity, which turns
    ///     every feathered edge jagged. A texture that says so here gets blended instead.
    /// </remarks>
    public bool HasSoftAlpha { get; init; }
}

using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

public sealed class RenderMaterial
{
    public required string Name { get; init; }

    public Vector4 BaseColor { get; set; } = Vector4.One;

    public int? TextureIndex { get; set; }

    public ModelAlphaMode AlphaMode { get; set; } = ModelAlphaMode.Opaque;

    public float AlphaCutoff { get; set; } = 0.5f;

    public bool DoubleSided { get; set; }

    /// <summary>
    ///     Whether the texture should tile. False clamps it to its edges.
    /// </summary>
    /// <remarks>
    ///     Set from the geometry rather than assumed: a UV island lying flush against the edge of its
    ///     sheet pulls in the opposite edge under bilinear filtering, which shows up as a stripe of the
    ///     wrong colour along a border. Clamping everything is equally wrong — plenty of surfaces here
    ///     genuinely tile, reaching a <c>u</c> of 34.
    /// </remarks>
    public bool RepeatTexture { get; set; } = true;

    /// <summary>
    ///     Whether to emit an unlit material. These are fixed-function-era surfaces whose colour is
    ///     already baked, so unlit is usually closer to the original than a PBR response.
    /// </summary>
    public bool Unlit { get; set; } = true;
}
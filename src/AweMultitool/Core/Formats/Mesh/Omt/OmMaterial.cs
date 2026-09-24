using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>A parsed <c>3DMa</c> chunk.</summary>
public sealed class OmMaterial
{
    public required string Name { get; init; }

    public int Version { get; init; }

    /// <summary>Material sub-type: 0 = flat color, 1 = lit, 2 = lit with an optional texture.</summary>
    public int MaterialType { get; init; }

    /// <summary>
    ///     Opacity, 0..1. The stored field is the inverse — the runtime computes the diffuse alpha as
    ///     <c>1 - alphaChannel</c> — so this is already converted.
    /// </summary>
    public float Alpha { get; init; } = 1f;

    public Vector3 Diffuse { get; init; } = Vector3.One;

    public Vector3 Emission { get; init; }

    public Vector3 Specular { get; init; }

    public Vector3 Ambient { get; init; }

    public bool Gouraud { get; init; }

    /// <summary>Chunk id of the <c>Canv</c> texture, or -1 when the material is untextured.</summary>
    public int TextureChunkId { get; init; } = -1;

    public int BytesConsumed { get; init; }

    /// <summary>Original supported source fields, populated only by the opt-in source-preserving parser.</summary>
    /// <remarks>The ordinary preview properties keep their existing interpretation and defaults.</remarks>
    public OmMaterialSource? Source { get; init; }
}

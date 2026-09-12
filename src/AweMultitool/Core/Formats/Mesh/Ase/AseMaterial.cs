using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>A material, possibly a multi-material with sub-materials selected per face.</summary>
public sealed class AseMaterial
{
    public required string Name { get; init; }

    public Vector3 Diffuse { get; init; } = Vector3.One;

    /// <summary>0 is opaque, 1 fully transparent — Max's convention, the inverse of glTF alpha.</summary>
    public float Transparency { get; init; }

    /// <summary>The artist's absolute path to the diffuse bitmap, or <see langword="null" />.</summary>
    public string? DiffuseBitmap { get; init; }

    public IReadOnlyList<AseMaterial> SubMaterials { get; init; } = [];

    /// <summary>Picks the sub-material a face's <c>MTLID</c> selects, falling back to this one.</summary>
    public AseMaterial Resolve(int materialId)
    {
        return SubMaterials.Count == 0 || (uint)materialId >= (uint)SubMaterials.Count
            ? this
            : SubMaterials[materialId];
    }
}
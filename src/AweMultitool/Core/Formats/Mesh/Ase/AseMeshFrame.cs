using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     One mesh snapshot. A geometry object with several of these is animated: the frames share a
///     topology and differ only in vertex positions.
/// </summary>
public sealed class AseMeshFrame
{
    /// <summary>Max tick count. There are 4,800 ticks to the second in every file in this game.</summary>
    public int TimeValue { get; init; }

    public required Vector3[] Vertices { get; init; }

    public required AseFace[] Faces { get; init; }

    /// <summary>Texture coordinates, empty when the object is untextured.</summary>
    public required Vector2[] TexCoords { get; init; }

    /// <summary>Per-face texture-coordinate indices, empty when the object is untextured.</summary>
    public required AseTextureFace[] TexFaces { get; init; }

    /// <summary>
    ///     Per-corner normals, three to a face, in face order. Empty when the mesh carries none.
    /// </summary>
    public required Vector3[] CornerNormals { get; init; }
}
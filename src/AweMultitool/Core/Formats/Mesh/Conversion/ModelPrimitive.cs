using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

public sealed class ModelPrimitive
{
    public required string Name { get; init; }

    public int MaterialIndex { get; init; } = -1;

    public required ModelVertex[] Vertices { get; init; }

    public required int[] Indices { get; init; }

    /// <summary>
    ///     Per-vertex skin bindings running parallel to <see cref="Vertices" />, or <see langword="null" />
    ///     for rigid geometry. It is a separate array rather than fields on <see cref="ModelVertex" /> so
    ///     that the morph-only pipeline that fills the vertex never has to know skinning exists.
    /// </summary>
    public IReadOnlyList<ModelVertexSkin>? VertexSkin { get; init; }

    /// <summary>Original Granny 2 byte influences retained separately from the legacy normalized skin projection.</summary>
    /// <remarks>Native source composition consumes these immutable rows; legacy copies continue using <see cref="VertexSkin" />.</remarks>
    internal ModelGranny2SkinSource? Granny2SkinSource { get; init; }

    /// <summary>
    ///     Vertex position deltas from the rest pose, one array per animation frame after the first.
    ///     Each inner array runs parallel to <see cref="Vertices" />.
    /// </summary>
    /// <remarks>
    ///     This is how the game's characters animate: no skeleton, just whole-mesh snapshots per
    ///     keyframe. glTF calls them morph targets and stores them as deltas, so the rest pose is
    ///     frame 0 and every later frame becomes one target.
    /// </remarks>
    public IReadOnlyList<Vector3[]> MorphTargets { get; init; } = [];

    /// <summary>Optional object-shaped source provenance retained by the shared scene adapter.</summary>
    /// <remarks>The legacy game-specific GLB writer does not yet copy this metadata.</remarks>
    public string? ExtrasJson { get; init; }

    public int TriangleCount => Indices.Length / 3;
}

using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>A node in the scene: a named object with a transform and one frame per keyframe.</summary>
public sealed class AseGeometryObject
{
    public required string Name { get; init; }

    /// <summary>Index into <see cref="AseScene.Materials" />, or -1.</summary>
    public int MaterialRef { get; init; } = -1;

    /// <summary>
    ///     The node transform, for reference only.
    /// </summary>
    /// <remarks>
    ///     3ds Max writes <c>*MESH_VERTEX</c> in world coordinates, so applying this would place the
    ///     object twice.
    /// </remarks>
    public Matrix4x4 NodeTransform { get; init; } = Matrix4x4.Identity;

    public required IReadOnlyList<AseMeshFrame> Frames { get; init; }

    public bool IsAnimated => Frames.Count > 1;
}
namespace AweMultitool.Core.Formats.Mesh.Conversion;

public sealed class ModelMesh
{
    public required string Name { get; init; }

    public List<ModelPrimitive> Primitives { get; } = [];

    /// <summary>
    ///     Timing for this mesh's own morph targets, when it brought its own.
    /// </summary>
    /// <remarks>
    ///     A single-mesh document is described by <see cref="LegacyModelDocument.Animation" />, but a level
    ///     merges many animated props that each keep their own clip — the school flag waves at its own
    ///     rate, not the fan's. Carrying the times per mesh is what lets them all play together.
    /// </remarks>
    public IReadOnlyList<float>? FrameTimes { get; set; }
}
namespace AweMultitool.Core.Operations;

/// <summary>Reports level assembly without retaining source readers, geometry, textures or animation buffers.</summary>
/// <param name="ShapeCount">The original shape count for a whole level, or one for an exact prop.</param>
/// <param name="MaterialCount">The prepared material count.</param>
/// <param name="TextureCount">The prepared texture count.</param>
/// <param name="TriangleCount">The assembly's triangle count before writer admission.</param>
/// <param name="EntityCount">The entity population declared by the selected scenario.</param>
/// <param name="SpriteCount">The sprites placed by the captured options.</param>
/// <param name="MeshCount">The entity meshes placed, or one for an individual prop.</param>
/// <param name="SkyContainer">The selected sky container, or null when none was assembled.</param>
/// <param name="Warnings">The independently retained assembly diagnostics, in their original order.</param>
internal sealed record LevelExportSummary(
    int ShapeCount,
    int MaterialCount,
    int TextureCount,
    int TriangleCount,
    int EntityCount,
    int SpriteCount,
    int MeshCount,
    string? SkyContainer,
    IReadOnlyList<string> Warnings)
{
    /// <summary>The measured composed-scene clip count, without claiming simultaneous playback in ordinary glTF viewers.</summary>
    /// <remarks>Populated only when PreserveScene is requested. The legacy route does not measure this value;
    /// its default zero must not be displayed as an exported animation count.</remarks>
    public int AnimationCount { get; init; }
}

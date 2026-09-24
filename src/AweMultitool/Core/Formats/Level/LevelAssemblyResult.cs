using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Outcome of assembling one level, including what could not be resolved.</summary>
public sealed class LevelAssemblyResult
{
    public required LegacyModelDocument Document { get; init; }

    /// <summary>The explicit scenario that supplied the entity population, when any.</summary>
    public LevelScenario? Scenario { get; init; }

    /// <summary>The entity file that was found, or <see langword="null" /> if the level has none.</summary>
    public string? EntityFilePath { get; init; }

    /// <summary>Objects declared by the entity file.</summary>
    public int EntityCount { get; init; }

    /// <summary>Sprite billboards actually placed.</summary>
    public int SpriteCount { get; init; }

    /// <summary>Entity 3D bodies actually placed.</summary>
    public int MeshCount { get; init; }

    /// <summary>The sky container merged in, or <see langword="null" /> for an interior.</summary>
    public string? SkyContainer { get; init; }

    /// <summary>Non-fatal problems: a missing sprite database, an index with no chunk behind it.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
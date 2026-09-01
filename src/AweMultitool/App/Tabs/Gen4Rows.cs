using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool;

/// <summary>One generation-4 level file in the grid browser.</summary>
internal sealed record Gen4LevelEntry
{
    public required string Path { get; init; }

    public required string RelativePath { get; init; }

    public required string DisplayName { get; init; }

    public required int ObjectCount { get; init; }

    public required int PropertyCount { get; init; }

    public required bool HasWalkGrid { get; init; }
}

internal sealed class Gen4LevelRow : ListRow
{
    public required Gen4LevelEntry Entry { get; init; }
}

/// <summary>One selected level's parsed data and UI-ready walk-grid pixels.</summary>
internal sealed record Gen4LevelRender(
    Gen4LevelEntry Entry,
    LevelDocument Document,
    Gen4WalkGridRender Grid,
    byte[] PremultipliedBgra);

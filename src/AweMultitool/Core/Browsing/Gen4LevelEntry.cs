namespace AweMultitool.Core.Browsing;

/// <summary>One original generation-four level occurrence and its parsed catalog metadata.</summary>
public sealed record Gen4LevelEntry
{
    /// <summary>The original level source used for preview and export.</summary>
    public required string Path { get; init; }

    /// <summary>The original path relative to the opened installation.</summary>
    public required string RelativePath { get; init; }

    /// <summary>The established area and filename label shown by the grid browser.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The number of objects whose complete class tails could be walked.</summary>
    public required int ObjectCount { get; init; }

    /// <summary>The total authored properties in those parsed objects, including duplicate keys.</summary>
    public required int PropertyCount { get; init; }

    /// <summary>Whether an exactly aligned walk grid contains at least one marked cell.</summary>
    public required bool HasWalkGrid { get; init; }

    /// <summary>Whether the file supplies every cell, including complete grids with no marked cells.</summary>
    internal bool HasCompleteWalkGrid { get; init; }
}

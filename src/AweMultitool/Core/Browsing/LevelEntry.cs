using AweMultitool.Core.Formats.Level;

namespace AweMultitool;

/// <summary>One entry in the container list: a whole level or sky, or a single prop out of a kit.</summary>
public sealed class LevelEntry
{
    /// <summary>The original geometry container path used for preview and export.</summary>
    public required string Path { get; init; }

    /// <summary>The scenario, sky or individual prop label shown in the catalog.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The existing shape, texture or source-container description.</summary>
    public required string Summary { get; init; }

    /// <summary>The number of shapes represented by this row.</summary>
    public int ShapeCount { get; init; }

    /// <summary>The assembly and presentation behavior belonging to this row.</summary>
    public ContainerKind Kind { get; init; }

    /// <summary>The explicit entity population for a level entry; null for props and skies.</summary>
    public LevelScenario? Scenario { get; init; }

    /// <summary>The chunk id of the one shape to draw, or -1 for the whole container.</summary>
    public int ShapeId { get; init; } = -1;

    /// <summary>The prop's zero-based position in the complete original OMT directory, including nonshape entries; null for levels and skies.</summary>
    public int? ShapeOrdinal { get; init; }

    /// <summary>Heading this entry sits under in the grouped list.</summary>
    public string Group => Kind switch
    {
        ContainerKind.Prop => "Props",
        ContainerKind.Sky => "Skies",
        _ => "Levels"
    };
}

namespace AweMultitool;

/// <summary>An OMT container, whose shapes appear beneath it when expanded.</summary>
public sealed class ContainerEntry : ContainerRow
{
    /// <summary>Gets the exact OMT path whose shapes are expanded on demand.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the shape count observed during the current source scan.</summary>
    public required int ShapeCount { get; init; }

    /// <summary>Built on first expansion; a level container can hold hundreds of shapes.</summary>
    internal List<ModelEntry>? CachedChildren { get; set; }

    /// <summary>A container with no shapes has nothing to expand into.</summary>
    public override int ChildCount => ShapeCount;
}


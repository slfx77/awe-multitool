namespace AweMultitool;

/// <summary>An OMT container, whose shapes appear beneath it when expanded.</summary>
public sealed class ContainerEntry : ContainerRow
{
    /// <summary>Gets the exact OMT path whose directory metadata supplied the cached shape rows.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the shape count observed during the current source scan.</summary>
    public required int ShapeCount { get; init; }

    /// <summary>Shape rows captured during the initial directory scan, without decoding their payloads.</summary>
    internal IReadOnlyList<ModelEntry> CachedChildren { get; init; } = [];

    /// <summary>A container with no shapes has nothing to expand into.</summary>
    public override int ChildCount => ShapeCount;
}


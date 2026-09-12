namespace AweMultitool.Core.Formats.Scene;

/// <summary>Which parts of a scene to draw.</summary>
/// <remarks>
///     Body selection is keyed by the source record offset rather than by art name: a scene can place
///     the same named canvas more than once, and each placement is an independent layer. A
///     <see langword="null" /> <see cref="IncludedBodyOffsets" /> includes every body; an empty set includes
///     none.
/// </remarks>
public sealed record SceneCompositorOptions
{
    public SceneDepthOrder DepthOrder { get; init; } = SceneDepthOrder.LargestInFront;

    public bool IncludeBackground { get; init; } = true;

    public IReadOnlySet<int>? IncludedBodyOffsets { get; init; }
}
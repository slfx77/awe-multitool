using AweMultitool.Core.Formats.Scene;

namespace AweMultitool;

/// <summary>One scene in the Scenes tab's file list.</summary>
internal sealed class SceneFileRow : ListRow
{
    public required SceneEntry Entry { get; init; }
}

/// <summary>
/// Everything one composited room contributes to the preview and details panes, carried back from the
/// background render in a single object so <see cref="LatestOnlyJob"/> can drop a superseded one whole.
/// </summary>
internal sealed record SceneRender(
    SceneEntry Entry,
    SceneDocument Document,
    SceneComposite Composite,
    IReadOnlyList<string> Missing,
    int CanvasCount);

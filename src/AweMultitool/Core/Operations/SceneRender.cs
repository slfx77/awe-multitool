using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>Portable scene pixels and details retained together with their source occurrence and frozen render options.</summary>
/// <remarks>The preparing caller owns Document. Prepared exports borrow only composed pixels and never take document ownership.</remarks>
internal sealed record SceneRender(
    SceneEntry Entry,
    string Root,
    SceneDocument Document,
    SceneComposite Composite,
    IReadOnlyList<string> Missing,
    int CanvasCount,
    SceneCompositorOptions Options);

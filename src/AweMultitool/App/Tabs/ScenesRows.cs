using AweMultitool.Core.Formats.Scene;

namespace AweMultitool;

/// <summary>One scene in the Scenes tab's file list.</summary>
internal sealed class SceneFileRow : ListRow
{
    public required SceneEntry Entry { get; init; }
}

/// <summary>One independently selectable <c>2DOB</c> layer in a scene.</summary>
public sealed class SceneLayerRow : ListRow
{
    private bool _isIncluded = true;

    public required SceneBody Body { get; init; }

    /// <summary>
    ///     Stable identity within the source scene. Art names are not identities: one name can occur in
    ///     several records at different positions.
    /// </summary>
    public int RecordOffset => Body.Record.Offset;

    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (_isIncluded == value)
            {
                return;
            }

            _isIncluded = value;
            OnPropertyChanged();
        }
    }
}

/// <summary>
///     Everything one composited room contributes to the preview and details panes, carried back from the
///     background render in a single object so <see cref="LatestOnlyJob" /> can drop a superseded one whole.
/// </summary>
internal sealed record SceneRender(
    SceneEntry Entry,
    SceneDocument Document,
    SceneComposite Composite,
    IReadOnlyList<string> Missing,
    int CanvasCount,
    SceneCompositorOptions Options);
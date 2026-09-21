using AweMultitool.Core.Formats.Scene;

namespace AweMultitool;

/// <summary>One independently selectable <c>2DOB</c> layer in a scene.</summary>
public sealed class SceneLayerRow : ListRow
{
    private bool _isIncluded = true;

    /// <summary>The original placed body and its authored scene record.</summary>
    public required SceneBody Body { get; init; }

    /// <summary>
    ///     Stable identity within the source scene. Art names are not identities: one name can occur in
    ///     several records at different positions.
    /// </summary>
    public int RecordOffset => Body.Record.Offset;

    /// <summary>Whether the current layer choices include this exact placement.</summary>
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

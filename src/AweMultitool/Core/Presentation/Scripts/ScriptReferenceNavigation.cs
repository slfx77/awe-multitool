using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Retains source-bound return locations for explicit script references through Shared's bounded selection history.</summary>
/// <remarks>Ordinary list selection remains owned by the host and does not add Back entries. The shared selected target
/// is the next return location, with older locations in its history; no second stack or source owner is retained.</remarks>
internal sealed class ScriptReferenceNavigation
{
    /// <summary>Maximum return locations retained across a reference chain, including the next Back destination.</summary>
    internal const int MaximumHistory = 256;

    private readonly InspectionSelection _returns = new(MaximumHistory - 1, maximumResults: 1);
    private ScriptsPresentation? _presentation;

    /// <summary>Whether an admitted reference has a retained return location.</summary>
    internal bool CanGoBack => _returns.SelectedTarget is not null;

    /// <summary>Number of bounded return locations, excluding the host's current displayed row.</summary>
    internal int HistoryCount => CanGoBack ? _returns.HistoryCount + 1 : 0;

    /// <summary>Adopts one exact source mapping, clearing all return locations when it changes or retires.</summary>
    /// <param name="presentation">The current mapping, or null when its source is no longer admitted.</param>
    internal void Bind(ScriptsPresentation? presentation)
    {
        _returns.Bind(presentation?.Domain);
        _presentation = presentation;
    }

    /// <summary>Resolves both ends before remembering a distinct explicit jump; stale and non-level targets leave history unchanged.</summary>
    /// <param name="current">The host's exact displayed level or object, including a manually selected row.</param>
    /// <param name="target">The activated reference occurrence.</param>
    /// <param name="level">The original destination level on success.</param>
    /// <param name="index">The original destination object index, or -1 for its summary.</param>
    /// <returns>True for an admitted destination, including a same-target reveal that adds no history.</returns>
    internal bool TryNavigateFrom(InspectionTarget current, InspectionTarget target,
        out GamScriptLevel? level, out int index)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        level = null;
        index = -1;
        if (_presentation is not { } presentation ||
            !presentation.TryResolveLevel(current, out _, out _) ||
            !presentation.TryResolveLevel(target, out level, out index)) return false;
        if (!current.Equals(target))
        {
            // Two explicit jumps from the same manually reselected origin are separate return steps.
            // Clearing only the selection pushes that origin before it becomes the next return again.
            if (current.Equals(_returns.SelectedTarget)) _returns.Select(null);
            _returns.Select(current);
        }
        return true;
    }

    /// <summary>Resolves the next original return location, then consumes it without recording the current displayed row.</summary>
    /// <param name="level">The original retained level, or null when no return is available.</param>
    /// <param name="index">Its original object index, or -1 for a level summary or missing return.</param>
    /// <returns>True after consuming one source-current return location.</returns>
    internal bool TryBack(out GamScriptLevel? level, out int index)
    {
        level = null;
        index = -1;
        if (_presentation is not { } presentation || _returns.SelectedTarget is not { } target ||
            !presentation.TryResolveLevel(target, out level, out index)) return false;
        if (!_returns.Back()) _returns.Clear();
        return true;
    }
}

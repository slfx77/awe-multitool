using AweMultitool.Core.Browsing;

namespace AweMultitool;

/// <summary>An authored property or parsed nonblank script row, independent of display filtering.</summary>
internal sealed class Gen4TextItemRow : ScriptItemRow
{
    /// <summary>The exact file occurrence supplying this item.</summary>
    public required Gen4TextSource Source { get; init; }

    /// <summary>The original parsed row index, not a physical text-file line number.</summary>
    public required int Index { get; init; }
}

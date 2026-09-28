using AweMultitool.Core.Formats.Script;

namespace AweMultitool;

/// <summary>One decoded line in the lines list.</summary>
internal sealed class ScriptLineRow : ScriptItemRow
{
    /// <summary>The original line identity used by details, dialogue matching and export.</summary>
    public required ScriptLine Line { get; init; }
}

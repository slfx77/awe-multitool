using AweMultitool.Core.Formats.Level;

namespace AweMultitool;

/// <summary>A <c>.gam</c> level in the Scripts tab's file list.</summary>
internal sealed class ScriptFileRow : ListRow
{
    /// <summary>The original catalog entry used by file selection, references and export.</summary>
    public required GamScriptLevel Entry { get; init; }
}

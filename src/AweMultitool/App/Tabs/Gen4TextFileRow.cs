using AweMultitool.Core.Browsing;

namespace AweMultitool;

/// <summary>A parsed generation-4 definition or script with its original path and occurrence.</summary>
internal sealed class Gen4TextFileRow : ListRow
{
    /// <summary>The retained parsed document; no open file is needed for inspection or export.</summary>
    public required Gen4TextSource Source { get; init; }

    /// <summary>The original path relative to the accepted browser root.</summary>
    public required string RelativePath { get; init; }
}

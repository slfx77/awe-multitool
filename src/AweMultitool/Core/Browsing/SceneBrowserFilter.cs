using System.Globalization;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Browsing;

/// <summary>Supplies existing scene catalog metadata to the shared browser's text projection.</summary>
public static class SceneBrowserFilter
{
    /// <summary>Returns the scene's original names, paths and generation without opening its source or companion art.</summary>
    /// <param name="entry">The catalog row retained for preview and export.</param>
    /// <returns>The stem, full and relative paths, enum and invariant generation labels, and optional art-container path.</returns>
    /// <exception cref="ArgumentNullException">The catalog row is null.</exception>
    public static IEnumerable<string?> SearchFields(SceneEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var generation = ((int)entry.Generation).ToString(CultureInfo.InvariantCulture);
        return [entry.Stem, entry.Path, entry.RelativePath, entry.Generation.ToString(), generation,
            "generation " + generation, entry.ArtContainer];
    }
}

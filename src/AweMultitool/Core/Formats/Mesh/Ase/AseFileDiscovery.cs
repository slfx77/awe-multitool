namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Discovers ASE paths without relying on platform-specific wildcard casing.</summary>
public static class AseFileDiscovery
{
    /// <summary>Returns exact absolute file paths with any casing of the ASE extension, in stable order.</summary>
    /// <param name="directory">The directory to enumerate; filenames retain their filesystem spelling.</param>
    /// <param name="searchOption">Whether to include nested directories.</param>
    /// <returns>Every matching path, including distinct paths whose names differ only by case.</returns>
    /// <exception cref="IOException">The directory cannot be enumerated.</exception>
    public static string[] FindFiles(string directory, SearchOption searchOption = SearchOption.TopDirectoryOnly)
    {
        return Directory.EnumerateFiles(Path.GetFullPath(directory), "*", searchOption)
            .Where(static path => Path.GetExtension(path).Equals(".ase", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ThenBy(static path => path, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Rejects ambiguous sibling names before the game's case-insensitive class or donor lookup.</summary>
    /// <param name="paths">Exact paths from one companion directory, without case normalization.</param>
    /// <exception cref="InvalidDataException">Several sibling paths have the same case-insensitive filename.</exception>
    internal static void RequireUniqueCompanionNames(IEnumerable<string> paths)
    {
        var collision = paths
            .GroupBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Skip(1).Any())
            .Select(static group => group.Order(StringComparer.Ordinal).ToArray())
            .OrderBy(static group => group[0], StringComparer.Ordinal)
            .FirstOrDefault();
        if (collision is not null)
        {
            throw new InvalidDataException(
                $"Ambiguous ASE companion filenames: {string.Join(", ", collision.Select(static path => $"'{path}'"))}.");
        }
    }
}

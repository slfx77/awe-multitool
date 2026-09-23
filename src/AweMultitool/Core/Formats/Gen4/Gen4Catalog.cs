namespace AweMultitool.Core.Formats.Gen4;

/// <summary>
///     Every generation-4 entity file under a game install, mirroring <c>SceneCatalog</c>: the level
///     files, the <c>.def</c> class descriptions and the <c>.txt</c> scripts.
/// </summary>
/// <remarks>
///     Level files are extensionless, so they cannot be found by extension. They live inside directories
///     named <c>Levelfile</c> — a name Nighty Nightmare spells four ways across its eight game areas — so
///     the directory is matched without regard to case and the extensionless, non-empty files inside it
///     are the candidates. The header sniff in <see cref="LevelFile.IsLevelFile(byte[])" /> is what confirms one.
/// </remarks>
public static class Gen4Catalog
{
    private const string LevelfileDirectory = "Levelfile";

    /// <summary>The <c>Levelfile</c> directories under a root, however each area spells them.</summary>
    /// <param name="root">The installation whose descendant directories are inspected.</param>
    /// <returns>Matching descendant paths in ordinal case-insensitive order, or no paths for a missing root.</returns>
    public static IReadOnlyList<string> LevelfileDirectories(string root) =>
        FindLevelfileDirectories(root, CancellationToken.None);

    /// <summary>Finds the same descendant directories while observing the source lifetime during enumeration.</summary>
    /// <param name="root">The original installation root; the root itself is not treated as its own descendant.</param>
    /// <param name="cancellationToken">Cancellation checked before lookup, for each candidate and after sorting.</param>
    /// <returns>Owned matching paths in the established case-insensitive order.</returns>
    private static List<string> FindLevelfileDirectories(string root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(root))
        {
            return [];
        }

        var directories = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetFileName(directory), LevelfileDirectory, StringComparison.OrdinalIgnoreCase))
                directories.Add(directory);
        }
        directories.Sort(StringComparer.OrdinalIgnoreCase);
        cancellationToken.ThrowIfCancellationRequested();
        return directories;
    }

    /// <summary>The candidate level files: the extensionless, non-empty binaries in those directories.</summary>
    /// <param name="root">The installation root searched by the existing directory-name policy.</param>
    /// <returns>Original candidate paths in ordinal case-insensitive order.</returns>
    public static IReadOnlyList<string> Levelfiles(string root) => Levelfiles(root, CancellationToken.None);

    /// <summary>Enumerates the established extensionless, non-empty candidates with cancellation between source entries.</summary>
    /// <param name="root">The installation root searched for descendant Levelfile directories.</param>
    /// <param name="cancellationToken">Cancellation checked during discovery and after the final path sort.</param>
    /// <returns>Original candidate paths in the same order, or no paths for a missing uncanceled root.</returns>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled before the result is returned.</exception>
    public static IReadOnlyList<string> Levelfiles(string root, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = new List<string>();
        foreach (var directory in FindLevelfileDirectories(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Path.GetExtension(file).Length == 0 && new FileInfo(file).Length > 0)
                {
                    files.Add(file);
                }
            }
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        cancellationToken.ThrowIfCancellationRequested();
        return files;
    }

    /// <summary>Every <c>.def</c> class description under a root, in path order.</summary>
    public static IReadOnlyList<string> Defs(string root)
    {
        return Files(root, ".def");
    }

    /// <summary>Every <c>.txt</c> under a root — a mix of scripts and prose the reader tells apart.</summary>
    public static IReadOnlyList<string> Scripts(string root)
    {
        return Files(root, ".txt");
    }

    private static string[] Files(string root, string extension)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root))
        {
            return [];
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => string.Equals(Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }
}

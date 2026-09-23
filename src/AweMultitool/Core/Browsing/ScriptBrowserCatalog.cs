using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Discovers existing entity scripts and line tables independently of application rows or viewers.</summary>
public static class ScriptBrowserCatalog
{
    private static readonly string[] TablePatterns = ["*.sb2", "*.sb3", "*.sd2", "*.sbt"];

    /// <summary>Describes the existing entity, script-table and dialogue-table categories for shared browser controls.</summary>
    /// <param name="levelCount">Number of retained entity-script levels, without reparsing their sources.</param>
    /// <param name="tableKinds">Kinds of the retained table occurrences, including duplicate filenames.</param>
    /// <returns>All three categories with unfiltered counts, retaining zero-count options across source changes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The level count is negative.</exception>
    /// <exception cref="ArgumentNullException">The table sequence is null.</exception>
    public static IReadOnlyList<BrowserTypeFilterOption> CreateTypeFilterOptions(int levelCount, IEnumerable<ScriptTableKind> tableKinds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelCount);
        ArgumentNullException.ThrowIfNull(tableKinds);
        long scripts = 0;
        long dialogue = 0;
        foreach (var kind in tableKinds)
        {
            if (kind == ScriptTableKind.Dialogue) dialogue++;
            else scripts++;
        }
        return
        [
            new("Levels", "Scripts.FilterLevels", levelCount),
            new(nameof(ScriptTableKind.Script), "Scripts.FilterTables", scripts),
            new(nameof(ScriptTableKind.Dialogue), "Scripts.FilterDialogue", dialogue)
        ];
    }

    /// <summary>Reads each supported line table once, retaining its decoded content and the hash of those exact bytes.</summary>
    /// <param name="root">The opened directory used by the existing entity and table discovery policies.</param>
    /// <param name="cancellationToken">Cancellation observed before discovery, between files and throughout table reads.</param>
    /// <returns>The existing entity catalog and valid line-table sources in stable case-insensitive filename order.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime ends before the complete catalog is returned.</exception>
    /// <remarks>Pattern order and directory occurrence order break equal-filename ties exactly as before.
    /// Inaccessible directories are ignored; invalid, unreadable or inaccessible table files are skipped.</remarks>
    public static ScriptBrowserCatalogResult Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        var catalog = GamScriptCatalog.Load(root, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var tables = new List<ScriptTableSource>();
        foreach (var file in TableFiles(root, cancellationToken)
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.SequentialScan);
                var result = ScriptTableFile.ReadWithHash(source, Path.GetFileName(file), cancellationToken);
                tables.Add(new ScriptTableSource(file, result.Table, result.Sha256));
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Preserve the existing browser's skip policy for save files and unreadable tables.
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new ScriptBrowserCatalogResult(catalog, tables);
    }

    /// <summary>Enumerates supported files in the original pattern order without allocating a directory array per extension.</summary>
    /// <param name="root">The existing script discovery root.</param>
    /// <param name="cancellationToken">Cancellation checked between patterns and every discovered occurrence.</param>
    /// <returns>Original paths in pattern and directory enumeration order, before the stable filename sort.</returns>
    private static IEnumerable<string> TableFiles(string root, CancellationToken cancellationToken)
    {
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        foreach (var pattern in TablePatterns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(root, pattern, enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return file;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
    }
}

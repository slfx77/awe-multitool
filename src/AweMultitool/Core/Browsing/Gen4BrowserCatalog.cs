using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Core.Browsing;

/// <summary>Discovers the existing generation-four level browser rows without owning application controls or previews.</summary>
public static class Gen4BrowserCatalog
{
    /// <summary>Reads admitted level metadata through one borrowed file handle per original candidate.</summary>
    /// <param name="root">The opened installation root used by the existing candidate and relative-path policies.</param>
    /// <param name="cancellationToken">Cancellation checked during discovery, sniffing, parsing and before publication.</param>
    /// <returns>Original level occurrences in ordinal case-insensitive relative-path order.</returns>
    /// <exception cref="ArgumentNullException">The installation root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled.</exception>
    /// <remarks>Unreadable or malformed individual candidates are skipped. Admitted incomplete object walks remain
    /// catalog entries with their parsed counts and existing empty-grid behavior; source paths retain their original identity.</remarks>
    public static IReadOnlyList<Gen4LevelEntry> Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new List<Gen4LevelEntry>();
        foreach (var path in Gen4Catalog.Levelfiles(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.RandomAccess);
                if (!LevelFile.IsLevelFile(source, cancellationToken)) continue;
                var document = LevelFile.Parse(source, Path.GetFileName(path), cancellationToken);
                var levelDirectory = Path.GetDirectoryName(path)!;
                var area = Path.GetFileName(Path.GetDirectoryName(levelDirectory));
                entries.Add(new Gen4LevelEntry
                {
                    Path = path,
                    RelativePath = Path.GetRelativePath(root, path),
                    DisplayName = string.IsNullOrEmpty(area) ? document.Name : $"{area} · {document.Name}",
                    ObjectCount = document.Objects.Count,
                    PropertyCount = document.Objects.Sum(static entity => entity.Properties.Count),
                    HasWalkGrid = document.HasWalkGrid,
                    HasCompleteWalkGrid = document.WalkGrid.Length == LevelDocument.WalkGridBytes
                });
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Preserve the browser's tolerance for one unreadable candidate within a usable installation.
            }
        }
        entries.Sort(static (left, right) =>
            StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));
        cancellationToken.ThrowIfCancellationRequested();
        return entries;
    }
}

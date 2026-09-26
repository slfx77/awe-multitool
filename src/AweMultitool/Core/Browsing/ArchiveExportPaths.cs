using System.Globalization;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Browsing;

/// <summary>Assigns portable destinations without collapsing duplicate records or file/directory paths.</summary>
internal static class ArchiveExportPaths
{
    /// <summary>Plans the complete catalog so exporting a subset never changes its chosen filenames.</summary>
    /// <param name="entries">The complete original descriptors, in stable source order.</param>
    /// <param name="cancellationToken">Cancels planning before partial names can be published.</param>
    /// <returns>One deterministic safe path per original entry.</returns>
    internal static IReadOnlyList<(string Path, bool Conflict)> Plan(IReadOnlyList<ArchiveEntry> entries,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var original = new string[entries.Count];
        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            original[index] = ArchiveExtractionPath.CanonicalRelativePath(entries[index].FullName);
        }
        CanonicalizeDirectoryCase(original, cancellationToken);
        var counts = original.GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in original)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var separator = path.IndexOf('/');
            while (separator >= 0)
            {
                directories.Add(path[..separator]);
                separator = path.IndexOf('/', separator + 1);
            }
        }
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(string Path, bool Conflict)>(entries.Count);
        for (var index = 0; index < original.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = original[index];
            var conflict = counts[path] > 1 || directories.Contains(path);
            var candidate = conflict ? AddSuffix(path, index, 0) : path;
            var attempt = 0;
            while (reserved.Contains(candidate) || directories.Contains(candidate) ||
                   (!StringComparer.OrdinalIgnoreCase.Equals(candidate, path) && counts.ContainsKey(candidate)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                conflict = true;
                candidate = AddSuffix(path, index, ++attempt);
            }
            reserved.Add(candidate);
            result.Add((candidate, conflict));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Uses the first authored spelling of each directory so one catalog exports consistently on all hosts.</summary>
    /// <param name="paths">The planned canonical relative paths, updated in place before publication.</param>
    /// <param name="cancellationToken">Cancels between directory walks.</param>
    private static void CanonicalizeDirectoryCase(string[] paths, CancellationToken cancellationToken)
    {
        var directories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < paths.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segments = paths[index].Split('/');
            var parent = string.Empty;
            for (var segment = 0; segment < segments.Length - 1; segment++)
            {
                var candidate = parent.Length == 0 ? segments[segment] : parent + "/" + segments[segment];
                if (!directories.TryGetValue(candidate, out var canonical))
                {
                    canonical = candidate;
                    directories.Add(candidate, canonical);
                }
                parent = canonical;
            }
            paths[index] = parent.Length == 0 ? segments[^1] : parent + "/" + segments[^1];
        }
    }

    /// <summary>Adds the original record position before the extension, preserving its relative directory.</summary>
    private static string AddSuffix(string path, int index, int attempt)
    {
        var extension = Path.GetExtension(path);
        var stem = path[..^extension.Length];
        var suffix = ".entry-" + index.ToString("D8", CultureInfo.InvariantCulture);
        if (attempt > 0) suffix += "-" + attempt.ToString(CultureInfo.InvariantCulture);
        return stem + suffix + extension;
    }
}

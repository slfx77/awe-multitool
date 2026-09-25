using System.Collections.ObjectModel;
using System.Globalization;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Plans independent native recovery folders without collapsing distinct source containers.</summary>
internal static class CarveExportDestinations
{
    /// <summary>Preserves source-relative directories and reserves distinct portable sanitized container folders.</summary>
    /// <param name="result">The complete original scan, including its captured directory root.</param>
    /// <param name="outputRoot">The independent output directory, which is not created by planning.</param>
    /// <returns>A complete source-to-folder mapping reused for selected and all-candidate exports.</returns>
    /// <remarks>The first occurrence retains its sanitized stem. Later collisions receive ordinal suffixes,
    /// skipping every unsuffixed folder in the complete scan so a generated name cannot steal another source's path.
    /// Comparison is case-insensitive on every platform to retain portable output trees. Existing files retain
    /// the export operation's overwrite policy; CLI output conventions are unchanged.</remarks>
    internal static IReadOnlyDictionary<CarveSourceResult, string> Plan(CarveScanResult result, string outputRoot)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        var original = result.Sources.Select(source =>
        {
            var relative = result.InputRoot is { } root
                ? Path.GetRelativePath(root, source.SourcePath)
                : Path.GetFileName(source.SourcePath);
            var stem = Path.GetFileNameWithoutExtension(relative);
            var directory = Path.GetDirectoryName(relative);
            var name = string.IsNullOrEmpty(directory) ? stem : Path.Combine(directory, stem);
            return ArchiveExtractionPath.Resolve(outputRoot, name);
        }).ToArray();
        var reserved = new HashSet<string>(original, StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var destinations = new Dictionary<CarveSourceResult, string>();
        for (var index = 0; index < result.Sources.Count; index++)
        {
            var destination = original[index];
            if (!used.Add(destination))
            {
                var suffix = 2;
                do
                {
                    destination = original[index] + "~" + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }
                while (reserved.Contains(destination) || !used.Add(destination));
            }
            destinations.Add(result.Sources[index], destination);
        }
        return new ReadOnlyDictionary<CarveSourceResult, string>(destinations);
    }
}

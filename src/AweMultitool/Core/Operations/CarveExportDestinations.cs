using System.Collections.ObjectModel;
using System.Globalization;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Plans independent recovery folders without collapsing distinct source containers.</summary>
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
        var folders = ReserveFolders(original, CancellationToken.None);
        var destinations = new Dictionary<CarveSourceResult, string>();
        for (var index = 0; index < result.Sources.Count; index++)
            destinations.Add(result.Sources[index], folders[index]);
        return new ReadOnlyDictionary<CarveSourceResult, string>(destinations);
    }

    /// <summary>Plans the CLI's original flat stem folders once from its captured input order.</summary>
    /// <param name="sourcePaths">The complete original file enumeration; paths are not opened or reordered.</param>
    /// <param name="outputRoot">The original CLI destination, which is not created or normalized by planning.</param>
    /// <param name="cancellationToken">Cancels path projection, complete reservation and suffix assignment.</param>
    /// <returns>One immutable destination per original input, including inputs later found empty or invalid.</returns>
    /// <remarks>Unique stems and the first colliding occurrence retain the legacy flat path. Later collisions
    /// receive suffixes without consuming another input's original name. Only captured path metadata is held;
    /// the CLI still opens and completes one container at a time. List-only callers need not plan outputs.</remarks>
    /// <exception cref="ArgumentNullException">The source list or output root is null.</exception>
    /// <exception cref="OperationCanceledException">Planning is canceled before the complete plan is returned.</exception>
    internal static IReadOnlyList<string> PlanFiles(IReadOnlyList<string> sourcePaths, string outputRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentNullException.ThrowIfNull(outputRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var original = new string[sourcePaths.Count];
        for (var index = 0; index < sourcePaths.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            original[index] = Path.Combine(outputRoot, Path.GetFileNameWithoutExtension(sourcePaths[index]));
        }
        return Array.AsReadOnly(ReserveFolders(original, cancellationToken));
    }

    /// <summary>Reserves all original names before assigning portable, ordered collision suffixes.</summary>
    /// <param name="original">Already projected folders, preserving each caller's relative or flat convention.</param>
    /// <param name="cancellationToken">Cancels reservation and each suffix probe without publishing a partial plan.</param>
    /// <returns>A complete separate array with no case-insensitive duplicate destination.</returns>
    /// <remarks>Each colliding base remembers its next suffix so repeated equal stems do not restart probing
    /// at two. Planning creates no files or directories and retains the existing publication overwrite policy.</remarks>
    private static string[] ReserveFolders(string[] original, CancellationToken cancellationToken)
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in original)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reserved.Add(folder);
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nextSuffix = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var destinations = new string[original.Length];
        for (var index = 0; index < original.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = original[index];
            if (!used.Add(destination))
            {
                var suffix = nextSuffix.GetValueOrDefault(original[index], 2);
                do
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    destination = original[index] + "~" + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }
                while (reserved.Contains(destination) || !used.Add(destination));
                nextSuffix[original[index]] = suffix;
            }
            destinations[index] = destination;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return destinations;
    }
}

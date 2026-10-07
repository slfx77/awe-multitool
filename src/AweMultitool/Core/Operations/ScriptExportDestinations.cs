using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Reserves Scripts batch outputs through the existing archive occurrence naming policy.</summary>
internal static class ScriptExportDestinations
{
    /// <summary>Preserves captured inputs and reporting identities while preventing outputs within one batch from replacing each other.</summary>
    /// <param name="requests">The complete captured batch in its original execution order.</param>
    /// <param name="cancellationToken">Cancels path projection and reservation before publishing any requests.</param>
    /// <returns>Immutable planned requests borrowing the same parsed inputs; existing output files may still be replaced.</returns>
    internal static IReadOnlyList<ScriptExportRequest> Plan(IReadOnlyList<ScriptExportRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        cancellationToken.ThrowIfCancellationRequested();
        var original = new string[requests.Count];
        for (var index = 0; index < requests.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            original[index] = ScriptExportOperation.Destination(requests[index]);
        }
        var paths = PlanPaths(original, cancellationToken: cancellationToken);
        var result = new ScriptExportRequest[requests.Count];
        for (var index = 0; index < requests.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result[index] = requests[index].WithDestination(paths[index]);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Array.AsReadOnly(result);
    }

    /// <summary>Reserves complete portable output trees without changing unique paths or the caller's directory spelling.</summary>
    /// <param name="destinations">Complete legacy output paths in source order, including inputs not yet parsed.</param>
    /// <param name="reservedDestination">An optional exact merged TSV path, which must not be used by an individual export.</param>
    /// <param name="cancellationToken">Cancels grouping and the existing archive allocator.</param>
    /// <returns>One path per input with original directories and unique names retained verbatim.</returns>
    /// <exception cref="ArgumentException">The exact TSV filename is also a required table output directory.</exception>
    /// <remarks>No source or destination is opened. ArchiveExportPaths reserves original files and descendant
    /// directories before assigning its occurrence suffix, so generated names cannot steal an authored path.
    /// Complete volume-relative trees also detect conflicts between overlapping output roots. Only conflicting
    /// leaves change; the original directory spelling and every unique full path remain intact.</remarks>
    internal static IReadOnlyList<string> PlanPaths(IReadOnlyList<string> destinations, string? reservedDestination = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        cancellationToken.ThrowIfCancellationRequested();
        var volumes = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var reservedPath = reservedDestination is null ? null : Path.GetFullPath(reservedDestination);
        var reservedVolume = reservedPath is null ? null : Path.GetPathRoot(reservedPath);
        var reservedPrefix = reservedPath is null ? null : Path.TrimEndingDirectorySeparator(reservedPath) + Path.DirectorySeparatorChar;
        var fullPaths = new string[destinations.Count];
        var result = new string[destinations.Count];
        for (var index = 0; index < destinations.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = destinations[index];
            var full = Path.GetFullPath(path);
            if (reservedPrefix is not null && full.StartsWith(reservedPrefix, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The exact TSV output is also a required table output directory.", nameof(reservedDestination));
            var volume = Path.GetPathRoot(full)!;
            if (!volumes.TryGetValue(volume, out var occurrences))
            {
                occurrences = [];
                volumes.Add(volume, occurrences);
            }
            occurrences.Add(index);
            fullPaths[index] = full;
            result[index] = path;
        }
        foreach (var (volume, occurrences) in volumes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hasReserved = StringComparer.OrdinalIgnoreCase.Equals(volume, reservedVolume);
            if (occurrences.Count == 1 && !hasReserved) continue;
            var entries = new ArchiveEntry[occurrences.Count + (hasReserved ? 1 : 0)];
            for (var ordinal = 0; ordinal < occurrences.Count; ordinal++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                entries[ordinal] = new ArchiveEntry { Name = fullPaths[occurrences[ordinal]][volume.Length..] };
            }
            if (hasReserved) entries[^1] = new ArchiveEntry { Name = reservedPath![volume.Length..] };
            var names = ArchiveExportPaths.Plan(entries, cancellationToken);
            for (var ordinal = 0; ordinal < occurrences.Count; ordinal++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!names[ordinal].Conflict) continue;
                var index = occurrences[ordinal];
                result[index] = Path.Combine(Path.GetDirectoryName(destinations[index]) ?? string.Empty,
                    Path.GetFileName(names[ordinal].Path));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Array.AsReadOnly(result);
    }
}

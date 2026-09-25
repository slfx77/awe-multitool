using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Operations;

/// <summary>Shares streamed recovery measurement and exact candidate filtering between CLI and native jobs.</summary>
internal static class CarveContainerScan
{
    /// <summary>Measures and scans one borrowed container without writing output or retaining payload bytes.</summary>
    /// <param name="source">The readable, seekable complete container positioned at zero; it remains caller-owned.</param>
    /// <param name="kind">Optional kind restriction applied before duplicate and silence counts.</param>
    /// <param name="includeAll">Whether duplicate and silent candidates remain in the result.</param>
    /// <param name="measured">Optional synchronous measurement observer used by the CLI to preserve its accounting when scanning later fails.</param>
    /// <param name="cancellationToken">Cancels directory parsing, bounded scanning and result publication.</param>
    /// <returns>Immutable ordered findings and the established per-container counts.</returns>
    /// <remarks>Source, unsupported-format and observer failures propagate unchanged. The source's position is restored by the borrowed parsers.</remarks>
    internal static CarveContainerResult Scan(Stream source, CarvedKind? kind, bool includeAll,
        Action<long>? measured = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var directory = OmtFile.Read(source, cancellationToken);
        var orphanedBytes = OmtCarver.EnumerateUnreferencedRanges(checked((int)source.Length), directory)
            .Sum(range => (long)(range.End - range.Start));
        measured?.Invoke(orphanedBytes);
        IReadOnlyList<CarvedAsset> assets = OmtCarver.Carve(source, cancellationToken);
        if (kind is not null) assets = [.. assets.Where(asset => asset.Kind == kind)];

        var duplicate = 0;
        var silent = 0;
        if (!includeAll)
        {
            duplicate = assets.Count(asset => asset.IsDuplicate);
            silent = assets.Count(asset => asset.IsSilent && !asset.IsDuplicate);
            assets = [.. assets.Where(asset => asset.IsUnique)];
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new CarveContainerResult(Array.AsReadOnly(assets.ToArray()), orphanedBytes, duplicate, silent);
    }
}

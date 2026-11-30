using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Archives.InstallShield;
using AweMultitool.Core.Formats.DiscImage;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Extracts supported source containers using format adapters and the shared ordered job and output implementations.</summary>
/// <remarks>This operation preserves the legacy all-entry CLI policy, including sanitized-path collisions and overwrite.
/// It does not inherit browser selection, source fingerprint, HDR-size or collision-rejection policies.</remarks>
internal sealed class ArchiveExtractionOperation : IExecutableOperation<ArchiveExtractionRequest, int>
{
    /// <summary>Detects and owns one archive until every completed, failed or canceled item has released its stream.</summary>
    /// <param name="request">The independent source, destination and optional synchronous presentation observers.</param>
    /// <param name="cancellationToken">Cancellation during directory reads, item decoding and output publication.</param>
    /// <returns>The number of committed files; any first failure propagates without undoing earlier files.</returns>
    /// <exception cref="NotSupportedException">The source or a contained payload is unsupported.</exception>
    /// <exception cref="IOException">Source reading or output publication fails.</exception>
    /// <exception cref="InvalidDataException">Directory metadata or a payload is malformed.</exception>
    /// <exception cref="OperationCanceledException">Extraction is canceled; completed files remain.</exception>
    public async Task<int> ExecuteAsync(ArchiveExtractionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (DiscImageArchive.IsDiscImage(request.Input))
            return await ExtractDiscAsync(request, cancellationToken).ConfigureAwait(false);
        if (InstallShieldCabinet.IsCabinet(request.Input))
            return await ExtractCabinetAsync(request, cancellationToken).ConfigureAwait(false);
        if (OmtFile.IsOmt(request.Input))
            return await ExtractOmtAsync(request, cancellationToken).ConfigureAwait(false);
        throw new NotSupportedException($"Not a recognised container: {request.Input}");
    }

    /// <summary>Parses a disc once and borrows its sector streams through the shared ordered staged exporter.</summary>
    /// <param name="request">The captured source and presentation observers.</param>
    /// <param name="cancellationToken">The original per-file disc cancellation token.</param>
    /// <returns>The committed file count, retaining the original pre-extraction catalog observation.</returns>
    private static async Task<int> ExtractDiscAsync(ArchiveExtractionRequest request, CancellationToken cancellationToken)
    {
        using var source = DiscImageArchive.Open(request.Input, cancellationToken);
        request.CatalogOpened?.Invoke(new ArchiveExtractionCatalog(ArchiveExtractionKind.Disc, source.Entries));
        cancellationToken.ThrowIfCancellationRequested();
        // Disc verbose output is emitted by CatalogOpened; do not emit it again per committed item.
        var runner = new SequentialOperation<ArchiveEntry, long>(new ArchiveExtractionEntryOperation(request.Output, source.OpenEntry));
        var result = await runner.ExecuteAsync(new SequentialOperationRequest<ArchiveEntry, long>(source.Entries),
            cancellationToken).ConfigureAwait(false);
        return result.Count;
    }

    /// <summary>Keeps cabinet volumes alive while independently owned bounded decoded streams execute in source order.</summary>
    /// <param name="request">The captured paths and completion observers.</param>
    /// <param name="cancellationToken">Cancels between items and during bounded cabinet reads.</param>
    /// <returns>The number of entries committed by the shared sequential runner.</returns>
    private static async Task<int> ExtractCabinetAsync(ArchiveExtractionRequest request, CancellationToken cancellationToken)
    {
        using var cabinet = InstallShieldCabinet.Open(request.Input, cancellationToken);
        request.CatalogOpened?.Invoke(new ArchiveExtractionCatalog(ArchiveExtractionKind.Cabinet,
            cabinet.Entries, cabinet.MajorVersion));
        return await ExtractEntriesAsync(request, request.Output, cabinet.Entries, cabinet.OpenEntry,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads only the OMT directory, then streams each original payload range without loading the complete container.</summary>
    /// <param name="request">The captured paths and completion observers.</param>
    /// <param name="cancellationToken">Cancels directory parsing and shared bounded copies.</param>
    /// <returns>The committed chunk count, retaining parser order and duplicate-name rules.</returns>
    private static async Task<int> ExtractOmtAsync(ArchiveExtractionRequest request, CancellationToken cancellationToken)
    {
        await using var source = File.OpenRead(request.Input);
        var entries = OmtFile.Read(source, cancellationToken).Entries;
        request.CatalogOpened?.Invoke(new ArchiveExtractionCatalog(ArchiveExtractionKind.Omt, entries));
        var root = Path.Combine(request.Output, Path.GetFileNameWithoutExtension(request.Input));
        return await ExtractEntriesAsync(request, root, entries.Select(WithOmtOutputName),
            (entry, token) =>
            {
                token.ThrowIfCancellationRequested();
                return new ReadOnlyFileRangeStream(source.SafeFileHandle, entry.Offset, entry.Size);
            }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Preserves the legacy OMT Wave extension while retaining its exact payload range and record identifier.</summary>
    /// <param name="entry">An original parsed OMT chunk.</param>
    /// <returns>The original record for other types, or an equivalent Wave record with the appended extension.</returns>
    private static ArchiveEntry WithOmtOutputName(ArchiveEntry entry) => entry.Directory != OmtFile.WaveType ? entry : new ArchiveEntry
    {
        Name = entry.Name + ".wav",
        Directory = entry.Directory,
        Size = entry.Size,
        Offset = entry.Offset,
        Id = entry.Id
    };

    /// <summary>Applies one shared ordered runner without adding another scheduler, collision policy or failure catcher.</summary>
    /// <param name="request">Synchronous completion observers retained until the job ends.</param>
    /// <param name="root">The already selected format-specific output root.</param>
    /// <param name="entries">Finite source-ordered output records.</param>
    /// <param name="open">A bounded payload opener whose surrounding source owner remains alive.</param>
    /// <param name="cancellationToken">The independent job cancellation token.</param>
    /// <returns>The shared runner's completed item count.</returns>
    private static async Task<int> ExtractEntriesAsync(ArchiveExtractionRequest request, string root,
        IEnumerable<ArchiveEntry> entries, Func<ArchiveEntry, CancellationToken, Stream> open, CancellationToken cancellationToken)
    {
        var runner = new SequentialOperation<ArchiveEntry, long>(new ArchiveExtractionEntryOperation(root, open));
        var plan = new SequentialOperationRequest<ArchiveEntry, long>(entries,
            completed: item => request.ItemWritten?.Invoke(item.Input, item.Result));
        var result = await runner.ExecuteAsync(plan, cancellationToken).ConfigureAwait(false);
        return result.Count;
    }
}

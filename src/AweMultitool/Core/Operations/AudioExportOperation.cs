using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Exports captured AWE audio verbatim without changing codec bytes or metadata.</summary>
/// <remarks>Callers retain discovery, validation and naming. Shared jobs retain ordering and ownership;
/// file-backed requests use Shared's bounded staged writer so a canceled or failed read preserves existing output.</remarks>
internal sealed class AudioExportOperation : IExecutableOperation<AudioExportRequest, bool>
{
    /// <summary>Writes prepared bytes on a worker, or streams a captured file range with bounded memory.</summary>
    /// <param name="request">The prepared bytes or borrowed reader and the planned destination.</param>
    /// <param name="cancellationToken">Cancels admission and file-range copying before publication.</param>
    /// <returns>True only after the completed output has been published.</returns>
    /// <exception cref="EndOfStreamException">A captured range is truncated; existing output remains untouched.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents publication of a file-backed request.</exception>
    public async Task<bool> ExecuteAsync(AudioExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PreparedPayload is not null)
            return await Task.Run(() => Execute(request, cancellationToken), cancellationToken).ConfigureAwait(false);
        await Task.Run(() => CopyRangeAsync(request, cancellationToken), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Writes prepared bytes or a bounded source occurrence for synchronous CLI callers.</summary>
    /// <param name="request">Borrowed bytes or a captured range with the caller's exact destination.</param>
    /// <param name="cancellationToken">Cancels admission and staged range copies before publication.</param>
    /// <returns>True after the complete output is published.</returns>
    /// <exception cref="IOException">Reading, writing or publication fails.</exception>
    /// <remarks>The synchronous CLI host has no native synchronization context. Range I/O awaits internally
    /// without capturing one; prepared payloads retain the existing writer and overwrite behavior.</remarks>
    public static bool Execute(AudioExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PreparedPayload is { } payload)
            OmtAssetWriter.WriteWave(payload.Span, request.OutputName, request.OutputDirectory);
        else
            CopyRangeAsync(request, cancellationToken).GetAwaiter().GetResult();
        return true;
    }

    /// <summary>Borrows one bounded source cursor until Shared finishes copying and publishing its output.</summary>
    /// <param name="request">The captured range and independently planned output directory/name.</param>
    /// <param name="cancellationToken">Cancels source reads, output writes and pre-publication work.</param>
    /// <returns>Completion after the output and source cursor are closed; the batch reader remains owned by its job.</returns>
    private static async Task CopyRangeAsync(AudioExportRequest request, CancellationToken cancellationToken)
    {
        if (request.Reader is not { } reader || request.Reference is not { } reference)
            throw new InvalidOperationException("An audio export requires prepared bytes or a source occurrence.");
        using var input = reader.OpenRead(reference);
        var destination = ArchiveExtractionPath.Resolve(request.OutputDirectory,
            request.OutputName + AudioExportLayout.FileExtension(reference));
        await StagedStreamExport.WriteAsync(input, destination, reference.Length, overwrite: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

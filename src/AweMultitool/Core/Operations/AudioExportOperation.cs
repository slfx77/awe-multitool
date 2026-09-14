using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Writes captured AWE audio through the existing raw WAVE writer without changing codec bytes or metadata.</summary>
/// <remarks>Callers retain discovery, validation, naming and collision policy. Shared jobs retain ordering, cancellation accounting and input ownership.</remarks>
internal sealed class AudioExportOperation : IExecutableOperation<AudioExportRequest, bool>
{
    /// <summary>Admits the same raw write used by the CLI on a worker rather than the caller's UI thread.</summary>
    /// <param name="request">The prepared bytes or borrowed reader and the planned destination.</param>
    /// <param name="cancellationToken">Cancels worker admission; an admitted synchronous read/write completes before retirement.</param>
    /// <returns>True after the writer returns normally; read and write failures propagate.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents worker admission.</exception>
    public Task<bool> ExecuteAsync(AudioExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Execute(request), cancellationToken);
    }

    /// <summary>Reads the complete source before writing its bytes verbatim to the planned destination.</summary>
    /// <param name="request">The captured request, whose buffers and reader remain borrowed through this call.</param>
    /// <returns>True after the existing WAVE writer completes.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ObjectDisposedException">The borrowed reader has already retired.</exception>
    /// <exception cref="EndOfStreamException">A captured range is truncated; its destination remains untouched.</exception>
    /// <exception cref="IOException">Reading or writing fails.</exception>
    /// <remarks>This synchronous entry keeps the CLI's cancellation checks at its existing file and chunk boundaries. It performs no format validation and preserves the writer's overwrite behavior.</remarks>
    public static bool Execute(AudioExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ReadOnlyMemory<byte> payload;
        if (request.PreparedPayload is { } prepared) payload = prepared;
        else if (request.Reader is { } reader && request.Reference is { } reference) payload = reader.Read(reference);
        else throw new InvalidOperationException("An audio export requires prepared bytes or a source occurrence.");
        OmtAssetWriter.WriteWave(payload.Span, request.OutputName, request.OutputDirectory);
        return true;
    }
}

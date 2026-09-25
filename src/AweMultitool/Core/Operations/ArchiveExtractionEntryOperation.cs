using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Opens one format-owned payload and publishes it through the shared bounded staged writer.</summary>
internal sealed class ArchiveExtractionEntryOperation : IExecutableOperation<ArchiveEntry, long>
{
    private readonly string _root;
    private readonly Func<ArchiveEntry, CancellationToken, Stream> _open;

    /// <summary>Retains only the output policy and an opener borrowed from the surrounding archive operation.</summary>
    /// <param name="root">The original disc/cabinet root or OMT root including its input stem.</param>
    /// <param name="open">A caller-owned payload stream factory; its source owner outlives the entire sequential job.</param>
    internal ArchiveExtractionEntryOperation(string root, Func<ArchiveEntry, CancellationToken, Stream> open)
    {
        _root = root;
        _open = open;
    }

    /// <summary>Retains legacy last-name-wins behavior while leaving previous output intact if this payload fails.</summary>
    /// <param name="request">The parsed record, including any OMT Wave filename suffix.</param>
    /// <param name="cancellationToken">Independent extraction cancellation observed during source decoding and publication.</param>
    /// <returns>The exact committed decoded byte count.</returns>
    /// <exception cref="IOException">Source reading or staged publication fails.</exception>
    /// <exception cref="InvalidDataException">The archive name or decoded length is invalid.</exception>
    /// <exception cref="OperationCanceledException">Cancellation occurs before publication.</exception>
    public async Task<long> ExecuteAsync(ArchiveEntry request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        await using var source = _open(request, cancellationToken);
        var destination = ArchiveExtractionPath.Resolve(_root, request.FullName);
        var result = await StagedStreamExport.WriteAsync(source, destination, request.Size, overwrite: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.BytesWritten;
    }
}

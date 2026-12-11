using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts an exact browser record to the original-byte export service and Shared's item-recovery policy.</summary>
internal sealed class ArchiveExportItemOperation : IExecutableOperation<ArchiveExportItemRequest, ArchiveExportResult>
{
    /// <summary>Composes the same original item-failure policy for both the native presenter and registered CLI batch.</summary>
    /// <returns>A shared adapter retaining successful results and the original four recoverable exception categories.</returns>
    /// <remarks>Cancellation, invalid identity arguments and disposed-source faults remain terminal; no source is owned here.</remarks>
    internal static RecoverableOperation<ArchiveExportItemRequest, ArchiveExportResult> CreateRecoverable() =>
        new(new ArchiveExportItemOperation(), IsRecoverable);

    internal static bool IsRecoverable(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException;

    /// <summary>Exports one captured record and captures original input failures before the existing recovery policy runs.</summary>
    /// <param name="request">The borrowed original source, exact catalog record and captured destination.</param>
    /// <param name="cancellationToken">The independent export job token, never linked to current browsing state here.</param>
    /// <returns>The unchanged committed result, including its original identity, output path, length and hash.</returns>
    /// <exception cref="ArgumentException">The request, source, identity or destination arguments are invalid.</exception>
    /// <exception cref="OperationCanceledException">Export was canceled; completed files from earlier items remain intact.</exception>
    /// <exception cref="ObjectDisposedException">The caller released its source owner before the operation finished.</exception>
    public async Task<ArchiveExportResult> ExecuteAsync(ArchiveExportItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return await ArchiveExportService.ExportAsync(request.Source, request.Reference,
                request.OutputRoot, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            request.CaptureInputFailure?.Invoke(failure);
            throw;
        }
    }
}

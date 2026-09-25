using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Preserves the Archive GUI/CLI item-failure policy around their existing original-byte export service.</summary>
internal sealed class ArchiveExportItemOperation : IExecutableOperation<ArchiveExportItemRequest, ArchiveExportItemResult>
{
    /// <summary>Exports one captured record, returning expected failures so the shared batch can continue with later items.</summary>
    /// <param name="request">The borrowed original source, exact catalog record and captured destination.</param>
    /// <param name="cancellationToken">The independent export job token, never linked to current browsing state here.</param>
    /// <returns>The unchanged committed result or the original I/O, data, access or unsupported-format exception.</returns>
    /// <exception cref="ArgumentException">The request, source, identity or destination arguments are invalid.</exception>
    /// <exception cref="OperationCanceledException">Export was canceled; completed files from earlier items remain intact.</exception>
    /// <exception cref="ObjectDisposedException">The caller released its source owner before the operation finished.</exception>
    /// <remarks>Only the same four exception categories caught by the existing GUI and CLI loops become item results. All other faults propagate.</remarks>
    public async Task<ArchiveExportItemResult> ExecuteAsync(ArchiveExportItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var result = await ArchiveExportService.ExportAsync(request.Source, request.Reference,
                request.OutputRoot, cancellationToken).ConfigureAwait(false);
            return ArchiveExportItemResult.Succeeded(result);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return ArchiveExportItemResult.Failed(ex);
        }
    }
}

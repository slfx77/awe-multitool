using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts registered model and texture operations to one shared job's confirmed-write accounting.</summary>
internal sealed class ModelExportJobOperation : IExecutableOperation<ModelExportJobRequest, bool>
{
    private readonly ModelSourceDumpOperation _sourceDump;

    /// <summary>Uses the ordinary operations and an optional real source dump operation with its own admission observer.</summary>
    /// <param name="sourceDump">The registered-reader dump operation, or null for the portable default workflow.</param>
    internal ModelExportJobOperation(ModelSourceDumpOperation? sourceDump = null) =>
        _sourceDump = sourceDump ?? new ModelSourceDumpOperation();

    /// <summary>Executes the same GUI/CLI handler and optionally records a batch failure without discarding earlier outputs.</summary>
    /// <param name="request">The immutable export and optional synchronous failure observer.</param>
    /// <param name="cancellationToken">The independent export token; cooperative cancellation always stops the job.</param>
    /// <returns>True for a committed output, false for no geometry or an observed individual failure.</returns>
    /// <remarks>The caller retains source ownership through completion. Observer failures propagate; native controls must not be updated from the observer.</remarks>
    public async Task<bool> ExecuteAsync(ModelExportJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            if (request.SourceDump is { } sourceDump)
                return await _sourceDump.ExecuteAsync(sourceDump, cancellationToken).ConfigureAwait(false);
            if (request.Conversion is { } conversion)
            {
                var converted = await ModelWorkflow.ConvertAsync(conversion, cancellationToken).ConfigureAwait(false);
                try { request.ConversionCompleted!(converted); }
                finally { await ModelWorkflow.RetireReturnedResourcesAsync(converted).ConfigureAwait(false); }
                return converted.Items.Any(item => item.Outcome == ModelItemOutcome.Converted);
            }
            if (request.Texture is { } texture)
            {
                await AweOperations.ExportModelTextureAsync(texture, cancellationToken).ConfigureAwait(false);
                return true;
            }
            var result = await AweOperations.ExportModelAsync(request.Export!, cancellationToken).ConfigureAwait(false);
            return result.OutputPath is not null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (request.ReportFailure is not null)
        {
            request.ReportFailure(exception);
            return false;
        }
    }
}

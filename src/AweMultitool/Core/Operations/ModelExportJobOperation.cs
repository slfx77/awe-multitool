using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts registered model and texture operations to one shared job's confirmed-write accounting.</summary>
internal sealed class ModelExportJobOperation : IExecutableOperation<ModelExportJobRequest, bool>
{
    private readonly ModelSourceDumpOperation _sourceDump;
    private readonly Func<ModelPackageRequest, CancellationToken, Task<ModelPackageResult>> _package;
    private readonly Func<ModelConvertRequest, CancellationToken, Task<ModelConvertResult>> _conversion;

    /// <summary>Uses ordinary workflows or real operations supplied with an explicit admission observer.</summary>
    /// <param name="sourceDump">The registered-reader dump operation, or null for the portable default workflow.</param>
    /// <param name="package">The registered-reader package operation, or null for the portable default workflow.</param>
    /// <param name="conversion">The registered-reader conversion operation, or null for the portable default workflow.</param>
    internal ModelExportJobOperation(ModelSourceDumpOperation? sourceDump = null, ModelPackageOperation? package = null,
        ModelConvertOperation? conversion = null)
    {
        _sourceDump = sourceDump ?? new ModelSourceDumpOperation();
        _package = package is null ? ModelWorkflow.PackageAsync : package.ExecuteAsync;
        _conversion = conversion is null ? ModelWorkflow.ConvertAsync : conversion.ExecuteAsync;
    }

    /// <summary>Executes the same GUI/CLI handler and optionally records a batch failure without discarding earlier outputs.</summary>
    /// <param name="request">The immutable export and optional synchronous failure observer.</param>
    /// <param name="cancellationToken">The independent export token; cooperative cancellation always stops the job.</param>
    /// <returns>True for a committed output, false for a skip, absent geometry or an observed individual failure.</returns>
    /// <remarks>The caller retains source ownership through completion. Model-export completion-observer failures
    /// are retained separately on the request after confirmed publication; other existing observers retain their
    /// previous behavior. Native controls must not be updated from a worker observer.</remarks>
    public async Task<bool> ExecuteAsync(ModelExportJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.ExportObserverFailure = null;
        try
        {
            if (request.SourceDump is { } sourceDump)
                return await _sourceDump.ExecuteAsync(sourceDump, request.InputOwner, cancellationToken).ConfigureAwait(false);
            if (request.Conversion is { } conversion)
            {
                var converted = await _conversion(conversion, cancellationToken).ConfigureAwait(false);
                request.InputOwner?.Capture(converted);
                try { request.ConversionCompleted!(converted); }
                finally
                {
                    if (request.InputOwner is null)
                        await ModelWorkflow.RetireReturnedResourcesAsync(converted).ConfigureAwait(false);
                }
                return converted.Items.Any(item => item.Outcome == ModelItemOutcome.Converted);
            }
            if (request.Package is { } package)
            {
                var packaged = await _package(package, cancellationToken).ConfigureAwait(false);
                request.InputOwner?.Capture(packaged);
                try { request.PackageCompleted!(packaged); }
                finally
                {
                    if (request.InputOwner is null)
                        await ModelWorkflow.RetireReturnedResourcesAsync(packaged).ConfigureAwait(false);
                }
                return packaged.Outcome == ModelItemOutcome.Converted;
            }
            if (request.Texture is { } texture)
            {
                await AweOperations.ExportModelTextureAsync(texture, cancellationToken).ConfigureAwait(false);
                return true;
            }
            var result = await AweOperations.ExportModelAsync(request.Export!, cancellationToken).ConfigureAwait(false);
            try { request.ExportCompleted?.Invoke(result); }
            catch (Exception observerFailure) { request.ExportObserverFailure = observerFailure; }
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

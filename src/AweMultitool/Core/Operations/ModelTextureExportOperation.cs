using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Executes the same prepared model-texture export for GUI jobs and the Granny CLI.</summary>
internal sealed class ModelTextureExportOperation : IExecutableOperation<ModelTextureExportRequest, string>
{
    /// <summary>Preserves game-specific naming while delegating encoded output and cancellation to Shared.</summary>
    /// <param name="request">The captured texture memory and output plan retained by the caller through completion.</param>
    /// <param name="cancellationToken">The independent job token; source navigation does not cancel accepted exports.</param>
    /// <returns>The committed PNG path. Failures propagate for the caller's selected or batch policy.</returns>
    public Task<string> ExecuteAsync(ModelTextureExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return GrannyTextureExporter.WriteAsync(request.Item, request.OutputRoot, request.RelativeSource, cancellationToken);
    }
}

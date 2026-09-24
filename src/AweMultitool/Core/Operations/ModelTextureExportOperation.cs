using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Executes the same prepared model-texture export for GUI jobs and the Granny CLI.</summary>
internal sealed class ModelTextureExportOperation : IExecutableOperation<ModelTextureExportRequest, string>
{
    /// <summary>Preserves game-specific naming while delegating encoded output and cancellation to Shared.</summary>
    /// <param name="request">The captured texture memory and output plan retained by the caller through completion.</param>
    /// <param name="cancellationToken">The independent job token; source navigation does not cancel accepted exports.</param>
    /// <returns>The committed PNG path. Failures propagate for the caller's selected or batch policy.</returns>
    public async Task<string> ExecuteAsync(ModelTextureExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Image is not { } image)
            return await GrannyTextureExporter.WriteAsync(request.Item!, request.OutputRoot, request.RelativeSource, cancellationToken).ConfigureAwait(false);
        var target = GrannyExportLayout.TexturePath(request.OutputRoot, request.RelativeSource, request.Ordinal, request.SourceName);
        var bytes = image.CopyContent();
        cancellationToken.ThrowIfCancellationRequested();
        await PngExporter.SaveEncodedAsync(bytes, target, overwrite: true, cancellationToken).ConfigureAwait(false);
        return target;
    }
}

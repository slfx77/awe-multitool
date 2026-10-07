using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts recovered OMT ranges to shared raw and PNG publication without loading the container.</summary>
internal sealed class CarvedAssetExportOperation : IExecutableOperation<CarvedAssetExportRequest, bool>
{
    /// <summary>Composes ordered recovered exports with the CLI's existing per-item failure policy.</summary>
    /// <returns>A shared sequential runner retaining each successful write or original recoverable failure.</returns>
    /// <remarks>The caller retains all source handles through completion. Unlike the native recovery pane,
    /// the command does not recover unsupported-format failures. Cancellation and observer failures propagate;
    /// already published outputs remain intact.</remarks>
    internal static SequentialOperation<CarvedAssetExportRequest, OperationAttempt<bool>> CreateCommandLineBatch() =>
        new(new RecoverableOperation<CarvedAssetExportRequest, bool>(new CarvedAssetExportOperation(),
            static error => error is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException));

    /// <summary>Copies or decodes one captured occurrence away from the caller's UI thread.</summary>
    /// <param name="request">The borrowed source handle, validated range and independent output plan.</param>
    /// <param name="cancellationToken">Cancels decoding, copying, encoding and the final publication boundary.</param>
    /// <returns>True after complete output is published; failures propagate for per-item reporting.</returns>
    public Task<bool> ExecuteAsync(CarvedAssetExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);

    /// <summary>Retains a bounded source cursor until Shared publishes the original bytes or decoded canvas.</summary>
    /// <param name="request">The borrowed captured occurrence; neither its handle nor source is disposed here.</param>
    /// <param name="cancellationToken">Cancellation observed before publication only.</param>
    /// <returns>True after the established filename has been completely written.</returns>
    private static async Task<bool> WriteAsync(CarvedAssetExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Asset);
        cancellationToken.ThrowIfCancellationRequested();
        var asset = request.Asset;
        using var input = new ReadOnlyFileRangeStream(request.Source, asset.Offset, asset.Length);
        var destination = ArchiveExtractionPath.Resolve(request.OutputDirectory, asset.SuggestedName + asset.Extension);
        if (asset.Kind == CarvedKind.Canvas)
        {
            var image = OmCvDecoder.Decode(input, asset.SuggestedName, out _, cancellationToken);
            await PngExporter.SavePngAsync(new DecodedImage(image.Width, image.Height, image.Rgba),
                destination, overwrite: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await StagedStreamExport.WriteAsync(input, destination, asset.Length, overwrite: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        return true;
    }
}

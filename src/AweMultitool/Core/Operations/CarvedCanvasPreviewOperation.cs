using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares recovered canvas pixels through the existing bounded archive image decoder.</summary>
/// <remarks>The scan owns the source throughout execution. This operation writes nothing, creates no
/// materialization, and leaves the owner's file cursor unchanged. Admission matches Files' image byte
/// and pixel limits plus the shared OMT canvas stride, palette, edge and aggregate decode limits.</remarks>
internal sealed class CarvedCanvasPreviewOperation : IExecutableOperation<CarvedCanvasPreviewRequest, DecodedImage>
{
    /// <summary>The existing Files preview ceiling for encoded image bytes.</summary>
    internal const long MaximumImageBytes = 64L * 1024 * 1024;
    /// <summary>The existing Files preview ceiling for decoded RGBA pixel area.</summary>
    internal const long MaximumPreviewPixels = 16L * 1024 * 1024;

    /// <summary>Decodes one captured occurrence off the UI thread without publishing stale or canceled pixels.</summary>
    /// <param name="request">The retained original handle and selected recovered canvas.</param>
    /// <param name="cancellationToken">Cancels metadata inspection, decoding and final result transfer.</param>
    /// <returns>Independent straight RGBA pixels; the caller owns presentation and source retirement.</returns>
    public Task<DecodedImage> ExecuteAsync(CarvedCanvasPreviewRequest request,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Prepare(request, cancellationToken), cancellationToken);

    /// <summary>Checks metadata before allocating decoded surfaces, then reads only the selected range.</summary>
    /// <param name="request">The borrowed original source and exact recovered canvas range.</param>
    /// <param name="token">Cancellation checked before reading and after complete pixel decoding.</param>
    /// <returns>Independent pixels without retaining or transferring source ownership.</returns>
    private static DecodedImage Prepare(CarvedCanvasPreviewRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Asset);
        token.ThrowIfCancellationRequested();
        var asset = request.Asset;
        if (asset.Kind != CarvedKind.Canvas)
            throw new ArgumentException("Canvas preview requires a recovered canvas.", nameof(request));
        if (asset.Length > MaximumImageBytes)
            throw new LocalizedPreviewException("Recovery.Preview.Limit");
        using var input = new ReadOnlyFileRangeStream(request.Source, asset.Offset, asset.Length);
        if (!OmCvDecoder.TryReadInfo(input, out var info, token))
            throw new InvalidDataException("The recovered range has no supported canvas header.");
        if (!ArchiveCanvasAdmission.Fits(info, MaximumPreviewPixels))
            throw new LocalizedPreviewException("Recovery.Preview.Limit");
        var pixels = OmCvDecoder.Decode(input, asset.SuggestedName, out _, token);
        token.ThrowIfCancellationRequested();
        return new DecodedImage(pixels.Width, pixels.Height, pixels.Rgba);
    }
}

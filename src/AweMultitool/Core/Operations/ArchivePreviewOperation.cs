using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares a materialized archive entry through existing image/WAVE readers and optional native media admission.</summary>
/// <remarks>The caller retains the immutable prepared file. Metadata cursors close before completion;
/// optional waveform readers open independently and remain owned by their consumers.</remarks>
internal sealed class ArchivePreviewOperation : IExecutableOperation<ArchivePreviewRequest, ArchivePreviewResult>
{
    /// <summary>Inspects the prepared file and decodes admitted image pixels away from the caller's thread.</summary>
    /// <param name="request">The borrowed immutable file and caller-selected pixel limit.</param>
    /// <param name="cancellationToken">Cancels file inspection, streamed canvas reads and results after synchronous image decoding.</param>
    /// <returns>Decoded pixels or admitted track metadata, with an optional independent WAVE waveform factory.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="IOException">The prepared file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The sniffed WAVE lacks readable required metadata.</exception>
    /// <exception cref="LocalizedPreviewException">The image is unsupported or exceeds the caller's pixel limit or bounded canvas storage policy.</exception>
    /// <exception cref="OperationCanceledException">The preview lifetime was canceled.</exception>
    public Task<ArchivePreviewResult> ExecuteAsync(
        ArchivePreviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Sniffs the prepared bytes, retaining legacy native WAVE admission and existing image decoders.</summary>
    /// <param name="request">The immutable file borrowed throughout inspection and decoding.</param>
    /// <param name="token">The preview lifetime, checked during metadata and canvas reads and around synchronous decoding.</param>
    /// <returns>A preview result without transferring or changing ownership of the prepared file.</returns>
    private static async Task<ArchivePreviewResult> PrepareAsync(ArchivePreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var preparedPath = request.PreparedPath;
        var header = new byte[12];
        using (var probe = File.OpenRead(preparedPath))
            _ = await probe.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false,
                cancellationToken: token).ConfigureAwait(false);
        if (WaveFile.IsWave(header))
        {
            WaveFile wave;
            using (var metadata = File.OpenRead(preparedPath)) wave = WaveFile.Read(metadata, token);
            var waveform = await WavePcmSourceAdapter.TryCreateFileFactoryAsync(preparedPath, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new ArchivePreviewResult(true, null, waveform, new MediaFileMetadata(wave.DisplayDuration, 1, 0));
        }

        if (OmCvDecoder.IsCanvas(header))
        {
            using var canvasStream = File.OpenRead(preparedPath);
            if (!OmCvDecoder.TryReadInfo(canvasStream, out var canvas, token))
                throw new LocalizedPreviewException("Archive.NoPreview");
            if (!ArchiveCanvasAdmission.Fits(canvas, request.MaximumPreviewPixels))
                throw new LocalizedPreviewException("Archive.PixelLimit");
            var pixels = OmCvDecoder.Decode(canvasStream, Path.GetFileName(preparedPath), out _, token);
            token.ThrowIfCancellationRequested();
            return new ArchivePreviewResult(false, pixels, null);
        }

        var info = LooseImageFile.Identify(preparedPath);
        if (info is null)
        {
            if (request.InspectNativeMedia is not { } inspect)
                throw new LocalizedPreviewException("Archive.NoPreview");
            token.ThrowIfCancellationRequested();
            var metadata = await inspect(preparedPath, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (metadata is null || metadata.AudioTrackCount == 0 && metadata.VideoTrackCount == 0)
                throw new LocalizedPreviewException("Archive.NoPreview");
            return new ArchivePreviewResult(false, null, null, metadata);
        }
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > request.MaximumPreviewPixels)
            throw new LocalizedPreviewException("Archive.PixelLimit");
        token.ThrowIfCancellationRequested();
        var image = LooseImageFile.Decode(preparedPath);
        token.ThrowIfCancellationRequested();
        return new ArchivePreviewResult(false, image, null);
    }
}

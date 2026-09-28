using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using System.Runtime.InteropServices;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares a materialized archive entry through existing GLB/image/WAVE readers and optional native media admission.</summary>
/// <remarks>The caller retains the immutable prepared file. Metadata cursors close before completion;
/// optional waveform readers open independently and remain owned by their consumers.</remarks>
internal sealed class ArchivePreviewOperation : IExecutableOperation<ArchivePreviewRequest, ArchivePreviewResult>
{
    /// <summary>Inspects the prepared file and decodes admitted image pixels away from the caller's thread.</summary>
    /// <param name="request">The borrowed immutable file and caller-selected pixel limit.</param>
    /// <param name="cancellationToken">Cancels file inspection, canvas/DDS reads, selected image-frame decoding and publication.</param>
    /// <returns>An owned GLB preparation, decoded pixels or admitted track metadata with an optional WAVE waveform factory.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="IOException">The prepared file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The GLB is malformed or over budget, or WAVE metadata is unreadable.</exception>
    /// <exception cref="LocalizedPreviewException">The image is unsupported or exceeds the caller's pixel limit or bounded canvas storage policy.</exception>
    /// <exception cref="OperationCanceledException">The preview lifetime was canceled.</exception>
    public Task<ArchivePreviewResult> ExecuteAsync(
        ArchivePreviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Sniffs prepared bytes and uses the existing bounded model, image and media preparation paths.</summary>
    /// <param name="request">The immutable file borrowed throughout inspection and decoding.</param>
    /// <param name="token">The preview lifetime, checked throughout metadata reads, image decoding and publication.</param>
    /// <returns>A preview result without transferring or changing ownership of the prepared file.</returns>
    private static async Task<ArchivePreviewResult> PrepareAsync(ArchivePreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var preparedPath = request.PreparedPath;
        var header = new byte[12];
        using (var probe = File.OpenRead(preparedPath))
            _ = await probe.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false,
                cancellationToken: token).ConfigureAwait(false);
        if (request.MipLevel != 0 && !DdsFile.IsDds(header))
            throw new NotSupportedException("This preview does not expose authored DDS mip levels.");
        if (request.FrameIndex != 0 && (DdsFile.IsDds(header) || OmCvDecoder.IsCanvas(header) || WaveFile.IsWave(header)))
            throw new NotSupportedException("This preview does not expose ordinary image frames.");
        if (header.AsSpan(0, 4).SequenceEqual("glTF"u8))
        {
            if (request.FrameIndex != 0)
                throw new NotSupportedException("This model preview does not expose ordinary image frames.");
            using var modelStream = File.OpenRead(preparedPath);
            var maximumBytes = Math.Min(request.MaximumModelBytes, new SceneGlbImportLimits().MaximumInputBytes);
            if (modelStream.Length > maximumBytes)
                throw new InvalidDataException("GLB preview exceeds its encoded byte limit.");
            var bytes = new byte[checked((int)modelStream.Length)];
            await modelStream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            var model = ModelPreviewPreparation.FromGlb(bytes, request.DisplayName, request.SourceIdentity, token);
            token.ThrowIfCancellationRequested();
            return new ArchivePreviewResult(false, null, null) { Model = model };
        }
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
            EnforceImageByteLimit(request, canvasStream.Length, token);
            if (!OmCvDecoder.TryReadInfo(canvasStream, out var canvas, token))
                throw new LocalizedPreviewException("Archive.NoPreview");
            if (!ArchiveCanvasAdmission.Fits(canvas, request.MaximumPreviewPixels))
                throw new LocalizedPreviewException("Archive.PixelLimit");
            var pixels = OmCvDecoder.Decode(canvasStream, Path.GetFileName(preparedPath), out _, token);
            token.ThrowIfCancellationRequested();
            return new ArchivePreviewResult(false, pixels, null);
        }

        using var imageStream = File.OpenRead(preparedPath);
        var isDds = DdsFile.IsDds(header);
        var maximumPixels = (int)Math.Min(request.MaximumPreviewPixels, Array.MaxLength / 4);
        var admitted = TryAdmitImage(imageStream, isDds, preparedPath, maximumPixels, token);
        if (admitted is null)
        {
            if (request.FrameIndex != 0)
                throw new NotSupportedException("This preview does not expose ordinary image frames.");
            // Platform preparation may transfer the file to an owning player. Release this probe first.
            await imageStream.DisposeAsync().ConfigureAwait(false);
            if (request.InspectNativeMedia is not { } inspect)
                throw new LocalizedPreviewException("Archive.NoPreview");
            token.ThrowIfCancellationRequested();
            var metadata = await inspect(preparedPath, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (metadata is null || metadata.AudioTrackCount == 0 && metadata.VideoTrackCount == 0)
                throw new LocalizedPreviewException("Archive.NoPreview");
            return new ArchivePreviewResult(false, null, null, metadata);
        }
        EnforceImageByteLimit(request, imageStream.Length, token);
        if (admitted == false)
            throw new LocalizedPreviewException("Archive.PixelLimit");
        token.ThrowIfCancellationRequested();
        CanvasImage image;
        DdsMipChainInfo? mips = null;
        string? mipDiagnostic = null;
        ImageFrameInspection? frames = null;
        string? frameDiagnostic = null;
        if (isDds)
        {
            image = DdsFile.ParseLevel(imageStream, request.MipLevel, Path.GetFileName(preparedPath), token);
            imageStream.Position = 0;
            try { mips = DdsImageDecoder.InspectMipChain(imageStream, token); }
            catch (Exception error) when (request.MipLevel == 0 && LooseImageFile.IsDecodeFailure(error))
            {
                mipDiagnostic = error.Message;
            }
        }
        else
        {
            // This decoder returns full-size pixels; thumbnail resizing is a separate shared operation.
            var framePolicy = new ImageFramePolicy(maximumPixels, int.MaxValue,
                request.MaximumImageFrames, request.MaximumDecodedFrameBytes);
            // The established first-frame path deliberately tolerates malformed later data. Broader
            // metadata discovery follows it and cannot invalidate already decoded first-frame pixels.
            var decoded = request.FrameIndex == 0
                ? ImageFrameDecoder.Decode(imageStream, maximumPixels, int.MaxValue, token)
                : ImageFrameDecoder.DecodeFrame(imageStream, request.FrameIndex, framePolicy, token);
            var rgba = MemoryMarshal.TryGetArray(decoded.Pixels, out var buffer) &&
                buffer.Offset == 0 && buffer.Count == buffer.Array!.Length
                ? buffer.Array : decoded.Pixels.ToArray();
            image = new CanvasImage(decoded.Width, decoded.Height, 32, rgba);
            try
            {
                frames = ImageFrameDecoder.InspectFrames(imageStream, framePolicy, token);
                if (request.FrameIndex != 0 && request.FrameIndex >= frames.FrameCount)
                    throw new InvalidDataException("The decoded frame is outside the subsequently admitted image-frame prefix.");
                frameDiagnostic = frames.Diagnostic;
            }
            catch (Exception error) when (request.FrameIndex == 0 && LooseImageFile.IsDecodeFailure(error))
            {
                frameDiagnostic = error.Message;
            }
        }
        token.ThrowIfCancellationRequested();
        return new ArchivePreviewResult(false, image, null)
        {
            Level = request.MipLevel, Mips = mips, MipDiagnostic = mipDiagnostic,
            FrameIndex = request.FrameIndex, Frames = frames, FrameDiagnostic = frameDiagnostic
        };
    }

    /// <summary>Applies encoded-byte admission only after the source is recognized as an image or canvas.</summary>
    /// <param name="request">The borrowed prepared file and optional image-specific byte policy.</param>
    /// <param name="length">The current prepared-file length, measured without reading its complete contents.</param>
    /// <param name="token">Cancels admission before any image pixels are decoded.</param>
    /// <exception cref="LocalizedPreviewException">The encoded image exceeds the caller's explicit byte limit.</exception>
    /// <exception cref="OperationCanceledException">The preview request was canceled.</exception>
    private static void EnforceImageByteLimit(ArchivePreviewRequest request, long length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.MaximumImageBytes is { } maximum && length > maximum)
            throw new LocalizedPreviewException("Archive.ImageByteLimit");
    }

    /// <summary>Admits dimensions without decoding pixels, preserving unknown-format fallback to native media.</summary>
    /// <param name="input">Borrowed prepared image at its first byte; its cursor is restored before returning.</param>
    /// <param name="isDds">Whether the already sniffed signature requires AWE's DDS interpretation.</param>
    /// <param name="path">The prepared filename, used only for DDS diagnostics.</param>
    /// <param name="maximumPixels">The caller's limit capped to a representable managed RGBA array.</param>
    /// <param name="token">Cancels metadata reads and prevents publication after source retirement.</param>
    /// <returns>True for admitted dimensions, false for oversized dimensions, or null for unreadable image metadata.</returns>
    private static bool? TryAdmitImage(Stream input, bool isDds, string path, int maximumPixels,
        CancellationToken token)
    {
        try
        {
            if (!isDds) return ImageFrameDecoder.Fits(input, maximumPixels, int.MaxValue, token);
            Span<byte> header = stackalloc byte[148];
            token.ThrowIfCancellationRequested();
            var count = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            token.ThrowIfCancellationRequested();
            var info = DdsFile.ReadInfo(header[..count], Path.GetFileName(path));
            return ImageFrameDecoder.FitsDimensions(info.Width, info.Height, maximumPixels, int.MaxValue);
        }
        catch (Exception error) when (LooseImageFile.IsDecodeFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
        finally { input.Position = 0; }
    }
}

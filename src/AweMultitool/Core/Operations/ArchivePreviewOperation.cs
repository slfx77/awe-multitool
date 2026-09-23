using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares an already materialized archive entry for native WAVE playback or image preview.</summary>
/// <remarks>The caller retains the immutable prepared file. Metadata cursors close before completion;
/// optional waveform readers open independently and remain owned by their consumers.</remarks>
internal sealed class ArchivePreviewOperation : IExecutableOperation<ArchivePreviewRequest, ArchivePreviewResult>
{
    /// <summary>Inspects the prepared file and decodes admitted image pixels away from the caller's thread.</summary>
    /// <param name="request">The borrowed immutable file and caller-selected pixel limit.</param>
    /// <param name="cancellationToken">Cancels file inspection and rejects results after synchronous image decoding.</param>
    /// <returns>Decoded pixels or native WAVE admission with an optional waveform factory.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="IOException">The prepared file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The sniffed WAVE lacks readable required metadata.</exception>
    /// <exception cref="LocalizedPreviewException">The image is unsupported or exceeds the caller's pixel limit.</exception>
    /// <exception cref="OperationCanceledException">The preview lifetime was canceled.</exception>
    public Task<ArchivePreviewResult> ExecuteAsync(
        ArchivePreviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Sniffs the prepared bytes, retaining legacy native WAVE admission and existing image decoders.</summary>
    /// <param name="request">The immutable file borrowed throughout inspection and decoding.</param>
    /// <param name="token">The preview lifetime, checked during metadata reads and around synchronous decoding.</param>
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
            var waveform = await WavePcmSourceAdapter.TryCreateFileFactoryAsync(preparedPath, token).ConfigureAwait(false);
            if (waveform is null)
            {
                // Preserve native-format admission for compressed and extended WAVE without reading sample bodies.
                using var metadata = File.OpenRead(preparedPath);
                _ = WaveFile.Read(metadata, token);
            }
            token.ThrowIfCancellationRequested();
            return new ArchivePreviewResult(true, null, waveform);
        }

        var info = LooseImageFile.Identify(preparedPath);
        if (info is null) throw new LocalizedPreviewException("Archive.NoPreview");
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > request.MaximumPreviewPixels)
            throw new LocalizedPreviewException("Archive.PixelLimit");
        token.ThrowIfCancellationRequested();
        var image = LooseImageFile.Decode(preparedPath);
        token.ThrowIfCancellationRequested();
        return new ArchivePreviewResult(false, image, null);
    }
}

using System.Globalization;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Playback;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;

namespace AweMultitool;

/// <summary>Prepares original audio occurrences for optional shared Windows-first artwork extraction.</summary>
/// <remarks>The caller's bounded thumbnail worker retains its browser lease through completion.
/// Original RIFF metadata is copied unchanged; no loop rendering, playback or companion search occurs.
/// Managed copying uses the existing 64 KiB buffer; each prepared input needs source-sized temporary disk.</remarks>
internal sealed class AudioArtworkProducer
{
    private readonly string _sourceId;
    private readonly ApplicationThumbnailCache? _cache;
    private readonly DecodedMediaProviderChain _mediaDecoders;
    private readonly AudioPreviewOperation _prepare = new();

    /// <summary>Borrows existing source identity and cache ownership without reading files.</summary>
    /// <param name="sourceId">The source identity from the retained browser snapshot.</param>
    /// <param name="cache">The window's common optional artwork cache.</param>
    /// <param name="mediaDecoders">The existing fallback chain for formats unavailable in the installed Windows codecs.</param>
    internal AudioArtworkProducer(string sourceId, ApplicationThumbnailCache? cache, DecodedMediaProviderChain mediaDecoders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        _sourceId = sourceId;
        _cache = cache;
        _mediaDecoders = mediaDecoders ?? throw new ArgumentNullException(nameof(mediaDecoders));
    }

    /// <summary>Applies the existing media-thumbnail input limit independently of interactive playback admission.</summary>
    /// <param name="reference">The indexed loose, live or recovered WAVE occurrence.</param>
    /// <returns>Whether artwork preparation fits the existing bounded thumbnail source policy.</returns>
    internal static bool CanRequestThumbnail(AudioRef reference) =>
        (reference.Info is not null || reference.PayloadKind == AudioPayloadKind.EncodedCandidate) &&
        reference.Length > 0 && reference.Length <= ArchiveThumbnailProducer.MaximumMediaBytes;

    /// <summary>Runs asynchronous preparation on the existing shared worker without waiting for UI dispatch.</summary>
    /// <param name="reference">The exact occurrence captured in the retained catalog.</param>
    /// <param name="cellPixels">The shared gallery's requested pixel ceiling.</param>
    /// <param name="cancellationToken">The worker's source and retirement lifetime.</param>
    /// <returns>Optional artwork with retained duration metadata, including the normal music-note fallback.</returns>
    internal ThumbnailContent Produce(AudioRef reference, int cellPixels, CancellationToken cancellationToken) =>
        ProduceAsync(reference, cellPixels, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Keeps an unchanged prepared RIFF file alive through hashing and native image extraction.</summary>
    /// <param name="reference">Original source pathname, range and occurrence identity.</param>
    /// <param name="cellPixels">The output extent supplied by the shared gallery.</param>
    /// <param name="token">Cancels preparation, hashing and artwork publication.</param>
    /// <returns>Independent pixels and immutable metadata after prepared-file cleanup.</returns>
    private async Task<ThumbnailContent> ProduceAsync(AudioRef reference, int cellPixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var metadata = reference.PayloadKind == AudioPayloadKind.EncodedCandidate
            ? null : new MediaFileMetadata(reference.Info?.DisplayDuration, 1, 0);
        if (!CanRequestThumbnail(reference)) return new ThumbnailContent(null, mediaMetadata: metadata);
        AudioPreviewSelection? prepared = null;
        try
        {
            prepared = await _prepare.ExecuteAsync(reference, token).ConfigureAwait(false);
            var occurrence = string.Create(CultureInfo.InvariantCulture,
                $"{reference.SourcePath.Length}:{reference.SourcePath}|{(int)reference.Origin}|{reference.Offset}|{reference.Length}|{reference.ChunkId}");
            var path = reference.RelativePath.Length > 0 ? reference.RelativePath : Path.GetFileName(reference.SourcePath);
            var identity = new AssetReference(_sourceId, path, occurrence);
            var name = reference.Origin == AudioOrigin.LooseFile ? Path.GetFileName(reference.SourcePath) : reference.Name;
            var input = new MediaDecoderInput(prepared.File.FilePath, Path.GetFileName(name), identity);
            if (prepared.Wave is { } wave)
                return await ReadPreparedAsync(input, new MediaFileMetadata(wave.DisplayDuration, 1, 0),
                    cellPixels, _cache, token).ConfigureAwait(false);
            var owner = prepared;
            prepared = null;
            var result = await WindowsFirstMediaThumbnail.ReadAsync(input, owner, _mediaDecoders,
                cellPixels, _cache, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var diagnostics = ArchiveThumbnailProducer.CreateDiagnostics(result.PosterFailure, result.DecodedDescription);
            if (result.Metadata.AudioTrackCount == 0)
                diagnostics.Add(DocumentText.Resource("AudioBrowser.NoAudioTrack"));
            return new ThumbnailContent(result.Metadata.AudioTrackCount > 0 ? result.Poster : null,
                diagnostics, result.Metadata);
        }
        catch (Exception error) when (error.Data.Contains(WindowsFirstMediaInput.RetirementDataKey) ||
                                      error.Data.Contains(WindowsFirstMediaInput.CleanupFailureDataKey) ||
                                      error.Data.Contains(DecodedMediaProviderChain.RetirementDataKey) ||
                                      error.Data.Contains(DecodedMediaProviderChain.CleanupFailureDataKey))
        {
            // Keep retryable retirement owners observable instead of publishing an ordinary negative tile.
            throw new InvalidOperationException("Audio thumbnail retirement is incomplete.", error);
        }
        catch (Exception error) when (IsArtworkFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return Unavailable(metadata, error);
        }
        finally
        {
            if (prepared is not null) await prepared.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Shares optional artwork handling with archive WAVE metadata without changing audio admission.</summary>
    /// <param name="input">The borrowed immutable original bytes, retained by the caller through completion.</param>
    /// <param name="metadata">Already admitted duration and audio track facts.</param>
    /// <param name="cellPixels">The shared output pixel ceiling.</param>
    /// <param name="cache">The existing optional per-application cache.</param>
    /// <param name="token">Cancels artwork and prevents stale metadata publication.</param>
    /// <returns>Artwork or the normal music-note fallback; optional failures do not mark the audio as unreadable.</returns>
    internal static async Task<ThumbnailContent> ReadPreparedAsync(MediaDecoderInput input, MediaFileMetadata metadata,
        int cellPixels, ApplicationThumbnailCache? cache, CancellationToken token)
    {
        try
        {
            var artwork = await NativeFileAudioArtwork.ReadCachedAsync(input, cellPixels, cache, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(artwork, mediaMetadata: metadata);
        }
        catch (Exception error) when (IsArtworkFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return Unavailable(metadata, error);
        }
    }

    /// <summary>Retains readable audio facts and a bounded native failure message for the metadata tooltip.</summary>
    /// <param name="metadata">Audio facts established before optional artwork extraction.</param>
    /// <param name="error">The failed optional preparation or artwork request.</param>
    /// <returns>A metadata-bearing fallback that preserves the tile's music-note glyph.</returns>
    private static ThumbnailContent Unavailable(MediaFileMetadata? metadata, Exception error) =>
        new(null, [DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])], metadata);

    /// <summary>Classifies optional file and native-artwork failures without swallowing cancellation or programming errors.</summary>
    /// <param name="error">The failure raised by preparation, storage or the installed Windows thumbnail provider.</param>
    /// <returns>Whether metadata can remain usable while artwork is unavailable.</returns>
    private static bool IsArtworkFailure(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or NotSupportedException or TimeoutException or System.Runtime.InteropServices.COMException;
}

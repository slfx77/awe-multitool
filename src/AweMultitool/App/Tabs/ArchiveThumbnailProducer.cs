using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Media.Video;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;

namespace AweMultitool;

/// <summary>Adapts exact cabinet records to existing image thumbnails and shared native media metadata/poster processing.</summary>
/// <remarks>Runs only on a bounded thumbnail worker. The caller retains the cabinet lease until the worker drains;
/// offscreen native inspection retires its own player without interactive tile playback. This adapter never
/// dispatches UI updates or changes source selection.</remarks>
internal sealed class ArchiveThumbnailProducer
{
    internal const long MaximumMediaBytes = 64L * 1024 * 1024;
    private readonly InstallShieldAssetSource _source;
    private readonly ApplicationThumbnailCache _cache;
    private readonly CabinetImageThumbnailProducer _images;
    private static readonly VideoPosterCachePolicy PosterPolicy = new("awt-cabinet-native-video-v1",
        NativeFileVideoPoster.CacheIdentity, "rgba8;square-pixels;no-tile-playback",
        NativeFileVideoPoster.RecipeId);

    /// <summary>Borrows the current source and common per-application cache without starting decoder work.</summary>
    /// <param name="source">The exact source retained by the shared thumbnail loader's lease.</param>
    /// <param name="cache">The existing 512 MiB application thumbnail storage owner.</param>
    internal ArchiveThumbnailProducer(InstallShieldAssetSource source, ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cache);
        _source = source;
        _cache = cache;
        _images = new CabinetImageThumbnailProducer(source, cache);
    }

    /// <summary>Uses filename hints only to schedule bounded candidates; actual bytes still determine decoding support.</summary>
    /// <param name="entry">The current exact cabinet record.</param>
    /// <returns>Whether existing image admission or bounded audio/video metadata is worth requesting.</returns>
    internal static bool CanRequestThumbnail(CabinetCatalogEntry entry) =>
        CabinetImageThumbnailProducer.CanRequestThumbnail(entry) ||
        entry.CanRead && entry.Length is > 0 and <= MaximumMediaBytes && entry.StoredLength is > 0 and <= MaximumMediaBytes &&
        CabinetAssetTypeHints.GetKindId(entry.OriginalPath) is "Audio" or "Video";

    /// <summary>Bridges the shared synchronous worker delegate to native asynchronous processing without UI-thread waits.</summary>
    /// <param name="reference">The source-leased exact record identity.</param>
    /// <param name="cellPixels">The shared gallery's positive device-pixel bound.</param>
    /// <param name="cancellationToken">The thumbnail/source retirement token.</param>
    /// <returns>Owned artwork and typed metadata; audio without artwork retains the normal music-note fallback.</returns>
    internal ThumbnailContent? Produce(AssetReference reference, int cellPixels, CancellationToken cancellationToken) =>
        ProduceAsync(reference, cellPixels, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Keeps one exact prepared media file through inspection, hashing and poster decoding, then retires it.</summary>
    /// <param name="reference">The complete record identity; duplicate names remain independent.</param>
    /// <param name="cellPixels">The requested thumbnail extent, at most the existing shared limit.</param>
    /// <param name="token">Cancellation observed before each bounded stage and publication.</param>
    /// <returns>Image pixels, audio metadata, or video pixels plus metadata after all file users have completed.</returns>
    private async Task<ThumbnailContent?> ProduceAsync(AssetReference reference, int cellPixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        var entry = _source.GetEntry(reference);
        if (cellPixels > VideoPoster.MaximumDimension || !CanRequestThumbnail(entry)) return null;
        if (CabinetImageThumbnailProducer.CanRequestThumbnail(entry))
        {
            var image = _images.Produce(reference, cellPixels, token);
            if (image is not null) return new ThumbnailContent(image);
        }
        await using var prepared = await CabinetEntryMaterialization.CreateAsync(_source, reference, token).ConfigureAwait(false);
        await using var guard = new FileStream(prepared.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var header = new byte[12];
        _ = await guard.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false,
            cancellationToken: token).ConfigureAwait(false);
        guard.Position = 0;
        MediaFileMetadata metadata;
        try
        {
            if (WaveFile.IsWave(header))
                metadata = new MediaFileMetadata(WaveFile.Read(guard, token).DisplayDuration, 1, 0);
            else metadata = await NativeFileMediaProbe.ReadAsync(prepared.FilePath, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or TimeoutException or
                                      System.Runtime.InteropServices.COMException)
        {
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(null,
                [DocumentText.Resource("Archive.NoPreview"), DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])]);
        }
        token.ThrowIfCancellationRequested();
        if (metadata.VideoTrackCount == 0) return new ThumbnailContent(null, mediaMetadata: metadata);
        try
        {
            var poster = await CachedVideoPoster.ReadPreparedFileAsync(prepared.FilePath, reference,
                Path.GetFileName(entry.OriginalPath), cellPixels, PosterPolicy, _cache,
                static (_, cancellation) =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    return ValueTask.CompletedTask;
                },
                async (_, pixels, cancellation) => await NativeFileVideoPoster.ReadAsync(prepared.FilePath, pixels,
                    cancellation).ConfigureAwait(false), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(poster, mediaMetadata: metadata);
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or TimeoutException or
                                      System.Runtime.InteropServices.COMException)
        {
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(null,
                [DocumentText.Resource("Archive.PosterUnavailable"), DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])],
                metadata);
        }
    }
}

using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Media.Playback;
using Slfx77.Multitool.Media.Video;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;

namespace AweMultitool;

/// <summary>Adapts exact Files records to shared image, Windows-first media and native model thumbnail processing.</summary>
/// <remarks>Runs on bounded thumbnail workers. The caller retains the archive lease until all workers drain;
/// offscreen native inspection retires its own player without interactive tile playback. Dispose this
/// producer after draining those workers and before releasing its lease. This adapter never dispatches UI
/// updates or changes source selection.</remarks>
internal sealed class ArchiveThumbnailProducer : IAsyncDisposable
{
    internal const long MaximumMediaBytes = 64L * 1024 * 1024;
    private readonly AssetBrowserCatalog _source;
    private readonly ApplicationThumbnailCache _cache;
    private readonly ArchiveImageThumbnailProducer _images;
    private readonly int? _picturePixels;
    private readonly DecodedMediaProviderChain _mediaDecoders;
    private readonly ArchiveModelThumbnailSource _models;

    /// <summary>Borrows the current source and common per-application cache without starting decoder work.</summary>
    /// <param name="source">The exact source retained by the shared thumbnail loader's lease.</param>
    /// <param name="cache">The existing 512 MiB application thumbnail storage owner.</param>
    /// <param name="mediaDecoders">The same optional provider chain used by the archive's interactive native player.</param>
    internal ArchiveThumbnailProducer(IArchiveAssetSource source, ApplicationThumbnailCache cache,
        DecodedMediaProviderChain mediaDecoders) : this(AssetBrowserCatalog.FromArchive(source), cache, mediaDecoders) { }

    /// <summary>Borrows an original folder or archive catalog under the existing thumbnail loader's source lease.</summary>
    /// <param name="source">The completed catalog projection; the caller owns its underlying source.</param>
    /// <param name="cache">The window's existing bounded artwork cache.</param>
    /// <param name="mediaDecoders">The same codec chain used by the interactive native player.</param>
    /// <param name="snapshot">The retained window source, used for independent native capture leases.</param>
    /// <param name="picturePixels">Optional maximum Files artwork extent. Other routes keep their requested size.</param>
    internal ArchiveThumbnailProducer(AssetBrowserCatalog source, ApplicationThumbnailCache cache,
        DecodedMediaProviderChain mediaDecoders, BrowserSnapshot? snapshot = null, int? picturePixels = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(mediaDecoders);
        _source = source;
        _cache = cache;
        _picturePixels = picturePixels;
        _images = new ArchiveImageThumbnailProducer(source, cache) { PreserveNativePixels = picturePixels.HasValue };
        _mediaDecoders = mediaDecoders;
        _models = new ArchiveModelThumbnailSource(source, cache, snapshot);
    }

    /// <summary>Uses filename hints only to schedule bounded candidates; actual bytes still determine decoding support.</summary>
    /// <param name="entry">The current exact archive record.</param>
    /// <returns>Whether existing image, media or model admission is worth requesting.</returns>
    internal static bool CanRequestThumbnail(ArchiveCatalogEntry entry) =>
        ArchiveModelThumbnailOperation.CanRequestThumbnail(entry) ||
        ArchiveImageThumbnailProducer.CanRequestThumbnail(entry) ||
        entry.CanRead && entry.Length is > 0 and <= MaximumMediaBytes && entry.StoredLength is > 0 and <= MaximumMediaBytes &&
        ArchiveAssetTypeHints.GetKindId(entry) is "Audio" or "Video";

    /// <summary>Schedules the same producer routes using the captured occurrence's metadata.</summary>
    internal ThumbnailWorkClass SelectWorkClass(AssetReference reference)
    {
        var entry = _source.GetEntry(reference);
        if (ArchiveModelThumbnailOperation.CanRequestThumbnail(entry))
        {
            return ThumbnailWorkClass.Scene;
        }

        return ArchiveImageThumbnailProducer.CanRequestThumbnail(entry)
            ? ThumbnailWorkClass.Picture
            : ThumbnailWorkClass.Media;
    }

    /// <summary>Produces a thumbnail on the selected worker. A picture miss is passed to the media worker.</summary>
    /// <param name="reference">The complete record identity; duplicate names remain independent.</param>
    /// <param name="cellPixels">The requested thumbnail extent, at most the existing shared limit.</param>
    /// <param name="token">Cancellation observed before each bounded stage and publication.</param>
    /// <returns>Image pixels, audio metadata, or video pixels plus metadata after all file users have completed.</returns>
    internal async ValueTask<ThumbnailContent?> ProduceAsync(AssetReference reference, int cellPixels,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        var entry = _source.GetEntry(reference);
        if (cellPixels > VideoPoster.MaximumDimension || !CanRequestThumbnail(entry)) return null;
        if (ArchiveModelThumbnailOperation.CanRequestThumbnail(entry))
        {
            try { return await _models.ProduceAsync(reference, cellPixels, token).ConfigureAwait(false); }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
            {
                token.ThrowIfCancellationRequested();
                return new ThumbnailContent(null, [DocumentText.Resource("Archive.ModelUnavailable"),
                    DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])]);
            }
        }
        if (ArchiveImageThumbnailProducer.CanRequestThumbnail(entry))
        {
            var image = _images.Produce(reference, _picturePixels ?? cellPixels, token);
            return image is null ? null : new ThumbnailContent(image);
        }

        return await ProduceMediaAsync(reference, entry, cellPixels, token).ConfigureAwait(false);
    }

    /// <summary>Probes the same occurrence as media after its picture decoder returns no thumbnail.</summary>
    internal ValueTask<ThumbnailContent?> ProducePictureMediaFallbackAsync(AssetReference reference, int cellPixels,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var entry = _source.GetEntry(reference);
        return cellPixels > VideoPoster.MaximumDimension || !CanRequestThumbnail(entry)
            ? ValueTask.FromResult<ThumbnailContent?>(null)
            : ProduceMediaAsync(reference, entry, cellPixels, token);
    }

    private async ValueTask<ThumbnailContent?> ProduceMediaAsync(AssetReference reference, ArchiveCatalogEntry entry,
        int cellPixels, CancellationToken token)
    {
        ArchiveEntryMaterialization? prepared = await ArchiveEntryMaterialization.CreateAsync(_source, reference, token).ConfigureAwait(false);
        try
        {
            await using (var guard = new FileStream(prepared.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var header = new byte[12];
                _ = await guard.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false,
                    cancellationToken: token).ConfigureAwait(false);
                if (WaveFile.IsWave(header))
                {
                    guard.Position = 0;
                    var wave = WaveFile.Read(guard, token);
                    token.ThrowIfCancellationRequested();
                    var waveInput = new MediaDecoderInput(prepared.FilePath, Path.GetFileName(entry.OriginalPath), reference);
                    return await AudioArtworkProducer.ReadPreparedAsync(waveInput,
                        new MediaFileMetadata(wave.DisplayDuration, 1, 0), cellPixels, _cache, token).ConfigureAwait(false);
                }
            }
            var input = new MediaDecoderInput(prepared.FilePath, Path.GetFileName(entry.OriginalPath), reference);
            var owner = prepared;
            // Shared owns this exact immutable input on entry, including failure and cancellation.
            prepared = null;
            var result = await WindowsFirstMediaThumbnail.ReadAsync(input, owner, _mediaDecoders,
                cellPixels, _cache, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(result.Poster, CreateDiagnostics(result.PosterFailure, result.DecodedDescription), result.Metadata);
        }
        catch (Exception error) when (error.Data.Contains(WindowsFirstMediaInput.RetirementDataKey) ||
                                      error.Data.Contains(WindowsFirstMediaInput.CleanupFailureDataKey) ||
                                      error.Data.Contains(DecodedMediaProviderChain.RetirementDataKey) ||
                                      error.Data.Contains(DecodedMediaProviderChain.CleanupFailureDataKey))
        {
            // The shared worker catches ordinary format errors. Keep a live retirement owner observable instead
            // of letting that handler replace the original failure and its retryable owner with a negative tile.
            throw new InvalidOperationException("Archive media thumbnail retirement is incomplete.", error);
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or TimeoutException or
                                      System.Runtime.InteropServices.COMException)
        {
            token.ThrowIfCancellationRequested();
            return new ThumbnailContent(null,
                [DocumentText.Resource("Archive.NoPreview"), DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])]);
        }
        finally
        {
            if (prepared is not null) await prepared.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Drains native model capture after the shared worker stops using this producer.</summary>
    /// <returns>Completion after owned native resources retire; the caller still owns the source lease.</returns>
    public ValueTask DisposeAsync() => _models.DisposeAsync();

    /// <summary>Preserves metadata and unsupported occurrences through bounded expressions resolved by the existing live catalog.</summary>
    /// <param name="posterFailure">A capture failure after successful media admission.</param>
    /// <param name="description">The selected decoder's complete track catalog, including unsupported occurrences.</param>
    /// <returns>At most nineteen localized/raw messages, below the shared thumbnail text budget.</returns>
    internal static List<DocumentText> CreateDiagnostics(Exception? posterFailure, DecodedMediaDescription? description)
    {
        List<DocumentText> messages = [];
        if (posterFailure is not null)
        {
            messages.Add(DocumentText.Resource("Archive.PosterUnavailable"));
            messages.Add(DocumentText.Raw(posterFailure.Message[..Math.Min(posterFailure.Message.Length, 2048)]));
        }
        var unsupported = description?.Tracks.Where(track => !track.IsSupported).ToArray() ?? [];
        foreach (var track in unsupported.Take(16))
        {
            var reason = string.IsNullOrWhiteSpace(track.UnsupportedReason)
                ? DocumentText.Resource("Playback.Tracks.Unsupported")
                : DocumentText.Raw(track.UnsupportedReason[..Math.Min(track.UnsupportedReason.Length, 512)]);
            messages.Add(DocumentText.Resource("Archive.UnsupportedMediaTrack", track.Id[..Math.Min(track.Id.Length, 128)],
                track.Codec[..Math.Min(track.Codec.Length, 96)], reason));
        }
        if (unsupported.Length > 16)
            messages.Add(DocumentText.Resource("Archive.AdditionalUnsupportedTracks", unsupported.Length - 16));
        return messages;
    }
}

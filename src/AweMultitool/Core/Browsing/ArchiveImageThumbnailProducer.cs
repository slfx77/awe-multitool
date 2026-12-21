using System.Runtime.ExceptionServices;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;
using Slfx77.Multitool.Media.Video;

namespace AweMultitool.Core.Browsing;

/// <summary>Produces bounded first-frame artwork from one exact record's immutable prepared file.</summary>
/// <remarks>The browser worker retains the source lease and window cache owner. The existing materialization
/// owner captures at most 16 MiB of temporary disk and retires it before this adapter returns; copying and
/// hashing use bounded buffers without retaining the encoded payload in memory. Shared identifies actual bytes; DDS uses the existing
/// native top-mip reader and OMT canvases use the existing streamed OmCv decoder. External palettes,
/// companions and animation playback are not part of this recipe.</remarks>
public sealed class ArchiveImageThumbnailProducer
{
    /// <summary>Let the realized Files tile enlarge tiny source pixels at its current zoom.</summary>
    public bool PreserveNativePixels { get; init; }

    /// <summary>The decoder, first-frame and CanvasThumbnailer fitting recipe; pixel changes require a new version.</summary>
    public const string RecipeVersion = "awt-archive-image-first-frame-canvas-fit-v3";
    /// <summary>The independent maximum stored and expanded record lengths, checked before source reads.</summary>
    public const int MaximumPayloadBytes = 16 * 1024 * 1024;
    /// <summary>The maximum identified source pixel count before full image decoding.</summary>
    public const int MaximumSourcePixels = TextureThumbnailDecoder.MaximumSourcePixels;
    /// <summary>The maximum identified width or height before full image decoding.</summary>
    public const int MaximumSourceEdge = TextureThumbnailDecoder.MaximumSourceEdge;
    /// <summary>The maximum requested device-pixel cell edge, bounding fitted RGBA to 16 MiB.</summary>
    public const int MaximumCellPixels = 2048;

    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private readonly AssetBrowserCatalog _source;
    private readonly ApplicationThumbnailCache? _cache;
    private readonly string _recipe;
    private readonly Func<Stream, string, CancellationToken, DecodedImage> _decode;

    /// <summary>Borrows source and optional application storage without opening payloads or cache files.</summary>
    /// <param name="source">The exact opened archive retained by the caller's source lease.</param>
    /// <param name="cache">The window's common cache owner, or null for bounded uncached generation.</param>
    public ArchiveImageThumbnailProducer(IArchiveAssetSource source, ApplicationThumbnailCache? cache)
        : this(AssetBrowserCatalog.FromArchive(source), cache, RecipeVersion, DecodeOwned) { }

    /// <summary>Borrows a folder or archive catalog for the existing bounded image and cache pipeline.</summary>
    /// <param name="source">The catalog whose caller retains its original source lease until workers drain.</param>
    /// <param name="cache">The existing optional application cache owner.</param>
    public ArchiveImageThumbnailProducer(AssetBrowserCatalog source, ApplicationThumbnailCache? cache)
        : this(source, cache, RecipeVersion, DecodeOwned) { }

    /// <summary>Retains a versioned decode seam for cache-hit and cancellation tests after real admission checks.</summary>
    /// <param name="source">The caller-owned opened archive.</param>
    /// <param name="cache">Optional window-owned storage.</param>
    /// <param name="recipe">The exact versioned decode and fit identity.</param>
    /// <param name="decode">Borrows the same prepared stream that was identified and hashed; never disposes or retains it.</param>
    internal ArchiveImageThumbnailProducer(IArchiveAssetSource source, ApplicationThumbnailCache? cache,
        string recipe, Func<Stream, string, CanvasImage> decode)
        : this(AssetBrowserCatalog.FromArchive(source), cache, recipe, (payload, name, _) => TextureThumbnailDecoder.FromCanvas(decode(payload, name)))
    {
        ArgumentNullException.ThrowIfNull(decode);
    }

    /// <summary>Retains a decoder that can observe cancellation inside supported streamed canvas reads.</summary>
    /// <param name="source">The caller-owned archive.</param>
    /// <param name="cache">The optional window cache.</param>
    /// <param name="recipe">The versioned decode and fit identity.</param>
    /// <param name="decode">Borrows the immutable prepared stream at zero with the request cancellation token.</param>
    private ArchiveImageThumbnailProducer(AssetBrowserCatalog source, ApplicationThumbnailCache? cache,
        string recipe, Func<Stream, string, CancellationToken, DecodedImage> decode)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipe);
        ArgumentNullException.ThrowIfNull(decode);
        _source = source;
        _cache = cache;
        _recipe = recipe;
        _decode = decode;
    }

    /// <summary>Provides a metadata-only scheduling hint without treating a filename as decoder authority.</summary>
    /// <param name="entry">An archive catalog record; no payload is read by this method.</param>
    /// <returns>Whether bounded OMT canvas records or common image and engine image-alias suffixes merit a worker request.</returns>
    /// <remarks>Filename hints share the browser's Image and Texture classification. Declared OMT canvas records remain
    /// eligible without a suffix; other OMT records retain their existing filename hint rather than using the declared display kind.
    /// Other records with unknown suffixes retain generic artwork. Produce still sniffs actual bytes when called directly,
    /// and a misleading supported suffix cannot make non-image bytes decode as an image.</remarks>
    public static bool CanRequestThumbnail(ArchiveCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!FitsRecordPolicy(entry)) return false;
        if (entry.OmtEntry?.Type == OmtFile.CanvasType) return true;
        return ArchiveAssetTypeHints.GetKindId(entry.OriginalPath) is "Image" or "Texture";
    }

    /// <summary>Reads one record and returns existing artwork or bounded first-frame pixels fitted to the cell.</summary>
    /// <param name="reference">The exact source and record identity emitted by the opened catalog.</param>
    /// <param name="cellPixels">A positive device-pixel edge; requests above the explicit limit return null.</param>
    /// <param name="cancellationToken">Cancels source admission, between bounded stages and before publication.</param>
    /// <returns>Independent straight-alpha RGBA pixels, or null for unsupported, malformed or oversized artwork.</returns>
    /// <exception cref="ArgumentException">The source or record reference is foreign or invented.</exception>
    /// <exception cref="NotSupportedException">The reference includes an unsupported occurrence qualifier.</exception>
    /// <exception cref="ObjectDisposedException">The caller released the source before this request completed.</exception>
    /// <exception cref="IOException">Source access, temporary preparation or owned-file cleanup failed.</exception>
    /// <exception cref="AggregateException">Preparation and cleanup both failed.</exception>
    /// <exception cref="OperationCanceledException">The request or caller's source session was canceled.</exception>
    /// <remarks>Even hits read and hash actual record bytes. Source stamp checks precede cache access; same-size,
    /// timestamp-preserving changes seen by the reader change the content hash. Capture and hashing observe
    /// cancellation between bounded reads; OmCv, DDS, shared ordinary-image decoding and fitting receive the
    /// same token. Validation, hashing and decoding borrow the same immutable snapshot, which is removed
    /// before pixels are returned. Call from the browser worker, not the UI thread.</remarks>
    public DecodedImage? Produce(AssetReference reference, int cellPixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        // Keep reference rejection outside malformed-payload handling: occurrence qualifiers must not fall back.
        var entry = _source.GetEntry(reference);
        if (cellPixels > MaximumCellPixels || !FitsRecordPolicy(entry)) return null;

        return ProduceAsync(entry, cellPixels, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>Completes existing materialization and retires it before publishing pixels or rethrowing cancellation.</summary>
    /// <param name="entry">The already admitted exact source occurrence.</param>
    /// <param name="cellPixels">The admitted fit edge.</param>
    /// <param name="cancellationToken">Cancels capture, processing and publication.</param>
    /// <returns>Independent fitted pixels, or null for declined artwork.</returns>
    private async Task<DecodedImage?> ProduceAsync(ArchiveCatalogEntry entry, int cellPixels,
        CancellationToken cancellationToken)
    {
        ArchiveEntryMaterialization prepared;
        try
        {
            prepared = await ArchiveEntryMaterialization.CreateAsync(_source, entry.Reference, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when ((error is InvalidDataException or NotSupportedException or EndOfStreamException) &&
                                      !error.Data.Contains("ArchiveEntryMaterialization.CleanupFailure"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        DecodedImage? result = null;
        ExceptionDispatchInfo? failure = null;
        try
        {
            result = await ProducePreparedAsync(prepared.FilePath, entry, cellPixels, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
        try { await prepared.DisposeAsync().ConfigureAwait(false); }
        catch (Exception cleanupFailure)
        {
            if (failure is not null) failure.SourceException.Data["ArchiveImageThumbnailProducer.CleanupFailure"] = cleanupFailure;
            else if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException("Thumbnail input cleanup was canceled.", cleanupFailure, cancellationToken);
            else throw;
        }
        failure?.Throw();
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Uses one protected prepared stream for admission, exact content identity and first-frame decoding.</summary>
    /// <param name="path">The immutable file retained by the outer materialization owner.</param>
    /// <param name="entry">Original metadata, never replaced by the temporary file identity.</param>
    /// <param name="cellPixels">The admitted fit edge.</param>
    /// <param name="cancellationToken">Cancels bounded hashing and all decoder stages.</param>
    /// <returns>Independent cached or newly fitted pixels.</returns>
    private async Task<DecodedImage?> ProducePreparedAsync(string path, ArchiveCatalogEntry entry, int cellPixels,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            VideoPosterContentHash.BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (!FitsImagePolicy(input, entry.OriginalPath, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
            cancellationToken.ThrowIfCancellationRequested();
            var key = _cache is null ? null : CreateKey(entry, cellPixels,
                await VideoPosterContentHash.ReadAsync(input, null, cancellationToken).ConfigureAwait(false));
            cancellationToken.ThrowIfCancellationRequested();
            var cache = key is null ? null : _cache?.TryOpen(cancellationToken);
            if (cache?.TryRead(key!, cancellationToken) is { } hit)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return hit;
            }
            input.Position = 0;
            var decoded = _decode(input, entry.OriginalPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var result = PreserveNativePixels
                ? ImageThumbnailFitter.FitForGallery(decoded, cellPixels, cancellationToken)
                : ImageThumbnailFitter.Fit(decoded, cellPixels, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (key is not null) cache?.TryStore(key, result, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception error) when (LooseImageFile.IsDecodeFailure(error))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Rejects stored and expanded payload sizes before invoking the larger native source limit.</summary>
    /// <param name="entry">The source's immutable native record.</param>
    /// <returns>Whether both positive record sizes and the native offset fit thumbnail admission.</returns>
    private static bool FitsRecordPolicy(ArchiveCatalogEntry entry) => entry.CanRead &&
        entry.Length is > 0 and <= MaximumPayloadBytes && entry.StoredLength is > 0 and <= MaximumPayloadBytes;

    /// <summary>Identifies dimensions from the prepared stream before any complete pixel surface is allocated.</summary>
    /// <param name="input">The bounded immutable snapshot, borrowed without changing its position.</param>
    /// <param name="name">The authored label used only for DDS diagnostics.</param>
    /// <param name="token">Cancels shared metadata decoding.</param>
    /// <returns>Whether positive dimensions fit both source bounds.</returns>
    private static bool FitsImagePolicy(Stream input, string name, CancellationToken token)
    {
        if (IsCanvas(input, token))
            return OmCvDecoder.TryReadInfo(input, out var canvas, token) &&
                ArchiveCanvasAdmission.Fits(canvas, MaximumSourcePixels);
        return TextureThumbnailDecoder.Fits(input, name, token);
    }

    /// <summary>Encodes exact source, record and content identity with explicit field lengths and no companion inputs.</summary>
    /// <param name="entry">The immutable original descriptor and exact record identity.</param>
    /// <param name="cellPixels">The requested fit edge.</param>
    /// <param name="contentHash">The SHA-256 of the exact immutable bytes subsequently decoded.</param>
    /// <returns>A complete key, or null when textual identity cannot fit the shared strict UTF-8 bound.</returns>
    private ThumbnailCacheKey? CreateKey(ArchiveCatalogEntry entry, int cellPixels, ReadOnlySpan<byte> contentHash)
    {
        string[] fields = [PreserveNativePixels ? "awt-cabinet-native-key-v1" : "awt-cabinet-thumbnail-key-v1",
            _recipe, _source.SourcePath, _source.CatalogFingerprint,
            entry.Reference.SourceId, entry.Reference.Path, entry.OriginalPath, "companions:none"];
        try
        {
            long length = 96;
            foreach (var field in fields) length += 5L + IdentityEncoding.GetByteCount(field);
            if (length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
            using var bytes = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(bytes, IdentityEncoding, leaveOpen: true))
            {
                foreach (var field in fields) writer.Write(field);
                writer.Write(entry.Index);
                writer.Write(entry.Volume);
                writer.Write(entry.Offset);
                writer.Write(entry.Length);
                writer.Write(entry.StoredLength);
                writer.Write(entry.IsCompressed);
                writer.Write(cellPixels);
                writer.Write(contentHash);
            }
            return new ThumbnailCacheKey(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        }
        catch (EncoderFallbackException) { return null; }
    }

    /// <summary>Decodes the admitted OMT canvas, DDS top mip or one Shared frame from exactly the owned record bytes.</summary>
    /// <param name="stream">The same identified and hashed snapshot, borrowed at zero.</param>
    /// <param name="name">The diagnostic label, never a decoder selector.</param>
    /// <param name="cancellationToken">Cancels OmCv, DDS and shared ordinary-image metadata and pixel reads.</param>
    /// <returns>An owned straight-alpha canvas.</returns>
    private static DecodedImage DecodeOwned(Stream stream, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsCanvas(stream, cancellationToken))
            return TextureThumbnailDecoder.FromCanvas(OmCvDecoder.Decode(stream, name, out _, cancellationToken));
        return TextureThumbnailDecoder.Decode(stream, name, cancellationToken);
    }

    /// <summary>Sniffs the canvas signature without retaining bytes or moving the borrowed stream's cursor.</summary>
    /// <param name="input">The prepared seekable input.</param>
    /// <param name="token">Cancellation around the fixed-size header read.</param>
    /// <returns>Whether the original bytes carry an OmCv or OmMC signature.</returns>
    private static bool IsCanvas(Stream input, CancellationToken token)
    {
        var position = input.Position;
        try
        {
            token.ThrowIfCancellationRequested();
            Span<byte> header = stackalloc byte[4];
            var count = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            token.ThrowIfCancellationRequested();
            return OmCvDecoder.IsCanvas(header[..count]);
        }
        finally { input.Position = position; }
    }
}

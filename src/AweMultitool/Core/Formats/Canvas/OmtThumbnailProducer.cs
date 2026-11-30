using System.Text;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Produces OMT gallery artwork from the exact leaf bytes used by its persistent identity.</summary>
/// <remarks>The source is borrowed and remains captured by the gallery worker. This producer never
/// reopens its file, copies the whole container, or owns its lifetime. OmCv palettes and transparency
/// are inside the leaf; this recipe has no external companions. Limits govern cache eligibility;
/// other images retain the existing uncached decoder and fitting behavior. Eligible leaves use Shared's
/// immutable temporary snapshot for both hashing and decoding; bounded disk copying replaces the encoded
/// managed allocation even on cache hits. Every snapshot is disposed before returning artwork.</remarks>
public sealed class OmtThumbnailProducer
{
    /// <summary>The decoder and CanvasThumbnailer recipe; change it whenever produced pixels change.</summary>
    public const string RecipeVersion = "awt-omcv-canvas-fit-v1";
    /// <summary>The largest leaf copied for persistent identity and decoding.</summary>
    public const int MaximumCachedPayloadBytes = OmtTextureSource.MaximumPayloadSnapshotBytes;
    /// <summary>The largest eligible decoded source edge; larger inputs use the existing uncached path.</summary>
    public const int MaximumCachedSourceEdge = 8192;
    /// <summary>The combined raw surface and RGBA payload admitted for cached decoding.</summary>
    public const long MaximumCachedDecodeBytes = 64L * 1024 * 1024;
    /// <summary>The largest cached thumbnail edge, fitting the shared cache's 16 MiB pixel bound.</summary>
    public const int MaximumCachedCellPixels = 2048;

    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private readonly OmtTextureSource _source;
    private readonly ApplicationThumbnailCache? _cache;
    private readonly string _recipe;
    private readonly Func<Stream, string, CancellationToken, CanvasImage> _decode;

    /// <summary>Retains the opened source and an optional window-owned persistent cache.</summary>
    /// <param name="source">The actual opened source; its leaf bytes remain the decoding authority.</param>
    /// <param name="cache">The cache opened lazily by the gallery worker, or null for uncached generation.</param>
    public OmtThumbnailProducer(OmtTextureSource source, ApplicationThumbnailCache? cache)
        : this(source, cache, RecipeVersion, DecodeOwned) { }

    /// <summary>Retains a versioned decoder boundary for portable hit, ownership and cancellation checks.</summary>
    /// <param name="source">The opened source retained by the worker.</param>
    /// <param name="cache">Optional persistent storage owner.</param>
    /// <param name="recipe">The exact decoding and fitting recipe identity.</param>
    /// <param name="decode">Borrows the immutable leaf stream at zero; never disposes or retains it.</param>
    internal OmtThumbnailProducer(OmtTextureSource source, ApplicationThumbnailCache? cache, string recipe,
        Func<Stream, string, CanvasImage> decode)
        : this(source, cache, recipe, (input, name, _) => decode(input, name))
    {
        ArgumentNullException.ThrowIfNull(decode);
    }

    /// <summary>Retains the existing decoder with the current request's cancellation lifetime.</summary>
    /// <param name="source">The borrowed original container owner.</param>
    /// <param name="cache">The optional application cache.</param>
    /// <param name="recipe">The unchanged decoding and fitting recipe identity.</param>
    /// <param name="decode">Borrows the same immutable snapshot used for content identity.</param>
    private OmtThumbnailProducer(OmtTextureSource source, ApplicationThumbnailCache? cache, string recipe,
        Func<Stream, string, CancellationToken, CanvasImage> decode)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipe);
        ArgumentNullException.ThrowIfNull(decode);
        _source = source;
        _cache = cache;
        _recipe = recipe;
        _decode = decode;
    }

    /// <summary>Returns existing artwork or decodes and fits one image without changing source ownership.</summary>
    /// <param name="reference">The exact source occurrence, including its offset, length and origin.</param>
    /// <param name="cellPixels">The requested device-pixel cell edge used by CanvasThumbnailer.</param>
    /// <param name="cancellationToken">Cancels before work, between stages and before cache or UI publication.</param>
    /// <returns>Owned straight-alpha RGBA pixels, independent of the source container.</returns>
    /// <exception cref="ArgumentException">The reference belongs to another source or the cell is invalid.</exception>
    /// <exception cref="InvalidDataException">The leaf range or existing decoder input is malformed.</exception>
    /// <exception cref="OperationCanceledException">The source or request has been canceled.</exception>
    /// <remarks>Streamed decoding observes cancellation internally. The bounded cached decoder and fitter
    /// have checks between stages; the shared loader additionally rejects obsolete generations and recycled tiles.</remarks>
    public DecodedImage Produce(CanvasRef reference, int cellPixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReference(reference);
        if (_cache is null || reference.Length > MaximumCachedPayloadBytes || cellPixels > MaximumCachedCellPixels)
            return FitUncached(reference, cellPixels, cancellationToken);

        // This bounded leaf snapshot is both the content fingerprint and decoder input. Never hash
        // borrowed bytes and then decode another read that could observe a different backing array.
        using var payload = CapturePayload(reference, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Eligible(payload.Stream, cellPixels, cancellationToken)) return FitUncached(reference, cellPixels, cancellationToken);
        var key = CreateKey(reference, cellPixels, Convert.FromHexString(payload.Sha256));
        if (key is null) return FitUncached(reference, cellPixels, cancellationToken);
        var cache = _cache.TryOpen(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (cache?.TryRead(key, cancellationToken) is { } hit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return hit;
        }
        payload.Stream.Position = 0;
        var decoded = _decode(payload.Stream, reference.Name, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var fitted = CanvasThumbnailer.FitDecoded(decoded, cellPixels, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        cache?.TryStore(key, fitted, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return fitted;
    }

    /// <summary>Copies and hashes one exact leaf through bounded Shared storage, releasing its original read before decoding.</summary>
    /// <param name="reference">The already admitted cache-eligible occurrence.</param>
    /// <param name="cancellationToken">Cancels copying, hashing and snapshot completion.</param>
    /// <returns>The caller-owned immutable snapshot, positioned at zero.</returns>
    /// <exception cref="EndOfStreamException">The original source ends before its captured leaf extent.</exception>
    private SeekableInputSnapshot CapturePayload(CanvasRef reference, CancellationToken cancellationToken)
    {
        using var input = _source.OpenPayload(reference, cancellationToken);
        var snapshot = SeekableInputSnapshot.Create(input, reference.Length, cancellationToken);
        if (snapshot.Length == reference.Length) return snapshot;
        snapshot.Dispose();
        throw new EndOfStreamException("The canvas payload ended before its declared extent.");
    }

    /// <summary>Rejects malformed ranges and unrelated occurrences before reading any payload bytes.</summary>
    /// <param name="reference">The proposed occurrence.</param>
    /// <exception cref="ArgumentException">The occurrence is not owned by this source.</exception>
    /// <exception cref="InvalidDataException">The payload range exceeds the opened container.</exception>
    private void ValidateReference(CanvasRef reference)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (reference.Origin is not (CanvasOrigin.LiveChunk or CanvasOrigin.Recovered) ||
            !string.Equals(reference.SourcePath, _source.Path, comparison))
            throw new ArgumentException("The thumbnail occurrence does not belong to the opened OMT source.", nameof(reference));
        if (reference.Offset < 0 || reference.Length <= 0 ||
            reference.Offset > _source.Length - (long)reference.Length)
            throw new InvalidDataException("The thumbnail occurrence exceeds the opened OMT container.");
    }

    /// <summary>Checks persistence limits using the actual payload header instead of stale catalog metadata.</summary>
    /// <param name="payload">The immutable leaf stream, never the entire container.</param>
    /// <param name="cellPixels">The requested thumbnail edge.</param>
    /// <param name="cancellationToken">Cancels bounded header reads.</param>
    /// <returns>Whether the additional cache snapshot, decode and output allocations fit this pilot.</returns>
    private static bool Eligible(Stream payload, int cellPixels, CancellationToken cancellationToken)
    {
        if (payload.Length > MaximumCachedPayloadBytes || cellPixels > MaximumCachedCellPixels ||
            !OmCvDecoder.TryReadInfo(payload, out var info, cancellationToken) || info.Omt is null) return false;
        return info.Width <= MaximumCachedSourceEdge && info.Height <= MaximumCachedSourceEdge &&
               (long)info.Width * info.Height * 4 + (long)info.Omt.RowBytes * info.Height <= MaximumCachedDecodeBytes;
    }

    /// <summary>Encodes complete versioned occurrence fields and the same-read leaf fingerprint without ambiguous joins.</summary>
    /// <param name="reference">The exact directory or recovered occurrence.</param>
    /// <param name="cellPixels">The requested device-pixel size.</param>
    /// <param name="fingerprint">The SHA-256 bytes of the immutable leaf subsequently passed to the decoder.</param>
    /// <returns>A bounded identity, or null when path/text identity cannot be represented safely.</returns>
    private ThumbnailCacheKey? CreateKey(CanvasRef reference, int cellPixels, ReadOnlySpan<byte> fingerprint)
    {
        string[] fields;
        try
        {
            fields = ["awt-omt-thumbnail-key-v1", _recipe, Path.GetFullPath(_source.Path),
            reference.SourcePath, reference.Name, reference.RelativeDirectory, "companions:none"];
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        try
        {
            long length = 64;
            foreach (var field in fields) length += 5L + IdentityEncoding.GetByteCount(field);
            if (length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
            using var bytes = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(bytes, IdentityEncoding, leaveOpen: true))
            {
                foreach (var field in fields) writer.Write(field);
                writer.Write((int)reference.Origin);
                writer.Write(reference.ChunkId);
                writer.Write(reference.Offset);
                writer.Write(reference.Length);
                writer.Write(cellPixels);
                writer.Write(fingerprint);
            }
            return new ThumbnailCacheKey(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        }
        catch (EncoderFallbackException) { return null; }
    }

    /// <summary>Preserves the existing source decoder when persistence is unavailable or ineligible.</summary>
    /// <param name="reference">An already range-checked source occurrence.</param>
    /// <param name="cellPixels">The requested edge, retaining all existing fitting behavior.</param>
    /// <param name="cancellationToken">Cancels streamed decoding and checks around fitting.</param>
    /// <returns>Owned fitted pixels without opening persistent storage.</returns>
    private DecodedImage FitUncached(CanvasRef reference, int cellPixels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = _source.Decode(reference, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var fitted = CanvasThumbnailer.FitDecoded(image, cellPixels, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return fitted;
    }

    /// <summary>Uses the existing streamed OmCv decoder directly on the immutable leaf.</summary>
    /// <param name="payload">The borrowed snapshot containing the exact bytes included in persistent identity.</param>
    /// <param name="name">The source label retained for existing decoder diagnostics.</param>
    /// <param name="cancellationToken">Cancels source reads, scanline decoding and pixel conversion.</param>
    /// <returns>The unchanged decoded canvas.</returns>
    private static CanvasImage DecodeOwned(Stream payload, string name, CancellationToken cancellationToken) =>
        OmCvDecoder.Decode(payload, name, out _, cancellationToken);
}

using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Browsing;

/// <summary>Reuses persistent artwork for loose images without changing their decoder or fitting behavior.</summary>
/// <remarks>The existing gallery worker owns scheduling and cancellation; the application owns the optional
/// cache. Eligible files are copied once into a bounded snapshot used for both content identity and decoding.
/// Larger files keep the existing streaming decoder. Encoded snapshot limits do not bound the existing
/// decoder's pixel allocations. Palettes and transparency are embedded; this recipe has no companion files.</remarks>
public sealed class LooseImageThumbnailProducer
{
    /// <summary>The loose decoder and CanvasThumbnailer recipe; change this when produced pixels change.</summary>
    public const string RecipeVersion = "awt-loose-image-canvas-fit-v1";
    /// <summary>The largest encoded file copied for persistent identity and decoding.</summary>
    public const int MaximumCachedPayloadBytes = 16 * 1024 * 1024;
    /// <summary>The largest persistent cell edge, limiting fitted RGBA to the shared cache's 16 MiB bound.</summary>
    public const int MaximumCachedCellPixels = 2048;

    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private readonly LooseTextureSource _source;
    private readonly ApplicationThumbnailCache? _cache;
    private readonly string _recipe;
    private readonly Func<byte[], string, CanvasImage> _decode;

    /// <summary>Borrows the stateless loose decoder and window cache without opening files or storage.</summary>
    /// <param name="source">The existing loose-image source, which remains available after this producer is discarded.</param>
    /// <param name="cache">The application's common storage owner, or null for the existing uncached path.</param>
    public LooseImageThumbnailProducer(LooseTextureSource source, ApplicationThumbnailCache? cache)
        : this(source, cache, RecipeVersion, LooseImageFile.Decode) { }

    /// <summary>Retains a versioned decoder boundary for verifying cache hits and same-read ownership.</summary>
    /// <param name="source">The borrowed loose-image source.</param>
    /// <param name="cache">Optional application-owned storage.</param>
    /// <param name="recipe">The complete decoder and fitting recipe identity.</param>
    /// <param name="decode">Decodes the privately owned bytes used to construct persistent identity.</param>
    internal LooseImageThumbnailProducer(LooseTextureSource source, ApplicationThumbnailCache? cache,
        string recipe, Func<byte[], string, CanvasImage> decode)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipe);
        ArgumentNullException.ThrowIfNull(decode);
        _source = source;
        _cache = cache;
        _recipe = recipe;
        _decode = decode;
    }

    /// <summary>Returns fitted artwork from actual source bytes, reusing a persistent result when available.</summary>
    /// <param name="reference">A loose-file reference; names and extensions do not choose the decoder.</param>
    /// <param name="cellPixels">The positive device-pixel edge used by the existing fitter.</param>
    /// <param name="cancellationToken">Cancels reads and checks between decoding, fitting and publication stages.</param>
    /// <returns>Independent straight-alpha RGBA pixels that remain valid after source changes or cache clearing.</returns>
    /// <exception cref="ArgumentException">The reference is not a loose file or the requested edge is invalid.</exception>
    /// <exception cref="IOException">The current file cannot be read completely.</exception>
    /// <exception cref="OperationCanceledException">The source session or worker request was canceled.</exception>
    /// <remarks>Image decoding and fitting retain their existing synchronous cancellation boundaries. Malformed
    /// image errors propagate to the gallery's existing classification; failed results are never cached.
    /// A cache hit still reads current file bytes, so same-size, timestamp-preserving edits invalidate it.</remarks>
    public DecodedImage Produce(CanvasRef reference, int cellPixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_source.Owns(reference))
            throw new ArgumentException("The thumbnail reference must identify a loose image.", nameof(reference));
        if (_cache is null || cellPixels > MaximumCachedCellPixels)
            return FitUncached(reference, cellPixels, cancellationToken);

        var payload = ReadOwned(reference.SourcePath, cancellationToken);
        if (payload is null) return FitUncached(reference, cellPixels, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var key = CreateKey(reference, cellPixels, payload);
        var cache = key is null ? null : _cache.TryOpen(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (key is not null && cache?.TryRead(key, cancellationToken) is { } hit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return hit;
        }
        var image = _decode(payload, Path.GetFileName(reference.SourcePath));
        cancellationToken.ThrowIfCancellationRequested();
        var fitted = Fit(image, cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        if (key is not null) cache?.TryStore(key, fitted, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return fitted;
    }

    /// <summary>Reads one bounded file snapshot, closing its handle before decoding or cache access.</summary>
    /// <param name="path">The current loose-image path, opened once for this candidate snapshot.</param>
    /// <param name="cancellationToken">Cancels between bounded reads and before returning owned bytes.</param>
    /// <returns>The exact current bytes, or null when the file exceeds persistence eligibility.</returns>
    /// <exception cref="IOException">The file changes length or cannot be read completely.</exception>
    private static byte[]? ReadOwned(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumCachedPayloadBytes) return null;
        var payload = new byte[checked((int)stream.Length)];
        for (var offset = 0; offset < payload.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(64 * 1024, payload.Length - offset);
            stream.ReadExactly(payload.AsSpan(offset, count));
            offset += count;
        }
        if (stream.ReadByte() != -1)
            throw new IOException("The loose image grew while its thumbnail input was being read.");
        cancellationToken.ThrowIfCancellationRequested();
        return payload;
    }

    /// <summary>Includes unambiguous occurrence fields, recipe, requested size and actual decoded-content identity.</summary>
    /// <param name="reference">The loose occurrence; display localization and browser generations are excluded.</param>
    /// <param name="cellPixels">The requested device-pixel edge.</param>
    /// <param name="payload">The owned bytes passed unchanged to the decoder.</param>
    /// <returns>A bounded key, or null when text identity cannot be safely represented.</returns>
    private ThumbnailCacheKey? CreateKey(CanvasRef reference, int cellPixels, ReadOnlySpan<byte> payload)
    {
        string[] fields;
        try
        {
            fields = ["awt-loose-thumbnail-key-v1", _recipe, Path.GetFullPath(reference.SourcePath),
                reference.Name, reference.RelativeDirectory, "companions:none"];
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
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
                writer.Write(SHA256.HashData(payload));
            }
            return new ThumbnailCacheKey(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        }
        catch (EncoderFallbackException) { return null; }
    }

    /// <summary>Preserves streamed loose decoding when persistence is disabled or ineligible.</summary>
    /// <param name="reference">The validated loose occurrence.</param>
    /// <param name="cellPixels">The existing fitting edge.</param>
    /// <param name="cancellationToken">Cancels before decoding and around fitting.</param>
    /// <returns>Owned fitted pixels without a persistent payload snapshot.</returns>
    private DecodedImage FitUncached(CanvasRef reference, int cellPixels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = _source.Decode(reference);
        cancellationToken.ThrowIfCancellationRequested();
        var result = Fit(image, cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Preserves integer upscaling and alpha-weighted box downscaling for the shared gallery.</summary>
    /// <param name="image">The complete decoded canvas.</param>
    /// <param name="cellPixels">The requested device-pixel edge.</param>
    /// <returns>The same independent RGBA representation consumed by the existing thumbnail loader.</returns>
    private static DecodedImage Fit(CanvasImage image, int cellPixels)
    {
        var fitted = CanvasThumbnailer.Fit(image, cellPixels);
        return new DecodedImage(fitted.Width, fitted.Height, fitted.Rgba);
    }
}

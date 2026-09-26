using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Browsing;

/// <summary>Produces bounded first-frame artwork from one exact archive record's owned bytes.</summary>
/// <remarks>The browser worker retains the source lease and window cache owner. This adapter neither
/// extracts files nor owns those lifetimes. ImageSharp identifies actual bytes; DDS uses the existing
/// native top-mip reader and OMT canvases use the existing streamed OmCv decoder. External palettes,
/// companions and animation playback are not part of this recipe.</remarks>
public sealed class ArchiveImageThumbnailProducer
{
    /// <summary>The decoder, first-frame and CanvasThumbnailer fitting recipe; pixel changes require a new version.</summary>
    public const string RecipeVersion = "awt-archive-image-first-frame-canvas-fit-v3";
    /// <summary>The independent maximum stored and expanded record lengths, checked before source reads.</summary>
    public const int MaximumPayloadBytes = 16 * 1024 * 1024;
    /// <summary>The maximum identified source pixel count before full image decoding.</summary>
    public const int MaximumSourcePixels = 16 * 1024 * 1024;
    /// <summary>The maximum identified width or height before full image decoding.</summary>
    public const int MaximumSourceEdge = 8192;
    /// <summary>The maximum requested device-pixel cell edge, bounding fitted RGBA to 16 MiB.</summary>
    public const int MaximumCellPixels = 2048;

    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private static readonly DecoderOptions ImageOptions = CreateImageOptions();
    private readonly AssetBrowserCatalog _source;
    private readonly ApplicationThumbnailCache? _cache;
    private readonly string _recipe;
    private readonly Func<ReadOnlyMemory<byte>, string, CancellationToken, CanvasImage> _decode;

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
    /// <param name="decode">Decodes the same privately owned record that was identified and hashed.</param>
    internal ArchiveImageThumbnailProducer(IArchiveAssetSource source, ApplicationThumbnailCache? cache,
        string recipe, Func<ReadOnlyMemory<byte>, string, CanvasImage> decode)
        : this(AssetBrowserCatalog.FromArchive(source), cache, recipe, (payload, name, _) => decode(payload, name))
    {
        ArgumentNullException.ThrowIfNull(decode);
    }

    /// <summary>Retains a decoder that can observe cancellation inside supported streamed canvas reads.</summary>
    /// <param name="source">The caller-owned archive.</param>
    /// <param name="cache">The optional window cache.</param>
    /// <param name="recipe">The versioned decode and fit identity.</param>
    /// <param name="decode">Decodes the privately owned record with the request cancellation token.</param>
    private ArchiveImageThumbnailProducer(AssetBrowserCatalog source, ApplicationThumbnailCache? cache,
        string recipe, Func<ReadOnlyMemory<byte>, string, CancellationToken, CanvasImage> decode)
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
    /// <remarks>Other records with unknown suffixes retain generic artwork. Produce still sniffs actual bytes when called directly,
    /// and a misleading supported suffix cannot make non-image bytes decode as an image.</remarks>
    public static bool CanRequestThumbnail(ArchiveCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!FitsRecordPolicy(entry)) return false;
        if (entry.OmtEntry?.Type == OmtFile.CanvasType) return true;
        return Path.GetExtension(entry.OriginalPath).ToUpperInvariant() is
            ".BMP" or ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".TIF" or ".TIFF" or
            ".TGA" or ".DDS" or ".WEBP" or ".PBM" or ".PGM" or ".PPM" or ".QOI" or ".SBG" or ".SBA";
    }

    /// <summary>Reads one record and returns existing artwork or bounded first-frame pixels fitted to the cell.</summary>
    /// <param name="reference">The exact source and record identity emitted by the opened catalog.</param>
    /// <param name="cellPixels">A positive device-pixel edge; requests above the explicit limit return null.</param>
    /// <param name="cancellationToken">Cancels source admission, between bounded stages and before publication.</param>
    /// <returns>Independent straight-alpha RGBA pixels, or null for unsupported, malformed or oversized artwork.</returns>
    /// <exception cref="ArgumentException">The source or record reference is foreign or invented.</exception>
    /// <exception cref="NotSupportedException">The reference includes an unsupported occurrence qualifier.</exception>
    /// <exception cref="ObjectDisposedException">The caller released the source before this request completed.</exception>
    /// <exception cref="IOException">The source changed or a payload volume could not be read.</exception>
    /// <exception cref="OperationCanceledException">The request or caller's source session was canceled.</exception>
    /// <remarks>Even hits read and hash actual record bytes. Source stamp checks precede cache access; same-size,
    /// timestamp-preserving changes seen by the reader change the content hash. Native inflate, identification,
    /// hashing and fitting are synchronous and cannot be interrupted within an individual stage. OmCv decoding
    /// observes cancellation during reads and scanlines; DDS and ImageSharp decoding have checks between stages.</remarks>
    public DecodedImage? Produce(AssetReference reference, int cellPixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        cancellationToken.ThrowIfCancellationRequested();
        // Keep reference rejection outside malformed-payload handling: occurrence qualifiers must not fall back.
        var entry = _source.GetEntry(reference);
        if (cellPixels > MaximumCellPixels || !FitsRecordPolicy(entry)) return null;

        byte[] payload;
        try { payload = ReadOwned(entry, cancellationToken); }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or EndOfStreamException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!FitsImagePolicy(payload, entry.OriginalPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
            cancellationToken.ThrowIfCancellationRequested();
            var key = _cache is null ? null : CreateKey(entry, cellPixels, payload);
            cancellationToken.ThrowIfCancellationRequested();
            var cache = key is null ? null : _cache?.TryOpen(cancellationToken);
            if (cache?.TryRead(key!, cancellationToken) is { } hit)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return hit;
            }
            var decoded = _decode(payload, entry.OriginalPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var result = CanvasThumbnailer.FitDecoded(decoded, cellPixels, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (key is not null) cache?.TryStore(key, result, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception error) when (LooseImageFile.IsDecodeFailure(error) || error is InvalidMemoryOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Rejects stored and expanded allocations before invoking the larger native source limit.</summary>
    /// <param name="entry">The source's immutable native record.</param>
    /// <returns>Whether both positive record sizes and the native offset fit thumbnail admission.</returns>
    private static bool FitsRecordPolicy(ArchiveCatalogEntry entry) => entry.CanRead &&
        entry.Length is > 0 and <= MaximumPayloadBytes && entry.StoredLength is > 0 and <= MaximumPayloadBytes;

    /// <summary>Copies the source-owned stream into one bounded record snapshot used by identification, hashing and decode.</summary>
    /// <param name="entry">An already admitted exact catalog entry.</param>
    /// <param name="cancellationToken">Cancels source reads and between copy chunks.</param>
    /// <returns>A private array containing exactly the declared expanded bytes.</returns>
    /// <exception cref="InvalidDataException">The source stream's actual length differs from its admitted descriptor.</exception>
    private byte[] ReadOwned(ArchiveCatalogEntry entry, CancellationToken cancellationToken)
    {
        using var stream = _source.OpenReadAsync(entry.Reference, cancellationToken).AsTask().GetAwaiter().GetResult();
        if (stream.Length != entry.Length || stream.Length > MaximumPayloadBytes)
            throw new InvalidDataException("The thumbnail record length differs from its archive descriptor.");
        var bytes = new byte[checked((int)entry.Length)];
        for (var offset = 0; offset < bytes.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(64 * 1024, bytes.Length - offset);
            stream.ReadExactly(bytes.AsSpan(offset, count));
            offset += count;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("The thumbnail record exceeds its declared length.");
        cancellationToken.ThrowIfCancellationRequested();
        return bytes;
    }

    /// <summary>Identifies dimensions from owned bytes before any complete pixel surface is allocated.</summary>
    /// <param name="payload">The bounded record snapshot.</param>
    /// <param name="name">The authored label used only for DDS diagnostics.</param>
    /// <returns>Whether positive dimensions fit both source bounds.</returns>
    private static bool FitsImagePolicy(ReadOnlySpan<byte> payload, string name)
    {
        int width;
        int height;
        if (OmCvDecoder.IsCanvas(payload))
            return OmCvDecoder.TryReadInfo(payload, out var canvas) &&
                ArchiveCanvasAdmission.Fits(canvas, MaximumSourcePixels);
        if (DdsFile.IsDds(payload))
        {
            var info = DdsFile.ReadInfo(payload, name);
            width = info.Width;
            height = info.Height;
        }
        else
        {
            var info = Image.Identify(ImageOptions, payload);
            width = info.Width;
            height = info.Height;
        }
        return width is > 0 and <= MaximumSourceEdge && height is > 0 and <= MaximumSourceEdge &&
            (long)width * height <= MaximumSourcePixels;
    }

    /// <summary>Encodes exact source, record and content identity with explicit field lengths and no companion inputs.</summary>
    /// <param name="entry">The immutable original descriptor and exact record identity.</param>
    /// <param name="cellPixels">The requested fit edge.</param>
    /// <param name="payload">The exact privately owned bytes subsequently decoded.</param>
    /// <returns>A complete key, or null when textual identity cannot fit the shared strict UTF-8 bound.</returns>
    private ThumbnailCacheKey? CreateKey(ArchiveCatalogEntry entry, int cellPixels, ReadOnlySpan<byte> payload)
    {
        string[] fields = ["awt-cabinet-thumbnail-key-v1", _recipe, _source.SourcePath, _source.CatalogFingerprint,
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
                writer.Write(SHA256.HashData(payload));
            }
            return new ThumbnailCacheKey(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        }
        catch (EncoderFallbackException) { return null; }
    }

    /// <summary>Decodes the admitted OMT canvas, DDS top mip or one ImageSharp frame from exactly the owned record bytes.</summary>
    /// <param name="payload">The same identified and hashed snapshot.</param>
    /// <param name="name">The diagnostic label, never a decoder selector.</param>
    /// <param name="cancellationToken">Cancels streamed OmCv metadata, unpacking and pixel conversion.</param>
    /// <returns>An owned straight-alpha canvas.</returns>
    private static CanvasImage DecodeOwned(ReadOnlyMemory<byte> payload, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (OmCvDecoder.IsCanvas(payload.Span))
        {
            using var stream = new BorrowedMemoryReadStream(payload);
            return OmCvDecoder.Decode(stream, name, out _, cancellationToken);
        }
        if (DdsFile.IsDds(payload.Span)) return DdsFile.Parse(payload.Span, name);
        using var image = Image.Load<Rgba32>(ImageOptions, payload.Span);
        var rgba = new byte[checked(image.Width * image.Height * 4)];
        image.CopyPixelDataTo(rgba);
        return new CanvasImage(image.Width, image.Height, 32, rgba);
    }

    /// <summary>Creates private first-frame options without altering ImageSharp's application configuration.</summary>
    /// <returns>Metadata-free, single-worker options with a 128 MiB per-buffer allocator ceiling and no retained pool.</returns>
    /// <remarks>The allocator ceiling is per allocation group, not a process-wide or total decoder-memory guarantee.</remarks>
    private static DecoderOptions CreateImageOptions()
    {
        var configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = 1;
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions
        {
            AllocationLimitMegabytes = 128,
            MaximumPoolSizeMegabytes = 0
        });
        return new DecoderOptions { Configuration = configuration, MaxFrames = 1, SkipMetadata = true };
    }
}

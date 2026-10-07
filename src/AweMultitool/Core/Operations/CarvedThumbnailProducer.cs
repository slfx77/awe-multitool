using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts recovered canvas ranges to Shared's bounded snapshots, image fitting and application cache.</summary>
/// <remarks>The caller retains the scan until the thumbnail worker drains. Encoded bytes use a bounded temporary
/// snapshot and a 64 KiB copy buffer, never a whole-payload array. The original handle and cursor remain borrowed.
/// Snapshot hashing and decoding see the same bytes; source replacements cannot reopen a different file.</remarks>
/// <param name="cache">The existing per-application cache owner, or null for uncached bounded generation.</param>
internal sealed class CarvedThumbnailProducer(ApplicationThumbnailCache? cache)
{
    private const string Recipe = "awt-recovered-canvas-fit-v1";
    private static readonly UTF8Encoding IdentityEncoding = new(false, true);

    /// <summary>Admits only positive canvas ranges within the existing image-thumbnail byte ceiling.</summary>
    /// <param name="asset">The original recovered occurrence; no source is read here.</param>
    /// <returns>Whether the existing canvas decoder may be requested by a realized gallery tile.</returns>
    internal static bool CanRequestThumbnail(CarvedAsset asset) =>
        asset.Kind == CarvedKind.Canvas && asset.Offset >= 0 &&
        asset.Length is > 0 and <= ArchiveImageThumbnailProducer.MaximumPayloadBytes;

    /// <summary>Produces cached or decoded first-frame artwork without owning the recovery source.</summary>
    /// <param name="source">The retained scan source; its pathname is identity only and is never reopened.</param>
    /// <param name="asset">The original canvas occurrence within that source.</param>
    /// <param name="cellPixels">The requested positive output edge, bounded by the common thumbnail policy.</param>
    /// <param name="token">Cancels copying, cache access, decoding, fitting and publication.</param>
    /// <returns>Independent straight RGBA artwork, or null for unsupported or over-limit metadata.</returns>
    /// <exception cref="InvalidDataException">The admitted range is truncated or contains malformed canvas data.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The cell edge is nonpositive or the range exceeds the retained file.</exception>
    /// <exception cref="IOException">The retained source or temporary snapshot cannot be read or written.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled; borrowed source ownership is unchanged.</exception>
    internal DecodedImage? Produce(CarveSourceResult source, CarvedAsset asset, int cellPixels, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);
        token.ThrowIfCancellationRequested();
        if (!CanRequestThumbnail(asset) || cellPixels > ArchiveImageThumbnailProducer.MaximumCellPixels) return null;
        using var range = new ReadOnlyFileRangeStream(source.SourceHandle, asset.Offset, asset.Length);
        using var snapshot = SeekableInputSnapshot.Create(range, asset.Length, token);
        if (snapshot.Length != asset.Length) throw new InvalidDataException("The recovered canvas range is truncated.");
        var input = snapshot.Stream;
        if (!OmCvDecoder.TryReadInfo(input, out var info, token) ||
            !ArchiveCanvasAdmission.Fits(info, ArchiveImageThumbnailProducer.MaximumSourcePixels)) return null;
        token.ThrowIfCancellationRequested();
        var key = cache is null ? null : CreateKey(source.SourcePath, asset, cellPixels, snapshot.Sha256);
        var storage = key is null ? null : cache?.TryOpen(token);
        if (storage?.TryRead(key!, token) is { } hit)
        {
            token.ThrowIfCancellationRequested();
            return hit;
        }
        input.Position = 0;
        var canvas = OmCvDecoder.Decode(input, asset.SuggestedName, out _, token);
        var result = ImageThumbnailFitter.Fit(new DecodedImage(canvas.Width, canvas.Height, canvas.Rgba), cellPixels, token);
        if (key is not null) storage?.TryStore(key, result, token);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Length-prefixes source, occurrence, actual content and recipe identity without localized labels.</summary>
    /// <param name="sourcePath">The original scan's full path, independent of its present filesystem target.</param>
    /// <param name="asset">The retained container-relative range and provenance.</param>
    /// <param name="cellPixels">The exact output-fit recipe extent.</param>
    /// <param name="contentHash">The digest of the immutable bytes consumed by the decoder.</param>
    /// <returns>A complete cache key, or null when textual identity exceeds Shared's bound.</returns>
    private static ThumbnailCacheKey? CreateKey(string sourcePath, CarvedAsset asset, int cellPixels, string contentHash)
    {
        try
        {
            var length = 160L + IdentityEncoding.GetByteCount(sourcePath);
            if (length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
            using var bytes = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(bytes, IdentityEncoding, leaveOpen: true))
            {
                writer.Write(Recipe);
                writer.Write(sourcePath);
                writer.Write(asset.Offset);
                writer.Write(asset.Length);
                writer.Write((int)asset.Kind);
                writer.Write((int)asset.Origin);
                writer.Write(cellPixels);
                writer.Write(contentHash);
                writer.Write("companions:none");
            }
            return new ThumbnailCacheKey(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        }
        catch (EncoderFallbackException) { return null; }
    }
}

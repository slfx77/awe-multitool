using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks persistent recovered artwork against original ranges, replacement bytes and bounded admission.</summary>
public sealed class CarvedThumbnailProducerTests
{
    /// <summary>Same-path replacements produce new artwork while the earlier scan keeps its original pixels.</summary>
    [Fact]
    public async Task ReplacementKeepsOriginalHandleAndInvalidatesSamePathCache()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "source.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, Canvas(true), false)]), token);
        await using var first = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path, null, false), token);
        var original = Assert.Single(first.Sources);
        var asset = Assert.Single(original.Assets);
        var cachePath = Path.Combine(directory.Root, "cache");
        var producer = new CarvedThumbnailProducer(new ApplicationThumbnailCache("AweMultitool", cachePath));
        var red = Assert.IsType<Slfx77.Multitool.Core.Media.DecodedImage>(producer.Produce(original, asset, 16, token));
        Assert.Equal<byte>([255, 0, 0, 255], red.Pixels.Span[..4].ToArray());

        File.Move(path, Path.Combine(directory.Root, "original.omt"));
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, Canvas(false), false)]), token);
        await using var second = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path, null, false), token);
        var replacement = Assert.Single(second.Sources);
        var blue = Assert.IsType<Slfx77.Multitool.Core.Media.DecodedImage>(
            producer.Produce(replacement, Assert.Single(replacement.Assets), 16, token));
        Assert.Equal<byte>([0, 0, 255, 255], blue.Pixels.Span[..4].ToArray());
        Assert.Equal(red.Pixels.ToArray(), producer.Produce(original, asset, 16, token)!.Pixels.ToArray());
        Assert.Equal(2, Directory.GetFiles(cachePath, "*.thumb", SearchOption.AllDirectories).Length);
        Assert.False(original.SourceHandle.IsClosed);
        Assert.False(replacement.SourceHandle.IsClosed);
    }

    /// <summary>Duplicate payload occurrences and output sizes keep distinct persistent identities and borrowed cursors.</summary>
    [Fact]
    public async Task OccurrencesAndPixelSizesRemainSeparateWithoutChangingSourceCursor()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas(true);
        var path = Path.Combine(directory.Root, "duplicate.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, canvas, false), (384, canvas, false)]), token);
        using var input = File.OpenRead(path);
        input.Position = 7;
        var a = Asset(128, canvas.Length);
        var b = Asset(384, canvas.Length);
        var source = new CarveSourceResult(path, input, new CarveContainerResult([a, b], 0, 0, 0));
        var cachePath = Path.Combine(directory.Root, "cache");
        var producer = new CarvedThumbnailProducer(new ApplicationThumbnailCache("AweMultitool", cachePath));

        var first = producer.Produce(source, a, 16, token)!;
        var duplicate = producer.Produce(source, b, 16, token)!;
        var smaller = producer.Produce(source, a, 4, token)!;

        Assert.Equal(first.Pixels.ToArray(), duplicate.Pixels.ToArray());
        Assert.Equal((16, 1), (first.Width, first.Height));
        Assert.Equal((4, 1), (smaller.Width, smaller.Height));
        Assert.Equal(3, Directory.GetFiles(cachePath, "*.thumb", SearchOption.AllDirectories).Length);
        Assert.Equal(7, input.Position);
        Assert.False(input.SafeFileHandle.IsClosed);
    }

    /// <summary>Cancellation, oversized metadata and malformed compressed ranges cannot publish or retain cache entries.</summary>
    [Fact]
    public async Task RejectedAndCancelledArtworkLeavesSourceUsable()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas(true);
        var oversized = Canvas(false);
        BinaryPrimitives.WriteInt16BigEndian(oversized.AsSpan(12), 8193);
        var malformed = Canvas(false);
        malformed[32] = 127;
        var path = Path.Combine(directory.Root, "invalid.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container(
            [(128, canvas, false), (384, oversized, false), (640, malformed, false)]), token);
        using var input = File.OpenRead(path);
        input.Position = 5;
        var valid = Asset(128, canvas.Length);
        var source = new CarveSourceResult(path, input, new CarveContainerResult([valid], 0, 0, 0));
        var cachePath = Path.Combine(directory.Root, "cache");
        var producer = new CarvedThumbnailProducer(new ApplicationThumbnailCache("AweMultitool", cachePath));
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => producer.Produce(source, valid, 16, cancel.Token));
        Assert.Null(producer.Produce(source, Asset(384, oversized.Length), 16, token));
        Assert.Null(producer.Produce(source, valid with { Length = ArchiveImageThumbnailProducer.MaximumPayloadBytes + 1 }, 16, token));
        Assert.Null(producer.Produce(source, valid with { Kind = CarvedKind.Shape }, 16, token));
        Assert.Null(producer.Produce(source, valid, ArchiveImageThumbnailProducer.MaximumCellPixels + 1, token));
        Assert.Throws<InvalidDataException>(() => producer.Produce(source, Asset(640, malformed.Length), 16, token));
        Assert.Empty(Directory.Exists(cachePath) ? Directory.GetFiles(cachePath, "*.thumb", SearchOption.AllDirectories) : []);
        Assert.NotNull(producer.Produce(source, valid, 16, token));
        Assert.Equal(5, input.Position);
        Assert.False(input.SafeFileHandle.IsClosed);
    }

    /// <summary>Unavailable optional disk storage does not prevent bounded source decoding.</summary>
    [Fact]
    public async Task CacheStorageFailureStillReturnsDecodedPixels()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "source.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, Canvas(true), false)]), token);
        await using var scan = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path, null, false), token);
        var source = Assert.Single(scan.Sources);
        var cache = new ApplicationThumbnailCache("AweMultitool", path);
        var image = new CarvedThumbnailProducer(cache).Produce(source, Assert.Single(source.Assets), 16, token);
        Assert.NotNull(image);
        Assert.Equal<byte>([255, 0, 0, 255], image.Pixels.Span[..4].ToArray());
        Assert.NotNull(cache.LastError);
        Assert.False(source.SourceHandle.IsClosed);
    }

    /// <summary>Uses the existing independent canvas fixture with a red or blue first pixel.</summary>
    /// <param name="red">True for red; false for blue, retaining identical dimensions and encoded length.</param>
    /// <returns>A complete 16-by-1 OMT canvas.</returns>
    private static byte[] Canvas(bool red) => StreamingOmtCarverFixture.Canvas(red ? [0, 255, 0, 0] : [0, 0, 0, 255]);

    /// <summary>Captures one test occurrence without invoking a production serializer.</summary>
    /// <param name="offset">Absolute range start within the independent container.</param>
    /// <param name="length">Declared range extent.</param>
    /// <returns>A canvas with explicit unreferenced-gap provenance.</returns>
    private static CarvedAsset Asset(int offset, int length) => new()
    {
        Kind = CarvedKind.Canvas,
        Origin = CarvedOrigin.UnreferencedGap,
        Offset = offset,
        Length = length,
        Description = "thumbnail fixture"
    };
}

using System.Buffers.Binary;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks bounded recovered-canvas preparation over original scan handles rather than reopened paths.</summary>
public sealed class CarvedCanvasPreviewOperationTests
{
    /// <summary>Real scan occurrences retain original pixels and a neighboring sound after pathname replacement.</summary>
    [Fact]
    public async Task ScannedCanvasUsesOriginalHandleAfterPathReplacementAndPreservesHiddenRgb()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas();
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var path = Path.Combine(directory.Root, "mixed.omt");
        await File.WriteAllBytesAsync(path,
            StreamingOmtCarverFixture.Container([(128, canvas, false), (384, wave, false)]),
            TestContext.Current.CancellationToken);
        await using var scan = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path, null, false),
            TestContext.Current.CancellationToken);
        var source = Assert.Single(scan.Sources);
        Assert.Empty(scan.Failures);
        var asset = Assert.Single(source.Assets, item => item.Kind == CarvedKind.Canvas);
        var sound = Assert.Single(source.Assets, item => item.Kind == CarvedKind.Wave);
        Assert.Equal(128, asset.Offset);
        Assert.Equal(canvas.Length, asset.Length);
        File.Move(path, Path.Combine(directory.Root, "original.omt"));
        await File.WriteAllBytesAsync(path, "unrelated replacement"u8.ToArray(), TestContext.Current.CancellationToken);

        var image = await AweOperations.PrepareCarvedCanvasAsync(new CarvedCanvasPreviewRequest(source.SourceHandle, asset),
            TestContext.Current.CancellationToken);

        Assert.Equal(16, image.Width);
        Assert.Equal(1, image.Height);
        byte[] firstPixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 0, 255, 0];
        Assert.Equal(firstPixels, image.Pixels.Span[..16].ToArray());
        Assert.False(source.SourceHandle.IsClosed);
        var output = Path.Combine(directory.Root, "output");
        Assert.True(await AweOperations.ExportCarvedAsync(new CarvedAssetExportRequest(source.SourceHandle, sound, output),
            TestContext.Current.CancellationToken));
        Assert.Equal(wave, await File.ReadAllBytesAsync(Path.Combine(output, sound.SuggestedName + sound.Extension),
            TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>Successful decode leaves both the owner's cursor and original source bytes unchanged.</summary>
    [Fact]
    public async Task PreviewLeavesBorrowedCursorAndBytesUnchangedWithoutOutput()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas();
        var bytes = StreamingOmtCarverFixture.Container([(128, canvas, false)]);
        var path = Path.Combine(directory.Root, "canvas.omt");
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var image = await AweOperations.PrepareCarvedCanvasAsync(new CarvedCanvasPreviewRequest(source.SafeFileHandle,
            Asset(canvas.Length)), TestContext.Current.CancellationToken);
        Assert.Equal(64, image.Pixels.Length);
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.NotEqual(-1, source.ReadByte());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(directory.Root));
        Assert.Empty(Directory.GetDirectories(directory.Root));
    }

    /// <summary>Malformed ranges never borrow a neighboring byte or change the retained handle's position.</summary>
    /// <param name="shortRange">Whether the declared occurrence excludes its final required byte.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidCanvasOrTruncatedOccurrenceRetainsSource(bool shortRange)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas();
        if (!shortRange) canvas[36] = 127; // A 128-byte literal run cannot fit the declared 64-byte scanline.
        var path = Path.Combine(directory.Root, "invalid.omt");
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, canvas, false)]),
            TestContext.Current.CancellationToken);
        using var source = File.OpenRead(path);
        source.Position = 7;
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareCarvedCanvasAsync(
            new CarvedCanvasPreviewRequest(source.SafeFileHandle, Asset(canvas.Length - (shortRange ? 1 : 0))),
            TestContext.Current.CancellationToken));
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
    }

    /// <summary>Existing edge, pixel-area and aggregate scanline limits reject metadata before pixel decoding.</summary>
    /// <param name="width">The independently declared width.</param>
    /// <param name="height">The independently declared height.</param>
    /// <param name="stride">The independently declared raw scanline size.</param>
    [Theory]
    [InlineData(8193, 1, 64)]
    [InlineData(4097, 4096, 64)]
    [InlineData(16, 4096, 32767)]
    public async Task OversizedCanvasMetadataUsesExistingPreviewAdmission(short width, short height, short stride)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas();
        BinaryPrimitives.WriteInt16BigEndian(canvas.AsSpan(12), width);
        BinaryPrimitives.WriteInt16BigEndian(canvas.AsSpan(14), height);
        BinaryPrimitives.WriteInt16BigEndian(canvas.AsSpan(20), stride);
        var path = Path.Combine(directory.Root, "oversized.omt");
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, canvas, false)]),
            TestContext.Current.CancellationToken);
        using var source = File.OpenRead(path);
        var error = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareCarvedCanvasAsync(
            new CarvedCanvasPreviewRequest(source.SafeFileHandle, Asset(canvas.Length)),
            TestContext.Current.CancellationToken));
        Assert.Equal("Recovery.Preview.Limit", error.ResourceKey);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>Byte admission and wrong-kind rejection happen before reading a claimed oversized occurrence.</summary>
    [Fact]
    public async Task EncodedLimitAndNonCanvasKindDoNotReadOrCloseSource()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "small.omt");
        await File.WriteAllBytesAsync(path, new byte[256], TestContext.Current.CancellationToken);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var asset = Asset(checked((int)CarvedCanvasPreviewOperation.MaximumImageBytes + 1));
        var error = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareCarvedCanvasAsync(
            new CarvedCanvasPreviewRequest(source.SafeFileHandle, asset), TestContext.Current.CancellationToken));
        Assert.Equal("Recovery.Preview.Limit", error.ResourceKey);
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareCarvedCanvasAsync(
            new CarvedCanvasPreviewRequest(source.SafeFileHandle, asset with { Kind = CarvedKind.Wave }),
            TestContext.Current.CancellationToken));
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
    }

    /// <summary>Pre-cancellation publishes no pixels, keeps the scan readable and permits a later preview.</summary>
    [Fact]
    public async Task CancellationDoesNotRetireBorrowedHandleOrPreventLaterPreview()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var canvas = Canvas();
        var path = Path.Combine(directory.Root, "cancel.omt");
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, canvas, false)]),
            TestContext.Current.CancellationToken);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var request = new CarvedCanvasPreviewRequest(source.SafeFileHandle, Asset(canvas.Length));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareCarvedCanvasAsync(request,
            cancellation.Token));
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        var image = await AweOperations.PrepareCarvedCanvasAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(16, image.Width);
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>Uses the existing carver fixture grammar with four authored RGB values and a magenta color key.</summary>
    /// <returns>The small complete canvas; the remaining twelve pixels are opaque black.</returns>
    private static byte[] Canvas()
    {
        var original = StreamingOmtCarverFixture.Canvas([0, 255, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 255, 0, 255]);
        var result = new byte[original.Length + 4];
        original.AsSpan(0, 24).CopyTo(result);
        BinaryPrimitives.WriteInt16BigEndian(result.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(24), 0x00ff00ff);
        original.AsSpan(24).CopyTo(result.AsSpan(28));
        return result;
    }

    /// <summary>Captures the independently authored occurrence without rescanning or inventing a source owner.</summary>
    /// <param name="length">The exact or deliberately invalid candidate extent.</param>
    /// <returns>A canvas occurrence at the fixture's retained container-relative offset.</returns>
    private static CarvedAsset Asset(int length) => new()
    {
        Kind = CarvedKind.Canvas,
        Origin = CarvedOrigin.UnreferencedGap,
        Offset = 128,
        Length = length,
        Description = "independent preview fixture"
    };
}

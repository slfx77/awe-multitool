using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks archive canvas admission, original decoded pixels and exact OMT thumbnail lifetimes.</summary>
public sealed class ArchiveCanvasPreviewTests
{
    /// <summary>Independent expected row-major RGBA, including the fixture's magenta color key.</summary>
    private static readonly byte[] ExpectedPixels =
    [
        255, 0, 255, 0, 17, 34, 51, 255, 68, 85, 102, 255,
        119, 136, 153, 255, 170, 187, 204, 255, 221, 238, 255, 255
    ];

    /// <summary>Both original canvas signatures select the existing streamed decoder without using a filename or native media.</summary>
    /// <param name="legacyMagic">Whether the fixture uses the alternate supported OmMC signature.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanvasPreviewPreservesPixelsAndBorrowedPreparedFile(bool legacyMagic)
    {
        using var canvas = new OmtThumbnailFixture();
        var payload = canvas.Payload;
        if (legacyMagic) "OmMC"u8.CopyTo(payload);
        using var prepared = new WavePcmFileFixture(payload);
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(prepared.PreparedPath, 6,
            static (_, _) => throw new InvalidOperationException("Canvas bytes must not reach native media admission.")),
            TestContext.Current.CancellationToken);
        Assert.False(result.Wave);
        Assert.Null(result.MediaMetadata);
        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((3, 2, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(ExpectedPixels, image.Rgba);
        using var exclusive = File.Open(prepared.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var retained = new byte[payload.Length];
        await exclusive.ReadExactlyAsync(retained, TestContext.Current.CancellationToken);
        Assert.Equal(payload, retained);
    }

    /// <summary>A nameless Canv occurrence schedules artwork, while actual bytes select the decoder and remain cache-stable after reopening.</summary>
    [Fact]
    public async Task NamelessOmtCanvasProducesAndReopensExactArtwork()
    {
        using var canvas = new OmtThumbnailFixture();
        using var fixture = new OmtAssetSourceFixture(("Canv", -7, "", canvas.Payload),
            ("Canv", -7, "", "not a canvas"u8.ToArray()), ("Data", 2, "", canvas.Payload));
        var cachePath = Path.Combine(fixture.Root, "cache");
        var token = TestContext.Current.CancellationToken;
        await using (var source = new OmtAssetSource(fixture.FilePath, token))
        {
            Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[0]));
            Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[1]));
            Assert.False(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[2]));
            var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", cachePath));
            var image = producer.Produce(source.Catalog[0].Reference, 3, token);
            Assert.NotNull(image);
            Assert.Equal((3, 2), (image.Width, image.Height));
            Assert.Equal(ExpectedPixels, image.Pixels.ToArray());
            Assert.Null(producer.Produce(source.Catalog[1].Reference, 3, token));
            // A type is only a scheduling hint; a direct request still sniffs original bytes.
            Assert.NotNull(producer.Produce(source.Catalog[2].Reference, 3, token));
        }
        await using var reopened = new OmtAssetSource(fixture.FilePath, token);
        var hit = new ArchiveImageThumbnailProducer(reopened, new ApplicationThumbnailCache("AweMultitool", cachePath),
            ArchiveImageThumbnailProducer.RecipeVersion,
            static (_, _) => throw new InvalidOperationException("An unchanged cached canvas should not decode."))
            .Produce(reopened.Catalog[0].Reference, 3, token);
        Assert.NotNull(hit);
        Assert.Equal(ExpectedPixels, hit.Pixels.ToArray());
        Assert.Equal(2, Directory.GetFiles(cachePath, "*.thumb", SearchOption.AllDirectories).Length);
    }

    /// <summary>Declared storage admission rejects huge raw strides, combined surfaces, edges or palettes before decoding invalid packed rows.</summary>
    /// <param name="kind">The oversized declaration, independent of the tiny encoded leaf.</param>
    [Theory]
    [InlineData("raw")]
    [InlineData("combined")]
    [InlineData("edge")]
    [InlineData("palette")]
    public async Task OversizedCanvasAllocationsAreRejectedBeforeDecode(string kind)
    {
        using var canvas = new OmtThumbnailFixture();
        var payload = OversizedPayload(canvas.Payload, kind);
        Assert.True(OmCvDecoder.TryReadInfo(payload, out var info));
        if (kind == "palette") Assert.Equal(257, Assert.IsType<OmtCanvasInfo>(info.Omt).PaletteEntries);
        using var prepared = new WavePcmFileFixture(payload);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(prepared.PreparedPath, long.MaxValue), TestContext.Current.CancellationToken));
        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        using var fixture = new OmtAssetSourceFixture(("Canv", 5, "oversized", payload));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        var producer = new ArchiveImageThumbnailProducer(source, null, ArchiveImageThumbnailProducer.RecipeVersion,
            static (_, _) => throw new InvalidOperationException("Oversized metadata reached the pixel decoder."));
        Assert.Null(producer.Produce(source.Catalog[0].Reference, 3, TestContext.Current.CancellationToken));
    }

    /// <summary>The preview's area limit remains an additional restriction even when all fixed canvas budgets fit.</summary>
    [Fact]
    public async Task CallerPixelLimitStillAppliesToCanvas()
    {
        using var canvas = new OmtThumbnailFixture();
        using var prepared = new WavePcmFileFixture(canvas.Payload);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(prepared.PreparedPath, 5), TestContext.Current.CancellationToken));
        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
    }

    /// <summary>A recognizable but truncated canvas cannot fall back to unrelated native media or persist thumbnail pixels.</summary>
    [Fact]
    public async Task MalformedCanvasHeaderCannotFallThroughToNativeMedia()
    {
        var payload = "OmCv truncated"u8.ToArray();
        using var prepared = new WavePcmFileFixture(payload);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(prepared.PreparedPath, 6,
                static (_, _) => throw new InvalidOperationException("Malformed canvas reached native media.")),
            TestContext.Current.CancellationToken));
        Assert.Equal("Archive.NoPreview", failure.ResourceKey);
        using var fixture = new OmtAssetSourceFixture(("Canv", 1, "truncated", payload));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        Assert.Null(new ArchiveImageThumbnailProducer(source, null).Produce(source.Catalog[0].Reference, 3,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation before preview admission and after canvas decoding retains the file and rejects obsolete cache publication.</summary>
    [Fact]
    public async Task CanceledCanvasCannotPublishPreviewOrArtwork()
    {
        using var canvas = new OmtThumbnailFixture();
        using var prepared = new WavePcmFileFixture(canvas.Payload);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(prepared.PreparedPath, 6), canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.True(File.Exists(prepared.PreparedPath));
        using var fixture = new OmtAssetSourceFixture(("Canv", 1, "face", canvas.Payload));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        var cachePath = Path.Combine(fixture.Root, "cache");
        using var duringDecode = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", cachePath),
            ArchiveImageThumbnailProducer.RecipeVersion, (input, name) =>
            {
                var bytes = new byte[canvas.Payload.Length];
                input.ReadExactly(bytes);
                Assert.Equal(canvas.Payload, bytes);
                var image = OmCvDecoder.Decode(bytes, name);
                duringDecode.Cancel();
                return image;
            });
        Assert.Throws<OperationCanceledException>(() => producer.Produce(source.Catalog[0].Reference, 3, duringDecode.Token));
        Assert.Empty(Directory.GetFiles(cachePath, "*.thumb", SearchOption.AllDirectories));
    }

    /// <summary>Changes valid header facts without allocating their declared pixel surfaces.</summary>
    /// <param name="original">The small original true-color canvas.</param>
    /// <param name="kind">The independent raw, combined, edge or palette bound to exceed.</param>
    /// <returns>A small leaf with parser-readable metadata that is ineligible for archive decoding.</returns>
    private static byte[] OversizedPayload(byte[] original, string kind)
    {
        var payload = original.ToArray();
        if (kind == "palette")
        {
            const int paletteEntries = 257;
            // An empty OmString occupies one zero byte, followed immediately by the palette count.
            const int paletteColorsOffset = 39;
            var bufferOffset = paletteColorsOffset + paletteEntries * 6;
            payload = new byte[bufferOffset + original.Length - 30];
            original.AsSpan(0, 30).CopyTo(payload);
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(28), 1);
            "OmPa"u8.CopyTo(payload.AsSpan(30));
            BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(35), paletteEntries);
            original.AsSpan(30).CopyTo(payload.AsSpan(bufferOffset));
        }
        else
        {
            var width = kind switch { "combined" => 4096, "edge" => 8193, _ => 1 };
            var height = kind switch { "combined" => 4096, "raw" => 8192, _ => 1 };
            var stride = kind == "combined" ? 16384 : short.MaxValue;
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), (short)width);
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), (short)height);
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), (short)stride);
        }
        return payload;
    }
}

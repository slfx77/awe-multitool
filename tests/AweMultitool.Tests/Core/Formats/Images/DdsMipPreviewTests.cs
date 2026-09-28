using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks authored mip pixels, bounded reads, legacy AWE arithmetic and nonfatal strict-chain diagnostics.</summary>
public sealed class DdsMipPreviewTests
{
    /// <summary>A lower stored image has independently authored pixels and retains floor-scaled RGB565 values.</summary>
    [Fact]
    public void StoredLevelUsesAuthoredPixelsInsteadOfResizingTop()
    {
        var bytes = Rgb565Chain();
        var embedded = new byte[19 + bytes.Length + 37];
        bytes.CopyTo(embedded, 19);
        using var stream = new DdsReadProbeStream(embedded, maximumRead: 3) { Position = 19 };

        var image = DdsFile.ParseLevel(stream, 1, "authored.dds", TestContext.Current.CancellationToken);

        Assert.Equal((2, 2, 16), (image.Width, image.Height, image.Depth));
        Assert.Equal(Enumerable.Repeat(new byte[] { 131, 129, 131, 255 }, 4).SelectMany(pixel => pixel), image.Rgba);
        Assert.Equal(19L + 128 + 32 + 8, stream.Position);
        Assert.Equal(128L + 128 + 8, stream.BytesRead);
        Assert.InRange(stream.LargestReadRequest, 1, 128);
        Assert.True(stream.CanRead);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, DdsFile.Parse(bytes).Rgba[..4]);
    }

    /// <summary>The final one-pixel level keeps its own bytes and does not read unrelated suffix data.</summary>
    [Fact]
    public void FinalLevelRetainsItsOwnPixels()
    {
        var bytes = Rgb565Chain();
        using var stream = new DdsReadProbeStream(bytes, maximumRead: 1);
        var image = DdsFile.ParseLevel(stream, 2, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((1, 1, 16), (image.Width, image.Height, image.Depth));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image.Rgba);
        Assert.Equal(bytes.LongLength, stream.Position);
        Assert.Equal(258, stream.BytesRead);
    }

    /// <summary>Coverage-only lower levels retain AWE's white absent color channels.</summary>
    [Fact]
    public void AlphaOnlyMipKeepsWhiteColorDefault()
    {
        var bytes = Header(2, 1, 8, 2, 2, 0, 0, 0, 0xFF, [0, 255, 128]);
        using var stream = new MemoryStream(bytes, writable: false);
        var image = DdsFile.ParseLevel(stream, 1, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 255, 255, 255, 128 }, image.Rgba);
    }

    /// <summary>A missing lower payload is rejected without changing tolerant top-level decoding.</summary>
    [Fact]
    public void TruncatedChainDoesNotInvalidateLegacyTopPreview()
    {
        var bytes = Rgb565Chain()[..160];
        using var stream = new DdsReadProbeStream(bytes);
        Assert.Throws<InvalidDataException>(() =>
            DdsFile.ParseLevel(stream, 1, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(128, stream.BytesRead);

        WithFile(bytes, reference =>
        {
            var result = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0,
                TestContext.Current.CancellationToken);
            Assert.Equal(DdsFile.Parse(bytes).Rgba, result.Image.Rgba);
            Assert.Null(result.Mips);
            Assert.False(string.IsNullOrWhiteSpace(result.MipDiagnostic));
            Assert.Equal(0, result.Level);
        });
    }

    /// <summary>Stale pitch remains tolerated only by the existing top reader, with an explicit selector diagnostic.</summary>
    [Fact]
    public void StalePitchStillAllowsTopLevelAndReportsUnavailableMips()
    {
        var bytes = Rgb565Chain();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), 64);
        WithFile(bytes, reference =>
        {
            var result = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0,
                TestContext.Current.CancellationToken);
            Assert.Equal(DdsFile.Parse(bytes).Rgba, result.Image.Rgba);
            Assert.Null(result.Mips);
            Assert.NotNull(result.MipDiagnostic);
        });
    }

    /// <summary>Permissive historical masks and channel defaults remain available even when shared inspection rejects them.</summary>
    [Fact]
    public void LegacyMaskToleranceIsNotNarrowedByMipInspection()
    {
        var bytes = Header(2, 1, 8, 2, 2, 5, 0, 0, 0, [5, 5, 5]);
        WithFile(bytes, reference =>
        {
            var result = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0,
                TestContext.Current.CancellationToken);
            Assert.Equal(new byte[] { 169, 255, 255, 255, 169, 255, 255, 255 }, result.Image.Rgba);
            Assert.Null(result.Mips);
            Assert.NotNull(result.MipDiagnostic);
        });
    }

    /// <summary>Actual loose DDS bytes expose exact authored levels regardless of the file's misleading extension.</summary>
    [Fact]
    public void LooseAdapterOffersOnlyStoredLevelsAndKeepsDefaultDecodeAtFullResolution()
    {
        WithFile(Rgb565Chain(), reference =>
        {
            var preview = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 1,
                TestContext.Current.CancellationToken);
            Assert.Equal(1, preview.Level);
            Assert.NotNull(preview.Mips);
            Assert.Equal(new[] { (0, 4, 4), (1, 2, 2), (2, 1, 1) },
                preview.Mips.Levels.Select(level => (level.Level, level.Width, level.Height)));
            Assert.Null(preview.MipDiagnostic);
            var exported = LooseTextureSource.Instance.Decode(reference, TestContext.Current.CancellationToken);
            Assert.Equal((4, 4), (exported.Width, exported.Height));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, exported.Rgba[..4]);
        });
    }

    /// <summary>Ordinary images do not gain fabricated mip levels from their width or height.</summary>
    [Fact]
    public void OrdinaryImageDoesNotGenerateMips()
    {
        WithFile(CabinetThumbnailImages.Png(), reference =>
        {
            var result = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0,
                TestContext.Current.CancellationToken);
            Assert.Null(result.Mips);
            Assert.Null(result.MipDiagnostic);
            Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(
                LooseTextureSource.Instance, reference, 1, TestContext.Current.CancellationToken));
        });
    }

    /// <summary>OMT canvases keep their existing decoder and cannot be mistaken for stored DDS mip chains.</summary>
    [Fact]
    public void OmtPreviewDoesNotGenerateMips()
    {
        using var fixture = new OmtThumbnailFixture();
        var result = TexturePreviewPreparation.Read(fixture.Source, fixture.Reference, 0,
            TestContext.Current.CancellationToken);
        Assert.Equal(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken).Rgba, result.Image.Rgba);
        Assert.Null(result.Mips);
        Assert.Null(result.MipDiagnostic);
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(fixture.Source,
            fixture.Reference, 1, TestContext.Current.CancellationToken));
    }

    /// <summary>Unavailable levels are rejected while leaving the caller's stream open.</summary>
    /// <param name="level">A negative or nonexistent authored level.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void InvalidLevelDoesNotReturnPixels(int level)
    {
        using var stream = new DdsReadProbeStream(Rgb565Chain());
        Assert.Throws<ArgumentOutOfRangeException>(() => DdsFile.ParseLevel(stream, level,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(stream.CanRead);
        Assert.InRange(stream.BytesRead, 0, 128);
    }

    /// <summary>Cancellation during selected mip reads publishes no partial result and does not close the source.</summary>
    [Fact]
    public void CancellationStopsLowerLevelRows()
    {
        using var cancellation = new CancellationTokenSource();
        using var stream = new DdsReadProbeStream(Rgb565Chain(), maximumRead: 1,
            cancellation: cancellation, cancelAtPosition: 161);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            DdsFile.ParseLevel(stream, 1, cancellationToken: cancellation.Token));
        Assert.Equal(257, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    /// <summary>Authors three tight RGB565 mips whose colors intentionally cannot result from downsampling each other.</summary>
    /// <returns>A red 4×4 top level, gray 2×2 lower level and blue 1×1 final level.</returns>
    private static byte[] Rgb565Chain()
    {
        var pixels = new byte[42];
        for (var index = 0; index < 16; index++)
            BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan(index * 2), 0xF800);
        for (var index = 0; index < 4; index++)
            BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan(32 + index * 2), 0x8410);
        BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan(40), 0x001F);
        return Header(4, 4, 16, 8, 3, 0xF800, 0x07E0, 0x001F, 0, pixels);
    }

    /// <summary>Authors exact mask-described DDS metadata and copies only explicitly supplied stored mip bytes.</summary>
    /// <param name="width">The top image width.</param>
    /// <param name="height">The top image height.</param>
    /// <param name="bits">The packed pixel depth.</param>
    /// <param name="pitch">The declared top row pitch.</param>
    /// <param name="levels">The authored level count.</param>
    /// <param name="red">The red mask.</param>
    /// <param name="green">The green mask.</param>
    /// <param name="blue">The blue mask.</param>
    /// <param name="alpha">The alpha mask.</param>
    /// <param name="pixels">All physically present mip payload bytes.</param>
    /// <returns>The independently specified header and payload.</returns>
    private static byte[] Header(int width, int height, int bits, int pitch, int levels,
        uint red, uint green, uint blue, uint alpha, ReadOnlySpan<byte> pixels)
    {
        var bytes = new byte[128 + pixels.Length];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x2100F);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), height);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), pitch);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), levels);
        var pixelFlags = alpha == 0 ? 0x40u : 0x41u;
        if (red == 0 && green == 0 && blue == 0) pixelFlags = 0x2;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), pixelFlags);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(88), bits);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(92), red);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(96), green);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), blue);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), alpha);
        pixels.CopyTo(bytes.AsSpan(128));
        return bytes;
    }

    /// <summary>Provides one mislabeled temporary source and verifies every preview path releases its file handle.</summary>
    /// <param name="bytes">The exact DDS or ordinary image bytes.</param>
    /// <param name="inspect">Assertions receiving the loose occurrence.</param>
    private static void WithFile(byte[] bytes, Action<CanvasRef> inspect)
    {
        var directory = Directory.CreateTempSubdirectory("awt-dds-mips-");
        var path = Path.Combine(directory.FullName, "surface.png");
        try
        {
            File.WriteAllBytes(path, bytes);
            inspect(new CanvasRef { Origin = CanvasOrigin.LooseFile, SourcePath = path, Name = "surface" });
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(bytes.LongLength, exclusive.Length);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory.FullName);
        }
    }
}

using System.Buffers.Binary;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks top-mip DDS streaming, existing mask arithmetic, cursor ownership, and bounded encoded reads.</summary>
public sealed class DdsStreamingTests
{
    private const long MaximumDecodeAllocation = 512 * 1024;

    /// <summary>Both public inputs retain exact authored pixels for native depths and permissive existing mask layouts.</summary>
    /// <param name="bits">The source pixel's bit depth.</param>
    /// <param name="raw">The little-endian packed source value.</param>
    /// <param name="redMask">The existing red extraction mask.</param>
    /// <param name="greenMask">The existing green extraction mask.</param>
    /// <param name="blueMask">The existing blue extraction mask.</param>
    /// <param name="alphaMask">The existing alpha extraction mask.</param>
    /// <param name="red">The independently calculated red result.</param>
    /// <param name="green">The independently calculated green result.</param>
    /// <param name="blue">The independently calculated blue result.</param>
    /// <param name="alpha">The independently calculated alpha result.</param>
    [Theory]
    [InlineData(8, 0x80u, 0u, 0u, 0u, 0xFFu, 255, 255, 255, 128)]
    [InlineData(16, 0x8410u, 0xF800u, 0x07E0u, 0x001Fu, 0u, 131, 129, 131, 255)]
    [InlineData(24, 0x123456u, 0xFF0000u, 0xFF00u, 0xFFu, 0u, 18, 52, 86, 255)]
    [InlineData(32, 0x80112233u, 0xFF0000u, 0xFF00u, 0xFFu, 0xFF000000u, 17, 34, 51, 128)]
    [InlineData(32, 0x80000000u, 0xFFFFFFFFu, 0u, 0u, 0u, 127, 255, 255, 255)]
    [InlineData(8, 5u, 5u, 0u, 0u, 0u, 169, 255, 255, 255)]
    [InlineData(8, 8u, 15u, 15u, 15u, 0u, 136, 136, 136, 255)]
    public void ShortReadsPreserveDepthAndMaskPixels(int bits, uint raw, uint redMask, uint greenMask,
        uint blueMask, uint alphaMask, byte red, byte green, byte blue, byte alpha)
    {
        Span<byte> pixel = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(pixel, raw);
        var bytes = Surface(1, 1, bits, bits / 8, redMask, greenMask, blueMask, alphaMask,
            pixel[..(bits / 8)]);
        byte[] expected = [red, green, blue, alpha];
        using var stream = new DdsReadProbeStream(bytes, maximumRead: 1);

        var actual = DdsFile.Parse(stream, "short.dds", TestContext.Current.CancellationToken);
        var buffered = DdsFile.Parse(bytes, "short.dds");

        Assert.Equal((1, 1, bits), (actual.Width, actual.Height, actual.Depth));
        Assert.Equal(expected, actual.Rgba);
        Assert.Equal(buffered.Rgba, actual.Rgba);
        Assert.Equal(bytes.LongLength, stream.Position);
        Assert.Equal(bytes.LongLength, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    /// <summary>Padding is consumed when it fits; a stale oversized pitch falls back to packed rows as before.</summary>
    /// <param name="stalePitch">Whether the header's declared pitch exceeds the physically available top mip.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PaddedAndStalePitchRowsMatchBufferedDecode(bool stalePitch)
    {
        byte[] pixels = stalePitch
            ? [0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255]
            : [0, 0, 255, 0, 255, 0, 0xA5, 0x5A, 255, 0, 0, 255, 255, 255, 0xA5, 0x5A];
        var bytes = Surface(2, 2, 24, stalePitch ? 12 : 8, 0xFF0000, 0xFF00, 0xFF, 0, pixels);
        byte[] expected = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
        var embedded = new byte[19 + bytes.Length];
        bytes.CopyTo(embedded, 19);
        using var stream = new DdsReadProbeStream(embedded, maximumRead: 3) { Position = 19 };

        var actual = DdsFile.Parse(stream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual.Rgba);
        Assert.Equal(DdsFile.Parse(bytes).Rgba, actual.Rgba);
        Assert.Equal(19L + bytes.Length, stream.Position);
        Assert.Equal(140, stream.BytesRead);
    }

    /// <summary>A borrowed source starts at its current offset and stops before unrelated trailing bytes.</summary>
    [Fact]
    public void OffsetSurfaceLeavesSuffixUnreadAndStreamOpen()
    {
        var surface = CabinetThumbnailImages.Dds();
        var bytes = new byte[17 + surface.Length + 257];
        bytes.AsSpan().Fill(0xCB);
        surface.CopyTo(bytes, 17);
        using var stream = new DdsReadProbeStream(bytes) { Position = 17 };

        var actual = DdsFile.Parse(stream, "embedded.dds", TestContext.Current.CancellationToken);

        Assert.Equal(DdsFile.Parse(surface).Rgba, actual.Rgba);
        Assert.Equal(17L + surface.Length, stream.Position);
        Assert.Equal(surface.LongLength, stream.BytesRead);
        Assert.Equal(0xCB, stream.ReadByte());
        Assert.True(stream.CanRead);
    }

    /// <summary>A header whose valid declared padding includes trailing bytes retains the buffered reader's pitch policy.</summary>
    [Fact]
    public void DeclaredPitchUsesAvailableLengthIncludingSuffix()
    {
        byte[] pixels = [0, 0, 255, 0xA5, 0xA5, 0xA5, 255, 0, 0, 0x5A, 0x5A, 0x5A];
        var bytes = Surface(1, 2, 24, 6, 0xFF0000, 0xFF00, 0xFF, 0, pixels);
        using var stream = new DdsReadProbeStream(bytes);
        byte[] expected = [255, 0, 0, 255, 0, 0, 255, 255];

        var actual = DdsFile.Parse(stream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual.Rgba);
        Assert.Equal(DdsFile.Parse(bytes).Rgba, actual.Rgba);
        Assert.Equal(bytes.LongLength, stream.Position);
        Assert.Equal(134, stream.BytesRead);
    }

    /// <summary>A large validated row pitch advances past sparse padding without reading or allocating that padding.</summary>
    [Fact]
    public void LargeDeclaredPitchDoesNotReadPadding()
    {
        const int pitch = 1024 * 1024 * 1024;
        var bytes = CabinetThumbnailImages.Dds();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), pitch);
        using var stream = new DdsReadProbeStream(bytes, declaredLength: 128L + pitch);
        byte[] expected = [17, 34, 51, 128];

        var actual = DdsFile.Parse(stream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual.Rgba);
        Assert.Equal(128L + pitch, stream.Position);
        Assert.Equal(132, stream.BytesRead);
        Assert.InRange(stream.LargestReadRequest, 1, 128);
        Assert.True(stream.CanRead);
    }

    /// <summary>Physical truncation remains a named malformed-input failure even when stream length claims a complete surface.</summary>
    /// <param name="length">The physical prefix retained from the authored surface.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(127)]
    [InlineData(130)]
    public void TruncatedUnderlyingBytesFailWithoutClosingSource(int length)
    {
        var complete = CabinetThumbnailImages.Dds();
        using var stream = new DdsReadProbeStream(complete[..length], declaredLength: complete.LongLength);

        var failure = Assert.Throws<InvalidDataException>(() => DdsFile.Parse(stream, "short.dds", TestContext.Current.CancellationToken));

        Assert.Contains("short.dds", failure.Message, StringComparison.Ordinal);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.BytesRead, 0, length);
    }

    /// <summary>Dimension products beyond managed RGBA capacity are rejected before allocating or reading large pixels.</summary>
    /// <param name="width">The declared dimension within the reader's individual dimension limit.</param>
    /// <param name="height">The paired dimension whose RGBA product exceeds the managed array limit.</param>
    [Theory]
    [InlineData(65536, 65536)]
    [InlineData(65536, 8192)]
    public void OversizedDecodedExtentFailsBeforePixelRead(int width, int height)
    {
        var header = Surface(width, height, 32, width * 4, 0xFF0000, 0xFF00, 0xFF, 0xFF000000, []);
        using var stream = new DdsReadProbeStream(header, declaredLength: 128L + (long)width * height * 4);

        Assert.Throws<InvalidDataException>(() => DdsFile.Parse(stream, "oversized.dds", TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => DdsFile.Parse(header, "oversized.dds"));

        Assert.InRange(stream.BytesRead, 0, 128);
        Assert.True(stream.CanRead);
    }

    /// <summary>Pre-canceled input performs no source reads and preserves ownership.</summary>
    [Fact]
    public void PreCanceledDecodeDoesNotRead()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var stream = new DdsReadProbeStream(CabinetThumbnailImages.Dds());

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            DdsFile.Parse(stream, cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    /// <summary>Cancellation after the header or during a short pixel read returns no partial image or later-row reads.</summary>
    /// <param name="cancelAt">The physical position after the header or the first pixel byte.</param>
    [Theory]
    [InlineData(128)]
    [InlineData(129)]
    public void CancellationStopsPreparationOrPartialRow(int cancelAt)
    {
        var bytes = Surface(64, 2, 32, 256, 0xFF0000, 0xFF00, 0xFF, 0xFF000000, new byte[512]);
        using var cancellation = new CancellationTokenSource();
        using var stream = new DdsReadProbeStream(bytes, maximumRead: 1,
            cancellation: cancellation, cancelAtPosition: cancelAt);

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            DdsFile.Parse(stream, cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(cancelAt, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    /// <summary>Unavailable seeking is reported before consuming a source whose length policy cannot be established.</summary>
    [Fact]
    public void NonseekableInputIsRejectedWithoutRead()
    {
        using var stream = new DdsReadProbeStream(CabinetThumbnailImages.Dds(), seekable: false);

        Assert.Throws<NotSupportedException>(() => DdsFile.Parse(stream, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, stream.BytesRead);
        Assert.True(stream.CanRead);
    }

    /// <summary>The actual loose-image entry point decodes a DDS prefix without staging its two-megabyte suffix.</summary>
    [Fact]
    public void LooseFileDecodeAllocationDoesNotScaleWithEncodedSuffix()
    {
        var surface = CabinetThumbnailImages.Dds();
        var bytes = new byte[surface.Length + 2 * 1024 * 1024];
        surface.CopyTo(bytes, 0);
        bytes[^1] = 0x5A;
        WithFile(bytes, path =>
        {
            for (var attempt = 0; attempt < 3; attempt++)
                Assert.NotNull(LooseImageFile.Decode(path));

            var before = GC.GetAllocatedBytesForCurrentThread();
            var actual = LooseImageFile.Decode(path);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(DdsFile.Parse(surface).Rgba, actual.Rgba);
            Assert.Equal((1, 1, 32), (actual.Width, actual.Height, actual.Depth));
            Assert.InRange(allocated, 0, MaximumDecodeAllocation);
        });
    }

    /// <summary>A DDS decode failure through a real path preserves the byte API's failure type and releases the file.</summary>
    [Fact]
    public void LooseFileDecodeFailureReleasesCursor()
    {
        var bytes = CabinetThumbnailImages.Dds()[..130];
        var expected = Record.Exception(() => LooseImageFile.Decode(bytes, "surface.png", TestContext.Current.CancellationToken));
        Assert.NotNull(expected);
        WithFile(bytes, path =>
        {
            var actual = Record.Exception(() => LooseImageFile.Decode(path, TestContext.Current.CancellationToken));
            Assert.Equal(expected.GetType(), actual?.GetType());
        });
    }

    /// <summary>Authors only the standard uncompressed header and explicitly supplied physical top-mip bytes.</summary>
    /// <param name="width">The declared width, without an allocation based on that value.</param>
    /// <param name="height">The declared height, without an allocation based on that value.</param>
    /// <param name="bits">The source depth.</param>
    /// <param name="pitch">The declared row stride, which can intentionally be stale.</param>
    /// <param name="red">The red mask.</param>
    /// <param name="green">The green mask.</param>
    /// <param name="blue">The blue mask.</param>
    /// <param name="alpha">The alpha mask.</param>
    /// <param name="pixels">The exact stored bytes, including any row padding.</param>
    /// <returns>An independently authored DDS header and the supplied small payload.</returns>
    private static byte[] Surface(int width, int height, int bits, int pitch,
        uint red, uint green, uint blue, uint alpha, ReadOnlySpan<byte> pixels)
    {
        var bytes = new byte[128 + pixels.Length];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), height);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), pitch);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), red == 0 && green == 0 && blue == 0 ? 0x2u : 0x41u);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(88), bits);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(92), red);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(96), green);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), blue);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), alpha);
        pixels.CopyTo(bytes.AsSpan(128));
        return bytes;
    }

    /// <summary>Owns a mislabeled DDS file and verifies exact retention and exclusive reopening after each decode outcome.</summary>
    /// <param name="bytes">The fixture retained on disk for the duration of the assertions.</param>
    /// <param name="inspect">Assertions against the public path entry point.</param>
    private static void WithFile(byte[] bytes, Action<string> inspect)
    {
        var directory = Directory.CreateTempSubdirectory("awt-dds-decode-");
        var path = Path.Combine(directory.FullName, "surface.png");
        try
        {
            File.WriteAllBytes(path, bytes);
            inspect(path);
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(bytes.LongLength, exclusive.Length);
            var retained = new byte[bytes.Length];
            exclusive.ReadExactly(retained);
            Assert.Equal(bytes, retained);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory.FullName);
        }
    }
}

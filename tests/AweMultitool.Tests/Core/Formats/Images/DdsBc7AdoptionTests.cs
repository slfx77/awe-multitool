using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks typed BC7 through actual AWE image, archive, texture and export preparation paths.</summary>
public sealed class DdsBc7AdoptionTests
{
    /// <summary>Typed UNORM and sRGB surfaces retain stored byte samples without changing existing DDS metadata fields.</summary>
    /// <param name="format">The exact typed DXGI BC7 identity.</param>
    [Theory]
    [InlineData(98)]
    [InlineData(99)]
    public void TypedHeaderAndSpanPreserveSourceMetadataAndSamples(int format)
    {
        var bytes = Surface(format);
        var info = DdsFile.ReadInfo(bytes.AsSpan(0, 148));
        Assert.Equal((4, 4, 8, 2, "DX10", true),
            (info.Width, info.Height, info.Depth, info.MipMapCount, info.FourCc, info.HasAlpha));
        var image = DdsFile.Parse(bytes);
        Assert.Equal((4, 4, 8), (image.Width, image.Height, image.Depth));
        AssertPixels(image.Rgba, 16, 201, 41, 81);
    }

    /// <summary>Borrowed streams can start inside a container and advance only past the selected stored level.</summary>
    [Fact]
    public void EmbeddedStreamRetainsCursorContractForTopAndLowerLevels()
    {
        var bytes = Surface(98);
        byte[] embedded = [.. new byte[17], .. bytes, .. new byte[9]];
        using var stream = new DdsReadProbeStream(embedded, maximumRead: 3) { Position = 17 };
        var token = TestContext.Current.CancellationToken;
        var top = DdsFile.Parse(stream, "typed.dds", token);
        AssertPixels(top.Rgba, 16, 201, 41, 81);
        Assert.Equal(17 + 148 + 16, stream.Position);
        stream.Position = 17;
        var lower = DdsFile.ParseLevel(stream, 1, "typed.dds", token);
        Assert.Equal((2, 2, 8), (lower.Width, lower.Height, lower.Depth));
        AssertPixels(lower.Rgba, 4, 11, 31, 211);
        Assert.Equal(17 + bytes.Length, stream.Position);
        Assert.InRange(stream.LargestReadRequest, 1, 16 * 1024);
        Assert.True(stream.CanRead);
    }

    /// <summary>Archive previews use exact BC7 mips without passing an identified DDS into native media admission.</summary>
    [Fact]
    public async Task ArchivePreviewDecodesStoredLevelsAndLeavesOriginalBytesIntact()
    {
        var bytes = Surface(99);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 16,
            static (_, _) => throw new InvalidOperationException("BC7 must use DDS image admission.")), token);
        AssertPixels(Assert.IsType<CanvasImage>(top.Image).Rgba, 16, 201, 41, 81);
        Assert.Equal(DdsImageFormatIds.Bc7Srgb, Assert.IsType<DdsMipChainInfo>(top.Mips).FormatId);
        Assert.Null(top.MipDiagnostic);
        var lower = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 16, mipLevel: 1), token);
        AssertPixels(Assert.IsType<CanvasImage>(lower.Image).Rgba, 4, 11, 31, 211);
        Assert.Equal(1, lower.Level);
        using var exclusive = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var retained = new byte[bytes.Length];
        await exclusive.ReadExactlyAsync(retained, token);
        Assert.Equal(bytes, retained);
    }

    /// <summary>Loose textures, thumbnail admission and PNG conversion share the adopted DDS pixels under an unrelated extension.</summary>
    [Fact]
    public void LoosePreviewThumbnailAndExportUseTypedBc7()
    {
        using var fixture = new ArchivePreviewFileFixture(Surface(98));
        var token = TestContext.Current.CancellationToken;
        var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(fixture.PreparedPath));
        Assert.Equal((4, 4, 8), (info.Width, info.Height, info.Depth));
        AssertPixels(LooseImageFile.Decode(fixture.PreparedPath, token).Rgba, 16, 201, 41, 81);
        var reference = new CanvasRef { Origin = CanvasOrigin.LooseFile, SourcePath = fixture.PreparedPath, Name = "typed" };
        var preview = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 1, token);
        AssertPixels(preview.Image.Rgba, 4, 11, 31, 211);
        AssertPixels(LooseTextureSource.Instance.Decode(reference, token).Rgba, 16, 201, 41, 81);
        using var thumbnailInput = File.OpenRead(fixture.PreparedPath);
        Assert.True(TextureThumbnailDecoder.Fits(thumbnailInput, "typed", token));
        Assert.Equal(0, thumbnailInput.Position);
        AssertPixels(TextureThumbnailDecoder.Decode(thumbnailInput, "typed", token).Pixels.ToArray(), 16, 201, 41, 81);
        Assert.Equal(0, thumbnailInput.Position);
        var exported = LooseImageFile.Encode(fixture.PreparedPath, null, token);
        Assert.Equal((4, 4), (exported.Width, exported.Height));
        using var png = new MemoryStream(exported.Png, writable: false);
        AssertPixels(ImageFrameDecoder.Decode(png, 16, 4, token).Pixels.ToArray(), 16, 201, 41, 81);
        Assert.False(exported.HasTransparency);
    }

    /// <summary>A missing lower block leaves the top preview available with a nonfatal strict-chain diagnostic.</summary>
    [Fact]
    public async Task TruncatedLowerChainDoesNotInvalidateTopPixels()
    {
        var bytes = Surface(98)[..164];
        AssertPixels(DdsFile.Parse(bytes).Rgba, 16, 201, 41, 81);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 16), token);
        AssertPixels(Assert.IsType<CanvasImage>(top.Image).Rgba, 16, 201, 41, 81);
        Assert.Null(top.Mips);
        Assert.False(string.IsNullOrWhiteSpace(top.MipDiagnostic));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 16, mipLevel: 1), token));
    }

    /// <summary>Typeless BC7 and BC6H do not become supported through the new typed BC7 branch.</summary>
    /// <param name="format">A neighboring DXGI format whose semantics are not implemented by this adapter.</param>
    [Theory]
    [InlineData(97)]
    [InlineData(95)]
    [InlineData(96)]
    public void UnsupportedDxgiRemainsRejected(int format)
    {
        var bytes = Surface(format);
        Assert.Throws<NotSupportedException>(() => DdsFile.ReadInfo(bytes));
        Assert.Throws<NotSupportedException>(() => DdsFile.Parse(bytes));
        using var stream = new MemoryStream(bytes, writable: false);
        Assert.Throws<NotSupportedException>(() => DdsFile.Parse(stream, cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Authors a two-level two-dimensional DX10 DDS without invoking a BC7 encoder.</summary>
    /// <param name="format">The declared DXGI identity.</param><returns>One 4×4 block and a distinct stored 2×2 block.</returns>
    private static byte[] Surface(int format)
    {
        var bytes = new byte[180];
        "DDS "u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0xA1007);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 4);
        "DX10"u8.CopyTo(bytes.AsSpan(84));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108), 0x401008);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(128), format);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(132), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(140), 1);
        WriteConstantBlock(bytes.AsSpan(148, 16), 100, 20, 40);
        WriteConstantBlock(bytes.AsSpan(164, 16), 5, 15, 105);
        return bytes;
    }

    /// <summary>Authors mode-six equal endpoints, endpoint p-bits of one and zero interpolation indices.</summary>
    /// <param name="block">The zero-initialized sixteen-byte block.</param>
    /// <param name="red">Seven-bit red endpoint.</param><param name="green">Seven-bit green endpoint.</param>
    /// <param name="blue">Seven-bit blue endpoint.</param>
    private static void WriteConstantBlock(Span<byte> block, uint red, uint green, uint blue)
    {
        var bit = 0;
        WriteBits(block, ref bit, 64, 7);
        foreach (var component in new[] { red, green, blue, 127u })
        {
            WriteBits(block, ref bit, component, 7);
            WriteBits(block, ref bit, component, 7);
        }
        WriteBits(block, ref bit, 3, 2);
    }

    /// <summary>Writes independently specified least-significant-first bits into one fixture block.</summary>
    /// <param name="bytes">The zero-initialized destination.</param><param name="position">Next bit offset.</param>
    /// <param name="value">Low-order bits to write.</param><param name="count">Number of authored bits.</param>
    private static void WriteBits(Span<byte> bytes, ref int position, uint value, int count)
    {
        for (var index = 0; index < count; index++, position++)
            bytes[position / 8] |= (byte)(((value >> index) & 1) << (position % 8));
    }

    /// <summary>Checks every decoded sample, including padded-block cropping and opaque alpha.</summary>
    /// <param name="pixels">Actual tightly packed RGBA.</param><param name="count">Expected visible texels.</param>
    /// <param name="red">Expected red.</param><param name="green">Expected green.</param><param name="blue">Expected blue.</param>
    private static void AssertPixels(byte[] pixels, int count, byte red, byte green, byte blue) =>
        Assert.Equal(Enumerable.Repeat(new[] { red, green, blue, (byte)255 }, count).SelectMany(pixel => pixel), pixels);
}

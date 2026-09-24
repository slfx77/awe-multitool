using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny.Textures;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks portable Bink raw mip decoding and admission without a native runtime or corpus.</summary>
public sealed class Gr2BinkTextureDecoderTests
{
    /// <summary>Opaque tiny mips store three bytes per pixel, including when the scaled-RGB flag is present.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void SingleOpaquePixelAddsOpaqueAlpha(int subFormat)
    {
        byte[] source = [19, 87, 203];
        Gr2BinkTextureDecoder.Validate(source, 1, 1, subFormat);
        byte[] result = Gr2BinkTextureDecoder.Decode(source, 1, 1, subFormat,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 19, 87, 203, 255 }, result);
        Assert.Equal(new byte[] { 19, 87, 203 }, source);
    }

    /// <summary>Alpha tiny mips preserve straight RGBA bytes even for a fully transparent colored pixel.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void SingleTransparentPixelPreservesColorAndOwnsItsOutput(int subFormat)
    {
        byte[] source = [211, 103, 37, 0];
        Gr2BinkTextureDecoder.Validate(source, 1, 1, subFormat);
        byte[] result = Gr2BinkTextureDecoder.Decode(source, 1, 1, subFormat,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(source, result);
        Assert.NotSame(source, result);
        result[0] = 0;
        Assert.Equal(211, source[0]);
    }

    /// <summary>Rectangular raw mips preserve row order and skip the compressed-plane color transform.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void RectangularRawMipPreservesEveryPixel(int subFormat)
    {
        byte[] rgba =
        [
            255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 0,
            11, 67, 109, 7, 197, 131, 73, 231, 3, 5, 13, 255
        ];
        bool hasAlpha = (subFormat & 1) != 0;
        byte[] source = hasAlpha ? (byte[])rgba.Clone() : RemoveAlpha(rgba);
        if (!hasAlpha)
        {
            for (int offset = 3; offset < rgba.Length; offset += 4)
            {
                rgba[offset] = 255;
            }
        }

        Gr2BinkTextureDecoder.Validate(source, 3, 2, subFormat);
        Assert.Equal(rgba, Gr2BinkTextureDecoder.Decode(source, 3, 2, subFormat,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>The 256-pixel raw boundary depends on area and admits narrow as well as square mips.</summary>
    [Theory]
    [InlineData(16, 16, 0)]
    [InlineData(16, 16, 1)]
    [InlineData(1, 256, 2)]
    [InlineData(256, 1, 3)]
    [InlineData(16, 16, 4)]
    [InlineData(16, 16, 5)]
    [InlineData(1, 256, 6)]
    [InlineData(256, 1, 7)]
    public void ExactRawAreaBoundaryDoesNotRequireWaveletDimensions(int width, int height, int subFormat)
    {
        byte[] rgba = new byte[256 * 4];
        for (int pixel = 0; pixel < 256; pixel++)
        {
            rgba[pixel * 4] = (byte)pixel;
            rgba[pixel * 4 + 1] = (byte)(255 - pixel);
            rgba[pixel * 4 + 2] = (byte)(pixel ^ 0x5a);
            rgba[pixel * 4 + 3] = (subFormat & 1) != 0 ? (byte)pixel : (byte)255;
        }

        byte[] source = (subFormat & 1) != 0 ? (byte[])rgba.Clone() : RemoveAlpha(rgba);
        Assert.Equal(rgba, Gr2BinkTextureDecoder.Decode(source, width, height, subFormat,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Every small mip must contain exactly its declared RGB or RGBA pixels with no trailing bytes.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    [InlineData(1, 5)]
    [InlineData(2, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 3)]
    [InlineData(3, 5)]
    [InlineData(4, 2)]
    [InlineData(4, 4)]
    [InlineData(5, 3)]
    [InlineData(5, 5)]
    [InlineData(6, 2)]
    [InlineData(6, 4)]
    [InlineData(7, 3)]
    [InlineData(7, 5)]
    public void TruncatedAndTrailingRawPayloadsAreRejected(int subFormat, int storedLength)
    {
        byte[] source = new byte[storedLength];
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Validate(source, 1, 1, subFormat));
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Decode(source, 1, 1, subFormat,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Invalid dimensions cannot wrap arithmetic or enter raw or compressed pixel allocation.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void InvalidDimensionsAreRejected(int width, int height)
    {
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Validate(ReadOnlyMemory<byte>.Empty, width, height, 0));
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Decode(ReadOnlyMemory<byte>.Empty, width, height, 0,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Unknown flags remain explicit even for otherwise valid raw-sized data.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void UnsupportedSubformatsAreRejectedBeforeRawBypass(int subFormat)
    {
        byte[] source = (subFormat & 1) != 0 ? [1, 2, 3, 4] : [1, 2, 3];
        Assert.Throws<NotSupportedException>(() => Gr2BinkTextureDecoder.Validate(source, 1, 1, subFormat));
        Assert.Throws<NotSupportedException>(() => Gr2BinkTextureDecoder.Decode(source, 1, 1, subFormat,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>A nonpositive caller budget is invalid independently of the input's encoded contents.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void NonpositiveCallerBudgetIsRejected(long maximumWorkingBytes)
    {
        byte[] source = [17, 23, 31];
        Assert.Throws<ArgumentOutOfRangeException>(() => Gr2BinkTextureDecoder.Validate(source, 1, 1, 0, maximumWorkingBytes));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gr2BinkTextureDecoder.Decode(source, 1, 1, 0, maximumWorkingBytes,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Output admission rejects a positive insufficient memory budget before decoding a valid raw mip.</summary>
    [Fact]
    public void InsufficientWorkingBudgetIsRejected()
    {
        byte[] source = [17, 23, 31];
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Validate(source, 1, 1, 0, 1));
        Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Decode(source, 1, 1, 0, 1,
            TestContext.Current.CancellationToken));
        Assert.Equal(new byte[] { 17, 23, 31, 255 }, Gr2BinkTextureDecoder.Decode(source, 1, 1, 0, 4096,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Compressed-plane headers must fit their actual payload before entropy or wavelet decoding starts.</summary>
    [Fact]
    public void MissingAndOversizedCompressedPlaneHeadersAreRejected()
    {
        byte[] truncatedHeader = [0, 0, 0];
        byte[] oversizedPlane = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(oversizedPlane.AsSpan(4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(oversizedPlane.AsSpan(8), uint.MaxValue);
        foreach (byte[] source in new[] { truncatedHeader, oversizedPlane })
        {
            Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Validate(source, 32, 16, 0));
            Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Decode(source, 32, 16, 0,
                cancellationToken: TestContext.Current.CancellationToken));
        }
    }

    /// <summary>Valid framing cannot let a truncated old-format raw field borrow bytes from the next plane.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void PlaneEntropyCannotReadIntoFollowingPlane(int subFormat, bool constantLowBand)
    {
        byte[] source = MinimalPlaneStreams((subFormat & 1) == 0 ? 3 : 4, constantLowBand ? 1u : 0u);
        // A nonconstant low band needs 1+16+16 bits; a constant low band followed by
        // the first high-band quantizer also needs 1+16+16. Only 32 bits belong to it.
        Gr2BinkTextureDecoder.Validate(source, 32, 16, subFormat);
        var error = Assert.Throws<InvalidDataException>(() => Gr2BinkTextureDecoder.Decode(source, 32, 16, subFormat,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("raw-bit", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Cancellation wins before decoding, including before malformed input or unsupported flags are inspected.</summary>
    [Fact]
    public void PreCanceledDecodeProducesNoPixels()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2BinkTextureDecoder.Decode(new byte[] { 1, 2, 3 }, 1, 1, 0,
            cancellationToken: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2BinkTextureDecoder.Decode(ReadOnlyMemory<byte>.Empty, 0, 0, -1, 0,
            canceled.Token));
    }

    /// <summary>Creates stored RGB bytes from explicit expected RGBA pixels without changing channel or row order.</summary>
    private static byte[] RemoveAlpha(byte[] rgba)
    {
        byte[] rgb = new byte[rgba.Length / 4 * 3];
        for (int pixel = 0; pixel < rgba.Length / 4; pixel++)
        {
            rgba.AsSpan(pixel * 4, 3).CopyTo(rgb.AsSpan(pixel * 3, 3));
        }

        return rgb;
    }

    /// <summary>Builds structurally complete planes with one word each of arithmetic and raw data, without padding.</summary>
    private static byte[] MinimalPlaneStreams(int planeCount, uint firstRawWord)
    {
        byte[] source = new byte[4 + planeCount * 16];
        for (int plane = 0; plane < planeCount; plane++)
        {
            int offset = 4 + plane * 16;
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset + 4), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset + 12), firstRawWord);
        }

        return source;
    }
}

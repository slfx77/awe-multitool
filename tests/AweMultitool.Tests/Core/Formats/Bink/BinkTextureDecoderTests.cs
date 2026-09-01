using System.Buffers.Binary;
using AweMultitool.Core.Formats.Bink;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Bink;

public sealed class BinkTextureDecoderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(39)]
    [InlineData(51)]
    public void RejectsTruncatedContainers(int length)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            BinkTextureDecoder.Decode(new byte[length]));

        Assert.Contains("truncated", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsAnotherBinkVersion()
    {
        var bink = HeaderOnly();
        bink[3] = (byte)'h';

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("only BIKi", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(43u)]
    [InlineData(49u)]
    [InlineData(uint.MaxValue)]
    public void RejectsAFalseContainerLength(uint declaredSize)
    {
        var bink = HeaderOnly();
        Write(bink, 4, declaredSize);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("declared size", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(2u, 2u)]
    [InlineData(1u, 0u)]
    [InlineData(1u, 2u)]
    public void RejectsAnythingExceptOneMirroredFrame(uint frameCount, uint repeatedCount)
    {
        var bink = HeaderOnly();
        Write(bink, 8, frameCount);
        Write(bink, 16, repeatedCount);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("single-frame", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0u, 2u)]
    [InlineData(4097u, 2u)]
    [InlineData(uint.MaxValue, 2u)]
    [InlineData(3u, 2u)]
    [InlineData(2u, 3u)]
    public void RejectsImpossibleOrNon420Dimensions(uint width, uint height)
    {
        var bink = HeaderOnly();
        Write(bink, 20, width);
        Write(bink, 24, height);

        Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));
    }

    [Theory]
    [InlineData(0u, 1u)]
    [InlineData(1u, 0u)]
    [InlineData(0u, 0u)]
    public void RejectsAZeroFrameRate(uint numerator, uint denominator)
    {
        var bink = HeaderOnly();
        Write(bink, 28, numerator);
        Write(bink, 32, denominator);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("frame rate", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x0000_0001u)]
    [InlineData(0x0002_0000u)]
    [InlineData(0x8000_0000u)]
    [InlineData(0x0010_0001u)]
    public void RejectsFlagsOutsideTheObservedOptionalAlphaBit(uint flags)
    {
        var bink = HeaderOnly();
        Write(bink, 36, flags);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("unsupported video flags", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsAudioTracks()
    {
        var bink = HeaderOnly();
        Write(bink, 40, 1);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("audio-bearing", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4u, 2u, false)]
    [InlineData(2u, 4u, false)]
    [InlineData(2u, 2u, true)]
    public void RejectsAnEnclosingGrannyWrapperMismatchBeforeReadingTheFrame(
        uint expectedWidth, uint expectedHeight, bool expectedAlpha)
    {
        var bink = HeaderOnly();

        var error = Assert.Throws<InvalidDataException>(() =>
            BinkTextureDecoder.Decode(
                bink, expectedWidth, expectedHeight, expectedAlpha));

        Assert.Contains("Granny wrapper", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsAFrameWithoutTheKeyMarker()
    {
        var bink = HeaderOnly();
        Write(bink, 44, 52);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("key frame", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(49u, 56u)]
    [InlineData(53u, 54u)]
    [InlineData(57u, 56u)]
    public void RejectsAFrameIndexOutsideTheContainer(uint keyedStart, uint end)
    {
        var bink = HeaderOnly();
        Write(bink, 44, keyedStart);
        Write(bink, 48, end);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("frame span", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsPaddingBetweenTheIndexAndOnlyFrame()
    {
        var bink = HeaderOnly(60);
        Write(bink, 12, 4);
        Write(bink, 44, 57); // Frame starts at 56, leaving four bytes after the index.

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("frame span", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3u)]
    [InlineData(5u)]
    [InlineData(57u)]
    public void RejectsAnInconsistentLargestFrameSize(uint largestFrame)
    {
        var bink = HeaderOnly();
        Write(bink, 12, largestFrame);

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("largest-frame size", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void HugeHeaderDimensionsDoNotAllocateBeforeTheFrameIsValidated()
    {
        var bink = HeaderOnly();
        Write(bink, 20, 4096);
        Write(bink, 24, 4096);
        Write(bink, 44, 52); // Deliberately clear the key-frame bit.

        var error = Assert.Throws<InvalidDataException>(() => BinkTextureDecoder.Decode(bink));

        Assert.Contains("key frame", error.Message, StringComparison.Ordinal);
    }

    private static byte[] HeaderOnly(int length = 56)
    {
        var bink = new byte[length];
        "BIKi"u8.CopyTo(bink);
        Write(bink, 4, checked((uint)bink.Length - 8));
        Write(bink, 8, 1);      // one frame
        Write(bink, 12, checked((uint)length - 52)); // largest-frame size
        Write(bink, 16, 1);     // repeated frame count in BIKi
        Write(bink, 20, 2);     // width
        Write(bink, 24, 2);     // height
        Write(bink, 28, 1);     // frame-rate numerator
        Write(bink, 32, 1);     // frame-rate denominator
        Write(bink, 36, 0);     // video flags
        Write(bink, 40, 0);     // audio tracks
        Write(bink, 44, 53);    // frame offset 52, low bit marks a key frame
        Write(bink, 48, checked((uint)length)); // terminal frame index
        return bink;
    }

    private static void Write(Span<byte> destination, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], value);
}

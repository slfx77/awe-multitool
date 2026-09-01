using AweMultitool.Core.Formats.Bink;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Bink;

public sealed class BinkBitReaderTests
{
    [Fact]
    public void ReadsLeastSignificantBitFirstAcrossByteBoundaries()
    {
        var reader = new BinkBitReader(new byte[] { 0xD6, 0x2D });

        Assert.Equal(0b110u, reader.GetBits(3));
        Assert.Equal(0b0111010u, reader.GetBits(7));
        Assert.Equal(0b001011u, reader.GetBits(6));
        Assert.Equal(16, reader.BitPosition);
        Assert.Equal(16, reader.BitLength);
    }

    [Fact]
    public void ReadsAFullLittleEndianWord()
    {
        var reader = new BinkBitReader(new byte[] { 0x78, 0x56, 0x34, 0x12 });

        Assert.Equal(0x12345678u, reader.GetBits(32));
        Assert.Equal(32, reader.BitPosition);
    }

    [Theory]
    [InlineData(0x05, 5)]
    [InlineData(0x15, -5)]
    public void SignedMarkerReadsMagnitudeThenSign(byte encoded, int expected)
    {
        var reader = new BinkBitReader(new[] { encoded });

        Assert.Equal(expected, reader.GetSignedMarker(4));
        Assert.Equal(5, reader.BitPosition);
    }

    [Fact]
    public void ZeroSignedMarkerDoesNotConsumeASignBit()
    {
        var reader = new BinkBitReader(new byte[] { 0xF0 });

        Assert.Equal(0, reader.GetSignedMarker(4));
        Assert.Equal(4, reader.BitPosition);
        Assert.Equal(0xFu, reader.GetBits(4));
    }

    [Fact]
    public void AlignmentAdvancesToTheNextThirtyTwoBitBoundary()
    {
        var reader = new BinkBitReader(new byte[]
        {
            0x1F, 0x11, 0x22, 0x33,
            0xA5, 0x55, 0x66, 0x77,
        });

        Assert.Equal(0x1Fu, reader.GetBits(5));
        reader.AlignTo32();

        Assert.Equal(32, reader.BitPosition);
        Assert.Equal(0xA5u, reader.GetBits(8));
    }

    [Fact]
    public void AlignmentAtABoundaryDoesNotConsumeAnotherWord()
    {
        var reader = new BinkBitReader(new byte[] { 0, 0, 0, 0, 0xA5 });
        _ = reader.GetBits(32);

        reader.AlignTo32();

        Assert.Equal(32, reader.BitPosition);
        Assert.Equal(0xA5u, reader.GetBits(8));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(33)]
    public void InvalidBitCountsAreRejectedWithoutMovingTheCursor(int count)
    {
        var reader = new BinkBitReader(new byte[] { 0xFF });

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetBits(count));
        Assert.Equal(0, reader.BitPosition);
    }

    [Fact]
    public void EmptyReadIsRejectedWithoutMovingTheCursor()
    {
        var reader = new BinkBitReader(ReadOnlyMemory<byte>.Empty);

        Assert.Throws<InvalidDataException>(() => reader.GetBit());
        Assert.Equal(0, reader.BitPosition);
    }

    [Fact]
    public void TruncatedMultiBitReadIsAtomic()
    {
        var reader = new BinkBitReader(new byte[] { 0xFF });

        Assert.Throws<InvalidDataException>(() => reader.GetBits(9));
        Assert.Equal(0, reader.BitPosition);

        Assert.Equal(0x7Fu, reader.GetBits(7));
        Assert.Throws<InvalidDataException>(() => reader.GetBits(2));
        Assert.Equal(7, reader.BitPosition);
    }

    [Fact]
    public void TruncatedSignedMarkerReadIsAtomic()
    {
        var reader = new BinkBitReader(new byte[] { 0x01 });

        Assert.Throws<InvalidDataException>(() => reader.GetSignedMarker(8));
        Assert.Equal(0, reader.BitPosition);
    }

    [Fact]
    public void AlignmentPastTheInputIsRejectedWithoutMovingTheCursor()
    {
        var reader = new BinkBitReader(new byte[] { 0x01, 0x02 });
        Assert.Equal(1, reader.GetBit());

        Assert.Throws<InvalidDataException>(() => reader.AlignTo32());
        Assert.Equal(1, reader.BitPosition);
    }
}

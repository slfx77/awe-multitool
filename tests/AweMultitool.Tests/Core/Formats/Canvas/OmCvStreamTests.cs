using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Exercises canvas decoding through borrowed streams without materializing their trailing data.</summary>
public sealed class OmCvStreamTests
{
    /// <summary>Partial stream reads retain every supported PackBits unit size and exact consumed length.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public void StreamMatchesSpanWithPartialReadsAndTrailingExtent(int unitSize, bool extendedPackedLength)
    {
        var payload = CreateCanvas(unitSize, extendedPackedLength);
        var expected = OmCvDecoder.Decode(payload, "fixture", out var expectedConsumed);
        const int origin = 17;
        var container = new byte[origin + payload.Length];
        payload.CopyTo(container, origin);
        using var stream = new ObservedStream(container, extraLength: 1L << 32) { Position = origin };

        var actual = OmCvDecoder.Decode(stream, "fixture", out var consumed, TestContext.Current.CancellationToken);

        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        Assert.Equal(expected.Depth, actual.Depth);
        Assert.Equal(expected.Rgba, actual.Rgba);
        Assert.Null(actual.SourcePalette);
        Assert.Equal(payload.Length, expectedConsumed);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.MaximumRequest, 1, 8);
        Assert.InRange(stream.TotalBytesRead, 1, payload.Length);
        Assert.Equal(0x22, actual.Rgba[8]);
        Assert.Equal(0x33, actual.Rgba[9]);
        Assert.Equal(0x44, actual.Rgba[10]);
        Assert.Equal(0xff, actual.Rgba[11]);
    }

    /// <summary>A long unused palette description and inverse cube are skipped while legacy transparency is retained.</summary>
    [Fact]
    public void PaletteMetadataIsSkippedWithoutReadingOrBufferingItsDescription()
    {
        var payload = CreatePaletteCanvas(1024 * 1024);
        var expected = OmCvDecoder.Decode(payload, "palette", out var expectedConsumed);
        using var stream = new ObservedStream(payload);

        var actual = OmCvDecoder.Decode(stream, "palette", out var consumed, TestContext.Current.CancellationToken);

        Assert.Equal(expected.Rgba, actual.Rgba);
        byte[] expectedRgba = [255, 255, 255, 0, 0, 0, 0, 255];
        Assert.Equal(expectedRgba, actual.Rgba);
        Assert.Equal(payload.Length, consumed);
        Assert.Equal(expectedConsumed, consumed);
        Assert.InRange(stream.TotalBytesRead, 1, 128);
        Assert.NotNull(actual.SourcePalette);
        Assert.Equal(12, actual.SourcePalette.OriginalByteLength);
        Assert.Equal(2, actual.SourcePalette.Entries.Count);
        Assert.Empty(actual.SourcePalette.AuxiliaryTables);
        Assert.Equal(0, stream.Position);
        Assert.True(OmCvDecoder.TryReadInfo(payload, out var info));
        Assert.Equal(2, info.Width);
    }

    /// <summary>Malformed and truncated candidates restore the borrowed origin instead of retaining a partially advanced cursor.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(12)]
    [InlineData(20)]
    [InlineData(29)]
    [InlineData(31)]
    [InlineData(45)]
    public void TruncatedPayloadRestoresPosition(int length)
    {
        var payload = CreateCanvas(1, false)[..length];
        var container = new byte[payload.Length + 9];
        payload.CopyTo(container, 9);
        using var stream = new ObservedStream(container) { Position = 9 };

        var failure = Record.Exception(() => OmCvDecoder.Decode(stream, "truncated", out _, TestContext.Current.CancellationToken));

        Assert.True(failure is InvalidDataException or ArgumentException, failure?.ToString());
        Assert.Equal(9, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>A stream that physically ends before its captured extent reports truncation without taking ownership.</summary>
    [Fact]
    public void PrematureUnderlyingEndRestoresPosition()
    {
        var payload = CreateCanvas(1, false);
        using var stream = new ObservedStream(payload[..^1], extraLength: 1);

        Assert.Throws<EndOfStreamException>(() => OmCvDecoder.Decode(stream, "short read", out _, TestContext.Current.CancellationToken));

        Assert.Equal(0, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>The declared packed byte budget still bounds scanline runs even when source bytes exist.</summary>
    [Fact]
    public void MalformedPackedRunRetainsFailureBehavior()
    {
        var payload = CreateCanvas(1, false);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(30), 0);
        using var stream = new ObservedStream(payload);

        Assert.Throws<InvalidDataException>(() => OmCvDecoder.Decode(payload, "run", out _));
        Assert.Throws<InvalidDataException>(() => OmCvDecoder.Decode(stream, "run", out _, TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
    }

    /// <summary>Cancellation before reading or between partial reads leaves the caller's stream usable and positioned.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CancellationRestoresPosition(bool cancelBeforeReading)
    {
        using var cancellation = new CancellationTokenSource();
        using var stream = new ObservedStream(CreateCanvas(4, false),
            afterRead: cancelBeforeReading ? null : cancellation.Cancel);
        if (cancelBeforeReading) cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            OmCvDecoder.Decode(stream, "cancel", out _, cancellation.Token));

        Assert.Equal(0, stream.Position);
        Assert.True(stream.CanRead);
        if (cancelBeforeReading) Assert.Equal(0, stream.TotalBytesRead);
    }

    /// <summary>Encodes repeat and literal rows, including a no-op control and optional excess declared packed units.</summary>
    private static byte[] CreateCanvas(int unitSize, bool extendedPackedLength)
    {
        using var body = new MemoryStream();
        var repeat = new byte[unitSize * 2];
        WriteControl(repeat, -(8 / unitSize) + 1, unitSize);
        repeat.AsSpan(unitSize).Fill(0x11);
        WriteRow(body, repeat, extendedPackedLength ? unitSize * 3 : 0);
        var literal = new byte[unitSize * 2 + 8];
        WriteControl(literal, -128, unitSize);
        WriteControl(literal.AsSpan(unitSize), 8 / unitSize - 1, unitSize);
        byte[] colors = [0, 0x22, 0x33, 0x44, 0, 0x55, 0x66, 0x77];
        colors.CopyTo(literal, unitSize * 2);
        WriteRow(body, literal, extendedPackedLength ? unitSize * 3 : 0);
        var payload = new byte[30 + body.Length];
        "OmCv"u8.CopyTo(payload);
        "OmGW"u8.CopyTo(payload.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), 2);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), 2);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(16), 32);
        payload[18] = unitSize switch { 1 => 0, 2 => 1, _ => 2 };
        payload[19] = 1;
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), 8);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(26), (uint)body.Length);
        body.GetBuffer().AsSpan(0, (int)body.Length).CopyTo(payload.AsSpan(30));
        return payload;
    }

    /// <summary>Writes the little-endian truncated PackBits control representation used for each unit size.</summary>
    private static void WriteControl(Span<byte> bytes, int control, int unitSize)
    {
        if (unitSize == 1) bytes[0] = unchecked((byte)(sbyte)control);
        else
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)control);
            if (unitSize == 4)
            {
                bytes[2] = 0xAA;
                bytes[3] = 0x55;
            }
        }
    }

    /// <summary>Writes one scanline whose decoded width may end before the declared packed-unit budget.</summary>
    private static void WriteRow(Stream stream, byte[] encoded, int excessPackedBytes)
    {
        Span<byte> header = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(header, (short)(encoded.Length + excessPackedBytes));
        stream.Write(header);
        stream.Write(encoded);
    }

    /// <summary>Encodes a version-zero palettized canvas with a long description and unused inverse cube.</summary>
    private static byte[] CreatePaletteCanvas(int descriptionLength)
    {
        var entriesOffset = 42 + descriptionLength;
        var bufferOffset = entriesOffset + 4 + 12 + 4096;
        var payload = new byte[bufferOffset + 4 + 5];
        "OmMC"u8.CopyTo(payload);
        "OmGW"u8.CopyTo(payload.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), 2);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(16), 8);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), 2);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(22), 1);
        payload.AsSpan(24, 6).Fill(0xff);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(30), 1);
        "OPa2"u8.CopyTo(payload.AsSpan(32));
        payload.AsSpan(36, 2).Fill(0xff);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(38), (uint)descriptionLength);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(entriesOffset), 2);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(bufferOffset), 5);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(bufferOffset + 4), 3);
        payload[bufferOffset + 6] = 1;
        payload[bufferOffset + 7] = 0;
        payload[bufferOffset + 8] = 1;
        return payload;
    }

    /// <summary>Measures requested ranges and simulates partial reads, trailing virtual extent, and deterministic cancellation.</summary>
    private sealed class ObservedStream(byte[] bytes, long extraLength = 0, Action? afterRead = null) : MemoryStream(bytes)
    {
        /// <summary>The largest caller-requested read, before partial-read truncation.</summary>
        public int MaximumRequest { get; private set; }
        /// <summary>The physical bytes read, excluding skipped source ranges.</summary>
        public int TotalBytesRead { get; private set; }
        /// <summary>The captured extent may contain a large unread tail or end early for truncation coverage.</summary>
        public override long Length => base.Length + extraLength;

        /// <summary>Returns at most three physical bytes and records each requested range before optional cancellation.</summary>
        public override int Read(Span<byte> buffer)
        {
            MaximumRequest = Math.Max(MaximumRequest, buffer.Length);
            var read = base.Read(buffer[..Math.Min(buffer.Length, 3)]);
            TotalBytesRead += read;
            afterRead?.Invoke();
            return read;
        }
    }
}

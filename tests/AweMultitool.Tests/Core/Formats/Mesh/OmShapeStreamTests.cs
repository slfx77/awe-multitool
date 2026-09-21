using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Omt;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks bounded shape parsing against authored geometry, malformed data and borrowed stream lifetime.</summary>
public sealed class OmShapeStreamTests
{
    /// <summary>All supported layouts retain geometry and material identity across partial reads at a nonzero origin.</summary>
    /// <param name="version">The shape revision selecting legacy corner and header layouts.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PartialReadsPreserveGeometryAndIncomingPosition(int version)
    {
        var bytes = BuildShape(version);
        var expected = OmShapeFile.Parse(bytes, "fixture");
        using var source = new ShapeReadStream(bytes, maximumRead: 3);

        var actual = OmShapeFile.Parse(source, "fixture", TestContext.Current.CancellationToken);

        AssertShapeEqual(expected, actual);
        Assert.Equal(bytes.Length, actual.BytesConsumed);
        Assert.Equal(new Vector4(1, 2, 3, 4), actual.VisualSphere);
        Assert.Equal(3, actual.Vertices.Length);
        Assert.Equal(1, actual.TriangleCount);
        Assert.True(actual.Polygons[0].TwoSided);
        Assert.Equal(73, actual.Polygons[0].MaterialChunkId);
        Assert.Equal(version > 1 ? 2 : 0, actual.Polygons[0].Vertices[0].NormalIndex);
        Assert.Equal(ShapeReadStream.Origin, source.Position);
        Assert.True(source.CanRead);
        Assert.InRange(source.MaximumRequestedRead, 1, 16);
    }

    /// <summary>A large trailing extent does not affect allocations or cause unrelated bytes to be read.</summary>
    [Fact]
    public void TrailingContainerBytesRemainUnread()
    {
        var bytes = BuildShape(2);
        using var source = new ShapeReadStream(bytes, declaredLength: 512L * 1024 * 1024);

        var actual = OmShapeFile.Parse(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(bytes.Length, actual.BytesConsumed);
        Assert.True(source.BytesRead <= bytes.Length);
        Assert.True(source.FurthestRead <= ShapeReadStream.Origin + bytes.Length);
        Assert.Equal(ShapeReadStream.Origin, source.Position);
    }

    /// <summary>Unfilled and absent material links retain the original negative identity.</summary>
    /// <param name="loadMaterial">Whether the polygon includes a stream-link field.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingMaterialLinksRemainUnresolved(bool loadMaterial)
    {
        var bytes = BuildShape(2, loadMaterial, filled: false);
        using var source = new ShapeReadStream(bytes);

        var actual = OmShapeFile.Parse(source, cancellationToken: TestContext.Current.CancellationToken);

        AssertShapeEqual(OmShapeFile.Parse(bytes), actual);
        Assert.Equal(-1, actual.Polygons[0].MaterialChunkId);
        Assert.Equal(bytes.Length, actual.BytesConsumed);
    }

    /// <summary>Recognized later revisions remain explicit failures instead of returning incomplete geometry.</summary>
    /// <param name="version">The revision whose extra-pass blocks remain unsupported.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void UnsupportedRevisionsPreserveFailureAndOwnership(int version)
    {
        var bytes = BuildShape(version);
        using var source = new ShapeReadStream(bytes);
        var expected = Assert.Throws<NotSupportedException>(() => OmShapeFile.Parse(bytes, "fixture"));

        var actual = Assert.Throws<NotSupportedException>(() =>
            OmShapeFile.Parse(source, "fixture", TestContext.Current.CancellationToken));

        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(ShapeReadStream.Origin, source.Position);
        Assert.True(source.CanRead);
    }

    /// <summary>Every truncation fails identically on both paths and restores the borrowed cursor.</summary>
    [Fact]
    public void TruncatedFieldsRetainSpanFailureTypes()
    {
        var bytes = BuildShape(2);
        for (var length = 0; length < bytes.Length; length++)
        {
            var truncated = bytes[..length];
            var expected = Record.Exception(() => OmShapeFile.Parse(truncated));
            using var source = new ShapeReadStream(truncated);

            var actual = Record.Exception(() =>
                OmShapeFile.Parse(source, cancellationToken: TestContext.Current.CancellationToken));

            Assert.NotNull(expected);
            Assert.NotNull(actual);
            Assert.Equal(expected.GetType(), actual.GetType());
            Assert.Equal(ShapeReadStream.Origin, source.Position);
            Assert.True(source.CanRead);
        }
    }

    /// <summary>A bogus count cannot allocate a polygon array larger than its available encoded extent.</summary>
    [Fact]
    public void ImpossiblePolygonCountsFailBeforeAllocation()
    {
        var bytes = BuildShape(2);
        const int polygonCountOffset = 46 + 4 + 3 * 12;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(polygonCountOffset), int.MaxValue);
        using var source = new ShapeReadStream(bytes);

        var error = Assert.Throws<InvalidDataException>(() =>
            OmShapeFile.Parse(source, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("polygons do not fit", error.Message);
        Assert.Equal(ShapeReadStream.Origin, source.Position);
    }

    /// <summary>Cancellation before or during partial reads closes neither the stream nor its caller-owned position.</summary>
    /// <param name="cancelAfterReads">Zero cancels before parsing; a positive value cancels during decoder reads.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void CancellationRestoresBorrowedPosition(int cancelAfterReads)
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var source = new ShapeReadStream(BuildShape(2), maximumRead: 2,
            cancelAfterReads: cancelAfterReads, cancellation: canceled);
        if (cancelAfterReads == 0) canceled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            OmShapeFile.Parse(source, cancellationToken: canceled.Token));

        Assert.Equal(ShapeReadStream.Origin, source.Position);
        Assert.True(source.CanRead);
        if (cancelAfterReads == 0) Assert.Equal(0, source.BytesRead);
        else Assert.True(source.BytesRead > 0);
    }

    /// <summary>Compares complete decoded results, including per-corner UVs and material links.</summary>
    /// <param name="expected">The span-decoded geometry.</param>
    /// <param name="actual">The stream-decoded geometry.</param>
    private static void AssertShapeEqual(OmShape expected, OmShape actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.VisualSphere, actual.VisualSphere);
        Assert.Equal(expected.Vertices, actual.Vertices);
        Assert.Equal(expected.Normals, actual.Normals);
        Assert.Equal(expected.BytesConsumed, actual.BytesConsumed);
        Assert.Equal(expected.Polygons.Length, actual.Polygons.Length);
        for (var i = 0; i < expected.Polygons.Length; i++)
        {
            Assert.Equal(expected.Polygons[i].Vertices, actual.Polygons[i].Vertices);
            Assert.Equal(expected.Polygons[i].Normal, actual.Polygons[i].Normal);
            Assert.Equal(expected.Polygons[i].TwoSided, actual.Polygons[i].TwoSided);
            Assert.Equal(expected.Polygons[i].MaterialChunkId, actual.Polygons[i].MaterialChunkId);
        }
    }

    /// <summary>Encodes one triangle using the selected legacy layout and optional database material link.</summary>
    /// <param name="version">The shape revision.</param>
    /// <param name="loadMaterial">Whether the polygon encodes a stream link.</param>
    /// <param name="filled">Whether that link carries a chunk identity.</param>
    /// <returns>The exact consumed shape payload.</returns>
    private static byte[] BuildShape(int version, bool loadMaterial = true, bool filled = true)
    {
        using var output = new MemoryStream();
        output.Write("3DSP"u8);
        WriteWord(output, version);
        for (var i = 1; i <= 4; i++) WriteFloat(output, i);
        output.Write(new byte[16]);
        if (version is > 0 and < 3) output.Write(new byte[6]);
        WriteWord(output, 3);
        for (var i = 0; i < 3; i++)
            for (var axis = 0; axis < 3; axis++) WriteFloat(output, i == axis ? 1 : 0);
        WriteWord(output, 1);
        WriteShort(output, 1);
        output.Write(new byte[8]);
        if (version > 0) output.Write(new byte[8]);
        WriteShort(output, 0);
        WriteShort(output, 3);
        for (var i = 0; i < 3; i++)
        {
            WriteWord(output, i);
            WriteFloat(output, i / 2f);
            WriteFloat(output, i / 4f);
            if (version > 1) WriteWord(output, 2 - i);
        }
        WriteFloat(output, 0);
        WriteFloat(output, 0);
        WriteFloat(output, 1);
        WriteShort(output, loadMaterial ? 1 : 0);
        if (loadMaterial)
        {
            WriteShort(output, filled ? 1 : 0);
            if (filled)
            {
                output.Write("3DMa"u8);
                WriteWord(output, 73);
            }
        }
        WriteWord(output, 1);
        output.Write(new byte[16]);
        WriteWord(output, 3);
        for (var i = 0; i < 3; i++)
        {
            WriteFloat(output, 0);
            WriteFloat(output, 0);
            WriteFloat(output, 1);
        }
        return output.ToArray();
    }

    /// <summary>Encodes a four-byte big-endian fixture field.</summary>
    /// <param name="output">The fixture destination.</param>
    /// <param name="value">The signed field bits.</param>
    private static void WriteWord(Stream output, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        output.Write(bytes);
    }

    /// <summary>Encodes a two-byte big-endian fixture field.</summary>
    /// <param name="output">The fixture destination.</param>
    /// <param name="value">The field value within the signed short range.</param>
    private static void WriteShort(Stream output, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, (short)value);
        output.Write(bytes);
    }

    /// <summary>Encodes an IEEE single-precision field without numeric conversion of its bits.</summary>
    /// <param name="output">The fixture destination.</param>
    /// <param name="value">The floating-point value.</param>
    private static void WriteFloat(Stream output, float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleBigEndian(bytes, value);
        output.Write(bytes);
    }

    /// <summary>Observes bounded reads while exposing a prefix, partial reads and optional synthetic trailing extent.</summary>
    private sealed class ShapeReadStream : MemoryStream
    {
        public const int Origin = 11;
        private readonly int _maximumRead;
        private readonly long _declaredLength;
        private readonly int _cancelAfterReads;
        private readonly CancellationTokenSource? _cancellation;
        private int _reads;

        /// <summary>Builds a prefixed borrowed payload and positions it at the shape origin.</summary>
        /// <param name="payload">The exact shape bytes.</param>
        /// <param name="maximumRead">Maximum bytes returned by an individual read.</param>
        /// <param name="declaredLength">Optional large extent used to expose accidental trailing-payload reads.</param>
        /// <param name="cancelAfterReads">The completed read count that triggers cancellation.</param>
        /// <param name="cancellation">The caller-owned cancellation source.</param>
        public ShapeReadStream(byte[] payload, int maximumRead = 16, long declaredLength = 0,
            int cancelAfterReads = 0, CancellationTokenSource? cancellation = null)
        {
            _maximumRead = maximumRead;
            _cancelAfterReads = cancelAfterReads;
            _cancellation = cancellation;
            Write(new byte[Origin]);
            Write(payload);
            _declaredLength = Math.Max(base.Length, declaredLength);
            Position = Origin;
        }

        public int MaximumRequestedRead { get; private set; }
        public long BytesRead { get; private set; }
        public long FurthestRead { get; private set; }
        public override long Length => _declaredLength;

        /// <summary>Returns a partial read while recording how much source data the parser actually requests.</summary>
        /// <param name="buffer">The decoder's bounded target buffer.</param>
        /// <returns>The bytes read, capped at the configured partial-read size.</returns>
        public override int Read(Span<byte> buffer)
        {
            MaximumRequestedRead = Math.Max(MaximumRequestedRead, buffer.Length);
            if (buffer.Length > 16) throw new InvalidOperationException("A shape read exceeded the fixed field buffer.");
            var count = base.Read(buffer[..Math.Min(buffer.Length, _maximumRead)]);
            BytesRead += count;
            FurthestRead = Math.Max(FurthestRead, Position);
            if (++_reads == _cancelAfterReads) _cancellation?.Cancel();
            return count;
        }
    }
}

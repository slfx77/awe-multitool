// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Omt;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks exact revision-two shape fields, strict malformed-input handling and borrowed-stream ownership.</summary>
public sealed class OmShapeSourceTests
{
    /// <summary>Previously skipped sphere, clipping, sorting and link fields survive without replacing original geometry.</summary>
    [Fact]
    public void SourceRetainsOriginalMetadataAndIndexedOrder()
    {
        var bytes = Shape();
        var shape = OmShapeFile.ParseSource(bytes, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(bytes.Length, shape.BytesConsumed);
        Assert.Equal(new Vector4(10, 20, 30, 40), shape.VisualSphere);
        var source = Assert.IsType<OmShapeSourceMetadata>(shape.Source);
        Assert.Equal(new Vector4(50, 60, 70, 80), source.GlobalBoundingSphere);
        Assert.Equal(123.5f, source.CustomFarZClip);
        Assert.Equal((ushort)0x8002, source.CustomFarZClipFlag);
        Assert.Equal([new Vector4(1, 2, 3, 4), new Vector4(9, 8, 7, 6)], source.BoundingSpheres);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0), Vector3.UnitY], shape.Vertices);
        var polygon = Assert.Single(shape.Polygons);
        Assert.Equal([3, 1, 2, 0], polygon.Vertices.Select(corner => corner.VertexIndex));
        Assert.Equal([0, 1, 2, 3], polygon.Vertices.Select(corner => corner.NormalIndex));
        Assert.Equal([0f, -.25f, -.5f, -.75f], polygon.Vertices.Select(corner => corner.V));
        Assert.True(polygon.TwoSided);
        Assert.Equal(-1234, polygon.MaterialChunkId);
        var fields = Assert.IsType<OmPolygonSourceMetadata>(polygon.Source);
        Assert.Equal((ushort)0x8001, fields.TwoSidedFlag);
        Assert.Equal((ushort)0xFFFE, fields.SelectedFlag);
        Assert.Equal((short)-7, fields.PriorityKey);
        Assert.Equal(0xFEDCBA98u, fields.UserId);
        Assert.Equal(.25f, fields.CorrectSorting);
        Assert.Equal(-.75f, fields.BackCorrectSorting);
        Assert.Equal((short)-2, fields.SortReferencePoint);
        Assert.Equal((ushort)0xFFFD, fields.LoadMaterialFlag);
        Assert.Equal((ushort)0x1234, fields.MaterialLink!.FilledFlag);
        Assert.Equal(0x51782100u, fields.MaterialLink.ChunkTypeCode);
        Assert.Equal("Qx!\0", fields.MaterialLink.ChunkType);
        Assert.Equal(-1234, fields.MaterialLink.ChunkId);
    }

    /// <summary>Invalid authored normals remain bit-exact and explicitly counted instead of becoming fabricated unit normals.</summary>
    [Fact]
    public void SourcePreservesNonfiniteZeroAndNonunitNormals()
    {
        var bytes = Shape();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(188), unchecked((int)0xFFC12345));
        var shape = OmShapeFile.ParseSource(bytes, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0x7FC12345, BitConverter.SingleToInt32Bits(shape.Normals[2].X));
        Assert.Equal(unchecked((int)0xFFC12345), BitConverter.SingleToInt32Bits(shape.Polygons[0].Normal.X));
        Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(shape.Normals[3].X));
        Assert.Equal(new Vector3(0, 0, 2), shape.Normals[0]);
        Assert.Equal(Vector3.Zero, shape.Normals[1]);
        var summary = shape.Source!.NormalSummary;
        Assert.True(summary.RequiresInterpretation);
        Assert.Equal(1, summary.NonFiniteNormals);
        Assert.Equal(1, summary.ZeroNormals);
        Assert.Equal(1, summary.NonFinitePolygonNormals);
        Assert.Equal(0, summary.ZeroPolygonNormals);
    }

    /// <summary>Strict metadata does not change default parser geometry, booleans, extent or link identity.</summary>
    [Fact]
    public void DefaultParserBehaviorRemainsSeparateFromSourceRetention()
    {
        var bytes = Shape();
        var legacy = OmShapeFile.Parse(bytes);
        var strict = OmShapeFile.ParseSource(bytes, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(legacy.Source);
        Assert.Null(legacy.Polygons[0].Source);
        Assert.Equal(legacy.Vertices, strict.Vertices);
        Assert.Equal(legacy.Polygons[0].Vertices, strict.Polygons[0].Vertices);
        Assert.Equal(legacy.Polygons[0].TwoSided, strict.Polygons[0].TwoSided);
        Assert.Equal(legacy.Polygons[0].MaterialChunkId, strict.Polygons[0].MaterialChunkId);
        Assert.Equal(legacy.BytesConsumed, strict.BytesConsumed);
        var extended = bytes.Concat(new byte[] { 1, 2, 3 }).ToArray();
        Assert.Equal(bytes.Length, OmShapeFile.Parse(extended).BytesConsumed);
        Assert.Throws<InvalidDataException>(() => OmShapeFile.ParseSource(extended,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>The strict revision gate runs before interpreting incompatible layouts.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    public void SourceRejectsOtherRevisions(int revision)
    {
        var bytes = Shape();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), revision);
        Assert.Throws<NotSupportedException>(() => OmShapeFile.ParseSource(bytes,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Negative revisions cannot enter the legacy layout through the strict source path.</summary>
    [Fact]
    public void SourceRejectsNegativeRevision()
    {
        var bytes = Shape();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), -1);
        Assert.Throws<InvalidDataException>(() => OmShapeFile.ParseSource(bytes,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Every shortened fixture fails explicitly rather than skipping missing metadata or returning partial geometry.</summary>
    [Fact]
    public void SourceRejectsEveryTruncatedExtent()
    {
        var bytes = Shape();
        for (var length = 0; length < bytes.Length; length++)
        {
            var truncated = bytes.AsSpan(0, length).ToArray();
            Assert.Throws<InvalidDataException>(() => OmShapeFile.ParseSource(truncated,
                cancellationToken: TestContext.Current.CancellationToken));
        }
    }

    /// <summary>Point/normal references and counted arrays cannot exceed their original bounded domains.</summary>
    [Theory]
    [InlineData(46, int.MaxValue)]
    [InlineData(98, int.MaxValue)]
    [InlineData(212, int.MaxValue)]
    [InlineData(248, int.MaxValue)]
    [InlineData(124, -1)]
    [InlineData(124, 4)]
    [InlineData(136, -1)]
    [InlineData(136, 4)]
    public void SourceRejectsInvalidCountsAndIndices(int offset, int value)
    {
        var bytes = Shape();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), value);
        var exception = Record.Exception(() => OmShapeFile.ParseSource(bytes,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(exception is InvalidDataException or NotSupportedException, exception?.ToString());
    }

    /// <summary>Nonfinite point, UV, sphere or clipping geometry fails instead of being transformed or replaced.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(24)]
    [InlineData(40)]
    [InlineData(50)]
    [InlineData(128)]
    [InlineData(216)]
    public void SourceRejectsNonfiniteGeometry(int offset)
    {
        var bytes = Shape();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), 0x7FC12345);
        Assert.Throws<InvalidDataException>(() => OmShapeFile.ParseSource(bytes,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Small underlying reads preserve stream ownership, position and field-size bounds.</summary>
    [Fact]
    public void SourceStreamReadsAreBoundedAndPositionIsRestored()
    {
        using var stream = new ShapeStream(Shape());
        var shape = OmShapeFile.ParseSource(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ShapeStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.MaximumRequestedRead, 1, 16);
        Assert.Equal(300, shape.BytesConsumed);
        Assert.Equal(0x51782100u, shape.Polygons[0].Source!.MaterialLink!.ChunkTypeCode);
    }

    /// <summary>Mid-read cancellation restores the borrowed stream position without disposing it or changing the token.</summary>
    [Fact]
    public void SourceCancellationRestoresBorrowedStream()
    {
        using var cancellation = new CancellationTokenSource();
        using var stream = new ShapeStream(Shape(), cancellation);
        var exception = Assert.Throws<OperationCanceledException>(() => OmShapeFile.ParseSource(stream,
            cancellationToken: cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(ShapeStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Encodes one 300-byte source fixture with every revision-two shape and polygon field present.</summary>
    private static byte[] Shape()
    {
        using var stream = new MemoryStream();
        stream.Write("3DSP"u8);
        Word(stream, 2);
        foreach (var value in new[] { 10f, 20, 30, 40, 50, 60, 70, 80, 123.5f }) Float(stream, value);
        Short(stream, 0x8002);
        Word(stream, 4);
        foreach (var point in new[] { Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0), Vector3.UnitY }) Vector(stream, point);
        Word(stream, 1);
        Short(stream, 0x8001); Short(stream, 0xFFFE); Short(stream, unchecked((ushort)-7));
        Word(stream, unchecked((int)0xFEDCBA98));
        Float(stream, .25f); Float(stream, -.75f); Short(stream, unchecked((ushort)-2)); Short(stream, 4);
        int[] indices = [3, 1, 2, 0];
        for (var index = 0; index < 4; index++)
        {
            Word(stream, indices[index]); Float(stream, index * .125f); Float(stream, index * -.25f); Word(stream, index);
        }
        Vector(stream, new Vector3(-0f, 0, 5));
        Short(stream, 0xFFFD); Short(stream, 0x1234); Word(stream, 0x51782100); Word(stream, -1234);
        Word(stream, 2);
        foreach (var value in new[] { 1f, 2, 3, 4, 9, 8, 7, 6 }) Float(stream, value);
        Word(stream, 4);
        Vector(stream, new(0, 0, 2)); Vector(stream, Vector3.Zero);
        Vector(stream, new(BitConverter.Int32BitsToSingle(0x7FC12345), 0, 0));
        Vector(stream, new(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)), 3, 0));
        return stream.ToArray();
    }

    /// <summary>Writes original int32 bits in the source's byte order.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes an original 16-bit flag or signed field without interpreting its bit pattern.</summary>
    private static void Short(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes float bits without canonicalizing NaN or signed zero.</summary>
    private static void Float(Stream stream, float value) => Word(stream, BitConverter.SingleToInt32Bits(value));

    /// <summary>Writes original vector components in XYZ order.</summary>
    private static void Vector(Stream stream, Vector3 value)
    {
        Float(stream, value.X); Float(stream, value.Y); Float(stream, value.Z);
    }

    /// <summary>A bounded partial-read source with an independently owned prefix and optional cancellation trigger.</summary>
    private sealed class ShapeStream : MemoryStream
    {
        public const int Origin = 7;
        private readonly CancellationTokenSource? _cancellation;
        private int _reads;
        public int MaximumRequestedRead { get; private set; }

        /// <summary>Positions the borrowed shape after a prefix without changing the parser's relative extent.</summary>
        public ShapeStream(byte[] bytes, CancellationTokenSource? cancellation = null)
        {
            Write(new byte[Origin]); Write(bytes); Position = Origin;
            _cancellation = cancellation;
        }

        /// <summary>Returns at most three bytes and optionally cancels after a real field read.</summary>
        public override int Read(Span<byte> buffer)
        {
            MaximumRequestedRead = Math.Max(MaximumRequestedRead, buffer.Length);
            var read = base.Read(buffer[..Math.Min(3, buffer.Length)]);
            if (++_reads == 8) _cancellation?.Cancel();
            return read;
        }
    }
}

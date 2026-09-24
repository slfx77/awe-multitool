// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Omt;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks exact authored material fields separately from the compatible preview interpretation.</summary>
public sealed class OmMaterialSourceTests
{
    /// <summary>Raw colors, noncanonical flags, opaque link bytes and every trailer byte survive a textured material read.</summary>
    [Fact]
    public void SourceRetainsOriginalFieldsAndCompleteOwnedTrailer()
    {
        var payload = Material(2, 0x7FC12345u, contain: 1, filled: 0x8003, extendedTrailer: true);
        var legacy = OmMaterialFile.Parse(payload, "original");
        var parsed = OmMaterialFile.ParseSource(payload, "original", TestContext.Current.CancellationToken);
        var source = Assert.IsType<OmMaterialSource>(parsed.Source);

        Assert.Null(legacy.Source);
        Assert.Equal(legacy.Alpha, parsed.Alpha);
        Assert.Equal(legacy.Diffuse, parsed.Diffuse);
        Assert.Equal(legacy.Emission, parsed.Emission);
        Assert.Equal(legacy.Specular, parsed.Specular);
        Assert.Equal(legacy.Ambient, parsed.Ambient);
        Assert.Equal(legacy.Gouraud, parsed.Gouraud);
        Assert.Equal(legacy.TextureChunkId, parsed.TextureChunkId);
        Assert.Equal(legacy.BytesConsumed, parsed.BytesConsumed);
        Assert.Equal(0x7FC12345u, source.InverseAlphaBits);
        Assert.True(float.IsNaN(source.InverseAlpha));
        Assert.Equal((ushort)0x8001, source.NoFogFlag);
        Assert.Equal(new OmMaterialRgb16(1, 257, 65535), source.Emission);
        Assert.Equal(new OmMaterialRgb16(32767, 32768, 0), source.Diffuse);
        Assert.Equal(new OmMaterialRgb16(7, 8, 9), source.Specular);
        Assert.Equal(new OmMaterialRgb16(10, 11, 12), source.Ambient);
        Assert.Equal((ushort)0xFF01, source.GouraudFlag);
        Assert.Equal((ushort)0x8002, source.ShadedFlag);
        Assert.Equal((ushort)1, source.ContainFlag);
        var link = Assert.IsType<OmStreamLinkSource>(source.TextureLink);
        Assert.Equal((ushort)0x8003, link.FilledFlag);
        Assert.Equal(0xFF004122u, link.ChunkTypeCode);
        Assert.Equal(unchecked((int)0x81234567u), link.ChunkId);
        Assert.Equal(50, source.FieldsBytesConsumed);
        Assert.Equal(55, source.PayloadLength);
        Assert.Equal(52, parsed.BytesConsumed);
        Assert.Equal<byte>([0, 3, 0x9A, 0, 0x7F], source.Trailer.ToArray());
        Array.Fill(payload, (byte)0);
        Assert.Equal<byte>([0, 3, 0x9A, 0, 0x7F], source.Trailer.ToArray());
        Assert.Equal(new Vector3(32767 / 65535f, 32768 / 65535f, 0), parsed.Diffuse);
    }

    /// <summary>Each supported material type preserves absent fields and an unknown texture selector without fabricating a link.</summary>
    /// <param name="type">The authored flat, lit or optionally textured material type.</param>
    [Theory]
    [InlineData((short)0)]
    [InlineData((short)1)]
    [InlineData((short)2)]
    public void SourceKeepsLayoutPresenceAndUnknownSelector(short type)
    {
        var payload = Material(type, 0x3E800000u, contain: 0xFFFF);
        var material = OmMaterialFile.ParseSource(payload, cancellationToken: TestContext.Current.CancellationToken);
        var source = Assert.IsType<OmMaterialSource>(material.Source);

        Assert.Equal(1, material.Version);
        Assert.Equal(type, material.MaterialType);
        Assert.Equal(0.75f, material.Alpha);
        Assert.Equal(payload.Length, source.PayloadLength);
        Assert.Equal(payload.Length, material.BytesConsumed);
        Assert.Equal<byte>([0, 3], source.Trailer.ToArray());
        Assert.Null(source.TextureLink);
        Assert.Equal(-1, material.TextureChunkId);
        Assert.Equal(type == 0, source.Emission is null);
        Assert.Equal(type == 0, source.Specular is null);
        Assert.Equal(type == 0, source.Ambient is null);
        Assert.Equal(type == 0, source.GouraudFlag is null);
        Assert.Equal(type != 2, source.ShadedFlag is null);
        if (type == 2) Assert.Equal((ushort)0xFFFF, source.ContainFlag);
        else Assert.Null(source.ContainFlag);
    }

    /// <summary>A declared but unfilled link stays distinct from an absent texture selector.</summary>
    [Fact]
    public void UnfilledTextureLinkPreservesItsFlagAndAbsentTarget()
    {
        var parsed = OmMaterialFile.ParseSource(Material(2, 0, contain: 1, filled: 0),
            cancellationToken: TestContext.Current.CancellationToken);
        var source = Assert.IsType<OmMaterialSource>(parsed.Source);
        var link = Assert.IsType<OmStreamLinkSource>(source.TextureLink);

        Assert.Equal((ushort)1, source.ContainFlag);
        Assert.Equal((ushort)0, link.FilledFlag);
        Assert.Null(link.ChunkTypeCode);
        Assert.Null(link.ChunkId);
        Assert.Equal(-1, parsed.TextureChunkId);
        Assert.Equal(42, source.FieldsBytesConsumed);
        Assert.Equal(44, source.PayloadLength);
    }

    /// <summary>Source alpha retains the original word even when the existing preview clamps or substitutes its opacity.</summary>
    /// <param name="bits">The authored float word, including nonfinite and signed-zero cases.</param>
    /// <param name="opacity">The unchanged legacy preview opacity.</param>
    [Theory]
    [InlineData(0x7FC12345u, 1f)]
    [InlineData(0x7F800000u, 1f)]
    [InlineData(0x80000000u, 1f)]
    [InlineData(0x40000000u, 0f)]
    [InlineData(0xBF800000u, 1f)]
    public void InverseAlphaBitsAreNotClampedOrSubstituted(uint bits, float opacity)
    {
        var material = OmMaterialFile.ParseSource(Material(0, bits),
            cancellationToken: TestContext.Current.CancellationToken);
        var source = Assert.IsType<OmMaterialSource>(material.Source);

        Assert.Equal(bits, source.InverseAlphaBits);
        Assert.Equal(bits, unchecked((uint)BitConverter.SingleToInt32Bits(source.InverseAlpha)));
        Assert.Equal(opacity, material.Alpha);
    }

    /// <summary>Strict parsing rejects every truncated field/trailer extent and unsupported layouts while legacy callers keep their permissive defaults.</summary>
    [Fact]
    public void StrictBoundsAndLayoutsDoNotChangeLegacyParsing()
    {
        var complete = Material(2, 0, contain: 1, filled: 1);
        for (var length = 0; length < complete.Length; length++)
        {
            var truncated = complete.AsMemory(0, length);
            Assert.Throws<InvalidDataException>(() => OmMaterialFile.ParseSource(truncated.Span,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        Assert.Equal(52, OmMaterialFile.Parse(complete.AsSpan(0, 50)).BytesConsumed);

        byte[] unknownType = [0, 1, 0, 3];
        Assert.Throws<NotSupportedException>(() => OmMaterialFile.ParseSource(unknownType,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(3, OmMaterialFile.Parse(unknownType).MaterialType);
        Assert.Equal(6, OmMaterialFile.Parse(unknownType).BytesConsumed);
        var unknownRevision = Material(0, 0);
        BinaryPrimitives.WriteInt16BigEndian(unknownRevision, 0);
        Assert.Throws<NotSupportedException>(() => OmMaterialFile.ParseSource(unknownRevision,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, OmMaterialFile.Parse(unknownRevision).Version);

        var oversized = new byte[OmMaterialFile.MaximumSourcePayloadBytes + 1];
        Assert.Throws<InvalidDataException>(() => OmMaterialFile.ParseSource(oversized,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Borrowed streams remain open at their incoming offset after success, malformed data and cancellation.</summary>
    [Fact]
    public void BorrowedStreamPositionAndOwnershipSurviveAllOutcomes()
    {
        var payload = Material(2, 0, contain: 1, filled: 1, extendedTrailer: true);
        var prefixed = new byte[payload.Length + 3];
        payload.CopyTo(prefixed, 3);
        using var stream = new MemoryStream(prefixed, writable: false) { Position = 3 };

        var parsed = OmMaterialFile.ParseSource(stream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, stream.Position);
        Assert.True(stream.CanRead);
        Assert.Equal(payload.Length, Assert.IsType<OmMaterialSource>(parsed.Source).PayloadLength);
        using var malformed = new MemoryStream(prefixed[..(3 + 51)], writable: false) { Position = 3 };
        Assert.Throws<InvalidDataException>(() => OmMaterialFile.ParseSource(malformed,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(3, malformed.Position);
        Assert.True(malformed.CanRead);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Equal(canceled.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            OmMaterialFile.ParseSource(stream, cancellationToken: canceled.Token)).CancellationToken);
        Assert.Equal(canceled.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            OmMaterialFile.ParseSource(payload, cancellationToken: canceled.Token)).CancellationToken);
        Assert.Equal(3, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Builds a small big-endian material with independently chosen raw values at documented layout offsets.</summary>
    /// <param name="type">A supported authored material type.</param>
    /// <param name="alphaBits">The exact inverse-alpha float word.</param>
    /// <param name="contain">The raw texture selector for type two.</param>
    /// <param name="filled">The raw stream-link flag when the selector requests a link.</param>
    /// <param name="extendedTrailer">Whether to append bytes after the observed two-byte trailer word.</param>
    /// <returns>The complete fixture payload, with no parser or exporter used to manufacture expected values.</returns>
    private static byte[] Material(short type, uint alphaBits, ushort contain = 0, ushort filled = 0,
        bool extendedTrailer = false)
    {
        var fields = type switch { 0 => 16, 1 => 36, _ => 40 };
        if (type is not (0 or 1) && contain == 1)
            fields += filled == 0 ? 2 : 10;
        var bytes = new byte[fields + 2 + (extendedTrailer ? 3 : 0)];
        BinaryPrimitives.WriteInt16BigEndian(bytes, 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(2), type);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), alphaBits);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(8), 0x8001);
        var offset = 10;
        if (type != 0) WriteRgb(bytes, ref offset, 1, 257, 65535);
        WriteRgb(bytes, ref offset, 32767, 32768, 0);
        if (type != 0)
        {
            WriteRgb(bytes, ref offset, 7, 8, 9);
            WriteRgb(bytes, ref offset, 10, 11, 12);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(34), 0xFF01);
        }
        if (type == 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(36), 0x8002);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(38), contain);
            if (contain == 1)
            {
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(40), filled);
                if (filled != 0)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(42), 0xFF004122u);
                    BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(46), 0x81234567u);
                }
            }
        }
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(fields), 3);
        if (extendedTrailer) { bytes[fields + 2] = 0x9A; bytes[fields + 4] = 0x7F; }
        return bytes;
    }

    /// <summary>Writes one independently specified unsigned RGB triple into a fixture.</summary>
    /// <param name="bytes">The already-sized fixture payload.</param>
    /// <param name="offset">The first channel offset, advanced by six bytes.</param>
    /// <param name="red">The raw red channel.</param>
    /// <param name="green">The raw green channel.</param>
    /// <param name="blue">The raw blue channel.</param>
    private static void WriteRgb(byte[] bytes, ref int offset, ushort red, ushort green, ushort blue)
    {
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), red);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset + 2), green);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset + 4), blue);
        offset += 6;
    }
}

using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks independent scanline pixel oracles and storage proportional to one output plus one packed row.</summary>
public sealed class OmCvRowDecodeTests
{
    /// <summary>Rows retain bit/nibble order, color-key equality and padding independently of neighboring rows.</summary>
    /// <param name="depth">The authored pixel depth.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void AllDepthsKeepIndependentRowsAndExactPixels(int depth)
    {
        var (width, rows, key, expected) = PixelCase(depth);
        var payload = LiteralCanvas(width, depth, rows, key);
        var container = new byte[payload.Length + 19];
        payload.CopyTo(container, 7);
        container.AsSpan(7 + payload.Length).Fill(0xfe);
        using var stream = new MemoryStream(container) { Position = 7 };

        var actual = OmCvDecoder.Decode(stream, "row oracle", out var consumed, TestContext.Current.CancellationToken);

        Assert.Equal(width, actual.Width);
        Assert.Equal(2, actual.Height);
        Assert.Equal(depth, actual.Depth);
        Assert.Equal(expected, actual.Rgba);
        Assert.Equal(payload.Length, consumed);
        Assert.Equal(7, stream.Position);
        Assert.True(stream.CanRead);
        Assert.Equal(expected, OmCvDecoder.Decode(payload, "span oracle").Rgba);
    }

    /// <summary>A tall compressed image allocates its final pixels and a small row allowance, rather than another full raw image.</summary>
    [Fact]
    public void TallImageDoesNotAllocateSecondFullSurface()
    {
        const int width = 2048;
        const int height = 1024;
        var payload = SolidCanvas(width, height);
        _ = OmCvDecoder.Decode(SolidCanvas(128, 2), "warmup");
        var before = GC.GetAllocatedBytesForCurrentThread();

        var actual = OmCvDecoder.Decode(payload, "bounded allocation", out var consumed);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(width * height * 4, actual.Rgba.Length);
        Assert.InRange(allocated, actual.Rgba.Length, actual.Rgba.Length + 1024L * 1024);
        Assert.Equal(payload.Length, consumed);
        Assert.Equal(new byte[] { 0x22, 0x33, 0x44, 0xff }, actual.Rgba[..4]);
        Assert.Equal(actual.Rgba[..4], actual.Rgba[^4..]);
    }

    /// <summary>A malformed second row cannot publish the partially converted first row and still restores the borrowed cursor.</summary>
    [Fact]
    public void LateRowFailureRestoresBorrowedOrigin()
    {
        byte[][] rows = [[0, 0x11, 0x22, 0x33], [0, 0x44, 0x55, 0x66]];
        var payload = LiteralCanvas(1, 32, rows, 0x00112233);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(34 + 2 + 1 + rows[0].Length), 0);
        var container = new byte[payload.Length + 5];
        payload.CopyTo(container, 5);
        using var stream = new MemoryStream(container) { Position = 5 };

        Assert.Throws<InvalidDataException>(() =>
            OmCvDecoder.Decode(stream, "late row", out _, TestContext.Current.CancellationToken));

        Assert.Equal(5, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Provides stored rows and explicit expected RGBA bytes without invoking either decoder path as an oracle.</summary>
    /// <param name="depth">One supported source depth.</param>
    /// <returns>The width, two padded raw rows, transparent source value and their complete expected output.</returns>
    private static (int Width, byte[][] Rows, uint Key, byte[] Expected) PixelCase(int depth) => depth switch
    {
        1 => (9, [[0xa5, 0x80, 0xee], [0x5a, 0, 0xdd]], 0,
            GreyPixels([1, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 0, 1, 1, 0, 1, 0, 0])),
        4 => (3, [[0x21, 0xf3, 0xee], [0x65, 0xf7, 0xdd]], 0,
            GreyPixels([1, 2, 3, 5, 6, 7])),
        8 => (3, [[0, 1, 255, 0xee], [42, 7, 0, 0xdd]], 0,
            GreyPixels([0, 1, 255, 42, 7, 0])),
        16 => (3, [[0x7c, 0, 3, 0xe0, 0, 0x1f, 0xbe, 0xef], [0, 0x1f, 3, 0xe0, 0x7c, 0, 0xde, 0xad]], 0x7c00,
            [248, 0, 0, 0, 0, 248, 0, 255, 0, 0, 248, 255, 0, 0, 248, 255, 0, 248, 0, 255, 248, 0, 0, 0]),
        32 => (3,
            [[0, 0x11, 0x22, 0x33, 0, 0x44, 0x55, 0x66, 0xaa, 0xbb, 0xcc, 0xdd, 0xca, 0xfe, 0xba, 0xbe],
             [0xff, 0x11, 0x22, 0x33, 0, 0x44, 0x55, 0x66, 0xaa, 0xbb, 0xcc, 0xdd, 0xde, 0xad, 0xbe, 0xef]], 0x00112233,
            [0x11, 0x22, 0x33, 0, 0x44, 0x55, 0x66, 255, 0xbb, 0xcc, 0xdd, 255,
             0x11, 0x22, 0x33, 255, 0x44, 0x55, 0x66, 255, 0xbb, 0xcc, 0xdd, 255]),
        _ => throw new ArgumentOutOfRangeException(nameof(depth))
    };

    /// <summary>Expands known grayscale palette-fallback values and their independently specified zero color key.</summary>
    /// <param name="values">One explicit source value per expected pixel.</param>
    /// <returns>The complete expected image, including transparent zero values.</returns>
    private static byte[] GreyPixels(byte[] values) =>
        values.SelectMany(static value => new byte[] { value, value, value, value == 0 ? (byte)0 : (byte)255 }).ToArray();

    /// <summary>Writes two or more short literal rows with version-one color-key storage and unrelated padding bytes.</summary>
    /// <param name="width">Visible pixel count, excluding padding.</param>
    /// <param name="depth">Stored pixel depth.</param>
    /// <param name="rows">Equal-size stored rows with at most 128 literal bytes each.</param>
    /// <param name="key">The complete source color-key value.</param>
    /// <returns>A self-contained encoded canvas with no palette.</returns>
    private static byte[] LiteralCanvas(int width, int depth, byte[][] rows, uint key)
    {
        var stride = rows[0].Length;
        var payload = Header(width, rows.Length, depth, stride, 0, (stride + 3) * rows.Length, key);
        var offset = 34;
        foreach (var row in rows)
        {
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(offset), checked((short)(stride + 1)));
            payload[offset + 2] = checked((byte)(stride - 1));
            row.CopyTo(payload, offset + 3);
            offset += stride + 3;
        }
        return payload;
    }

    /// <summary>Writes a compact four-byte-unit RLE image whose encoded allocation is independent of the decoded measurement.</summary>
    /// <param name="width">Width divisible by 128 pixels.</param>
    /// <param name="height">Positive source height.</param>
    /// <returns>Complete original bytes using repeated 128-pixel runs of 0x00223344.</returns>
    private static byte[] SolidCanvas(int width, int height)
    {
        var packedRow = width / 128 * 8;
        var payload = Header(width, height, 32, width * 4, 2, (packedRow + 2) * height, 0);
        var offset = 34;
        for (var row = 0; row < height; row++)
        {
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(offset), checked((short)packedRow));
            offset += 2;
            for (var x = 0; x < width; x += 128, offset += 8)
            {
                BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(offset), -127);
                BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(offset + 4), 0x00223344);
            }
        }
        return payload;
    }

    /// <summary>Writes the documented big-endian canvas header, leaving its exact-sized pixel body for the fixture writer.</summary>
    /// <param name="width">Visible pixels per row.</param><param name="height">Number of rows.</param>
    /// <param name="depth">Authored bit depth.</param><param name="stride">Bytes per unpacked row.</param>
    /// <param name="compression">PackBits unit selector.</param><param name="bodySize">Exact encoded pixel-body extent.</param>
    /// <param name="key">Version-one color-key word.</param><returns>The header and allocated body.</returns>
    private static byte[] Header(int width, int height, int depth, int stride, byte compression, int bodySize, uint key)
    {
        var payload = new byte[34 + bodySize];
        "OmCv"u8.CopyTo(payload);
        "OmGW"u8.CopyTo(payload.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), checked((short)width));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), checked((short)height));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(16), checked((short)depth));
        payload[18] = compression;
        payload[19] = 1;
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), checked((short)stride));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(24), key);
        BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(30), bodySize);
        return payload;
    }
}

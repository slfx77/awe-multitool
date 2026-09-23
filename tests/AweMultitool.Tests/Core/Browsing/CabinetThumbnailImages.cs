using System.Buffers.Binary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Authors tiny known-color images independently of the cabinet thumbnail producer.</summary>
internal static class CabinetThumbnailImages
{
    /// <summary>Writes an uncompressed two-by-one, bottom-up Windows bitmap with explicit BGR pixels.</summary>
    /// <param name="red">The red channel of the first pixel; the second is opaque blue.</param>
    /// <returns>A real 24-bit BMP with row padding and no external palette.</returns>
    internal static byte[] Bmp(byte red = 255)
    {
        var bytes = DeclaredBmp(2, 1);
        bytes[54] = 0;
        bytes[55] = 0;
        bytes[56] = red;
        bytes[57] = 255;
        return bytes;
    }

    /// <summary>Writes a BMP header with independently controllable dimensions and only one short payload row.</summary>
    /// <param name="width">The width used to exercise identification before full decoding.</param>
    /// <param name="height">The height used to exercise identification before full decoding.</param>
    /// <returns>Header bytes that must never reach the real decoder for an oversized dimension test.</returns>
    internal static byte[] DeclaredBmp(int width, int height)
    {
        var bytes = new byte[62];
        "BM"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(34), 8);
        return bytes;
    }

    /// <summary>Encodes two explicit straight-alpha pixels to a PNG fixture.</summary>
    /// <returns>An opaque green pixel followed by a half-transparent red pixel.</returns>
    internal static byte[] Png()
    {
        using var image = new Image<Rgba32>(2, 1);
        image[0, 0] = new Rgba32(0, 255, 0, 255);
        image[1, 0] = new Rgba32(255, 0, 0, 128);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>Writes a one-pixel GIF with an independently encoded red frame followed by a blue frame.</summary>
    /// <returns>Two LZW frames with explicit clear, palette-index and end codes and a two-color global palette.</returns>
    internal static byte[] Gif() =>
    [
        71, 73, 70, 56, 57, 97, 1, 0, 1, 0, 128, 0, 0, 255, 0, 0, 0, 0, 255,
        44, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 68, 1, 0,
        44, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 76, 1, 0, 59
    ];

    /// <summary>Writes one uncompressed DDS top mip with native RGB and alpha masks.</summary>
    /// <returns>A one-pixel RGBA surface whose authored channels are 17, 34, 51 and 128.</returns>
    internal static byte[] Dds()
    {
        var bytes = new byte[132];
        "DDS "u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x100F);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 0x41);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(88), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(92), 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(96), 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128), 0x80112233);
        return bytes;
    }
}

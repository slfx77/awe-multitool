using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Images;

/// <summary>What a DirectDraw Surface declares, read without touching its pixels.</summary>
/// <param name="FourCc">
/// The pixel-format four-character code, or <c>""</c> when the format is described by channel masks
/// instead — which is every file in this corpus.
/// </param>
public sealed record DdsInfo(
    int Width, int Height, int Depth, int MipMapCount, string FourCc, bool HasAlpha);

/// <summary>
/// Reader for Microsoft DirectDraw Surface files, in the uncompressed mask-described layouts.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/dds.md</c>.</para>
/// <para>
/// <b>DDS is little-endian</b>, unlike every Open Media Toolkit structure in this tool, so nothing
/// here goes through <see cref="BigEndian"/>.
/// </para>
/// <para>
/// Only the uncompressed cases are implemented, because only those ship. All five files in the
/// corpus are <i>Nighty Nightmare</i>'s coloured spotlights, 256 x 220 with no mipmaps and an empty
/// pixel-format code. Four are 32-bit with masks in B, G, R, A order; one, <c>LightBlak.dds</c>, is
/// 8-bit alpha only. A block-compressed file raises <see cref="NotSupportedException"/> naming its
/// code rather than being guessed at.
/// </para>
/// <para>
/// Channels are extracted through their masks rather than by a per-layout branch, so the two shapes
/// that ship and the 16-bit ones that do not both fall out of the same arithmetic.
/// </para>
/// </remarks>
public static class DdsFile
{
    private const int HeaderSize = 128;
    private const int DeclaredHeaderSize = 124;
    private const int DeclaredPixelFormatSize = 32;

    // DDS_HEADER.dwFlags
    private const uint HeightPresent = 0x2;
    private const uint WidthPresent = 0x4;
    private const uint PitchPresent = 0x8;

    // DDS_PIXELFORMAT.dwFlags
    private const uint AlphaPixels = 0x1;
    private const uint AlphaOnly = 0x2;
    private const uint FourCcPresent = 0x4;
    private const uint Rgb = 0x40;
    private const uint Yuv = 0x200;
    private const uint Luminance = 0x20000;

    // DDS_HEADER.dwCaps2
    private const uint CubeMap = 0x200;
    private const uint Volume = 0x200000;

    /// <summary>
    /// A surface larger than this is taken as a desynchronised read. The largest in the corpus is
    /// 256 x 220.
    /// </summary>
    private const int MaxPlausibleDimension = 65536;

    /// <summary>Whether <paramref name="payload"/> opens with the DDS magic.</summary>
    public static bool IsDds(ReadOnlySpan<byte> payload) =>
        payload.Length >= 4 && LittleEndian.TagEquals(payload, 0, "DDS ");

    /// <summary>Reads the header without decoding any pixels.</summary>
    public static DdsInfo ReadInfo(ReadOnlySpan<byte> payload, string name = "surface")
    {
        var header = ReadHeader(payload, name);
        return new DdsInfo(
            header.Width, header.Height, header.BitsPerPixel, header.MipMapCount,
            header.FourCc, header.AlphaMask != 0);
    }

    /// <summary>Decodes the top mip level to RGBA.</summary>
    /// <exception cref="InvalidDataException">The header is malformed or the pixels are short.</exception>
    /// <exception cref="NotSupportedException">The surface is compressed, a cube map or a volume.</exception>
    public static CanvasImage Parse(ReadOnlySpan<byte> payload, string name = "surface")
    {
        var header = ReadHeader(payload, name);
        var pitch = header.Pitch;
        Require(HeaderSize, pitch * header.Height, payload.Length, name, "surface pixels");

        var rgba = new byte[header.Width * header.Height * 4];
        var bytesPerPixel = header.BitsPerPixel / 8;

        // An alpha-only surface declares coverage and no colour. White is the identity for the
        // modulate a fixed-function pipeline applies, so filling RGB with 0xFF reproduces what the
        // game draws; a grey ramp of the alpha would show the mask's shape in a gallery but bake a
        // colour into the exported PNG that the engine never used.
        var colourless = header.RedMask == 0 && header.GreenMask == 0 && header.BlueMask == 0;

        for (var y = 0; y < header.Height; y++)
        {
            var row = HeaderSize + (y * pitch);
            for (var x = 0; x < header.Width; x++)
            {
                var raw = ReadPixel(payload, row + (x * bytesPerPixel), bytesPerPixel);
                var target = ((y * header.Width) + x) * 4;

                rgba[target] = colourless ? (byte)0xFF : Channel(raw, header.RedMask);
                rgba[target + 1] = colourless ? (byte)0xFF : Channel(raw, header.GreenMask);
                rgba[target + 2] = colourless ? (byte)0xFF : Channel(raw, header.BlueMask);
                rgba[target + 3] = header.AlphaMask == 0 ? (byte)0xFF : Channel(raw, header.AlphaMask);
            }
        }

        return new CanvasImage(header.Width, header.Height, header.BitsPerPixel, rgba);
    }

    /// <summary>Extracts one channel and scales it to eight bits.</summary>
    /// <remarks>
    /// The shift and width come from the mask, so a 32-bit surface whose red sits at bits 16-23 —
    /// which is byte order B, G, R, A on disc — needs no swapping branch, and a 5- or 6-bit channel
    /// from a 16-bit surface scales exactly rather than by a shift that would lose its top values.
    /// </remarks>
    private static byte Channel(uint raw, uint mask)
    {
        if (mask == 0)
        {
            return 0xFF;
        }

        var shift = BitOperations.TrailingZeroCount(mask);
        var width = BitOperations.PopCount(mask);
        var value = (raw & mask) >> shift;
        var maximum = (1u << width) - 1u;
        return (byte)((value * 255u) / maximum);
    }

    private static uint ReadPixel(ReadOnlySpan<byte> payload, int offset, int bytesPerPixel) =>
        bytesPerPixel switch
        {
            1 => payload[offset],
            2 => LittleEndian.U16(payload, offset),
            3 => (uint)(payload[offset] | (payload[offset + 1] << 8) | (payload[offset + 2] << 16)),
            _ => LittleEndian.U32(payload, offset),
        };

    private static DdsHeader ReadHeader(ReadOnlySpan<byte> payload, string name)
    {
        if (!IsDds(payload))
        {
            throw new InvalidDataException(
                $"'{name}': expected a 'DDS ' surface, found " +
                $"'{(payload.Length >= 4 ? LittleEndian.Tag(payload, 0) : "end of file")}'.");
        }

        Require(0, HeaderSize, payload.Length, name, "surface header");

        var declaredSize = LittleEndian.U32(payload, 4);
        if (declaredSize != DeclaredHeaderSize)
        {
            throw new InvalidDataException(
                $"'{name}': header declares {declaredSize} bytes, expected {DeclaredHeaderSize}.");
        }

        var flags = LittleEndian.U32(payload, 8);
        if ((flags & (HeightPresent | WidthPresent)) != (HeightPresent | WidthPresent))
        {
            throw new InvalidDataException($"'{name}': header does not declare both dimensions.");
        }

        var height = (int)LittleEndian.U32(payload, 12);
        var width = (int)LittleEndian.U32(payload, 16);
        if (width is <= 0 or > MaxPlausibleDimension || height is <= 0 or > MaxPlausibleDimension)
        {
            throw new InvalidDataException($"'{name}': implausible dimensions {width}x{height}.");
        }

        if (LittleEndian.U32(payload, 24) > 1)
        {
            throw new NotSupportedException($"'{name}': volume textures are not implemented.");
        }

        var caps2 = LittleEndian.U32(payload, 112);
        if ((caps2 & (CubeMap | Volume)) != 0)
        {
            throw new NotSupportedException(
                $"'{name}': cube maps and volume textures are not implemented.");
        }

        var pixelFormatSize = LittleEndian.U32(payload, 76);
        if (pixelFormatSize != DeclaredPixelFormatSize)
        {
            throw new InvalidDataException(
                $"'{name}': pixel format declares {pixelFormatSize} bytes, expected " +
                $"{DeclaredPixelFormatSize}.");
        }

        var pixelFlags = LittleEndian.U32(payload, 80);
        var fourCc = LittleEndian.Tag(payload, 84);

        if ((pixelFlags & FourCcPresent) != 0)
        {
            throw new NotSupportedException(
                $"'{name}': '{fourCc}' is a block-compressed or extended format, which is not " +
                $"implemented. Every surface in this corpus is uncompressed.");
        }

        if ((pixelFlags & (Yuv | Luminance)) != 0)
        {
            throw new NotSupportedException(
                $"'{name}': YUV and luminance surfaces are not implemented.");
        }

        if ((pixelFlags & (Rgb | AlphaOnly | AlphaPixels)) == 0)
        {
            throw new NotSupportedException(
                $"'{name}': pixel format flags 0x{pixelFlags:X} name no layout this reader knows.");
        }

        var bitsPerPixel = (int)LittleEndian.U32(payload, 88);
        if (bitsPerPixel is not (8 or 16 or 24 or 32))
        {
            throw new NotSupportedException($"'{name}': {bitsPerPixel} bits per pixel is not implemented.");
        }

        // The declared pitch is honoured only when it is at least the row's real width and the
        // surface still fits; several writers leave it stale or zero.
        var minimumPitch = ((width * bitsPerPixel) + 7) / 8;
        var pitch = minimumPitch;
        if ((flags & PitchPresent) != 0)
        {
            var declaredPitch = (int)LittleEndian.U32(payload, 20);
            if (declaredPitch >= minimumPitch &&
                LittleEndian.IsRangeWithin(HeaderSize, (long)declaredPitch * height, payload.Length))
            {
                pitch = declaredPitch;
            }
        }

        return new DdsHeader
        {
            Width = width,
            Height = height,
            BitsPerPixel = bitsPerPixel,
            Pitch = pitch,
            MipMapCount = (int)LittleEndian.U32(payload, 28),
            FourCc = (pixelFlags & FourCcPresent) != 0 ? fourCc : "",
            RedMask = LittleEndian.U32(payload, 92),
            GreenMask = LittleEndian.U32(payload, 96),
            BlueMask = LittleEndian.U32(payload, 100),
            AlphaMask = LittleEndian.U32(payload, 104),
        };
    }

    private static void Require(int offset, long length, int available, string name, string what)
    {
        if (!LittleEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the file is {available} bytes.");
        }
    }

    private sealed class DdsHeader
    {
        public required int Width { get; init; }

        public required int Height { get; init; }

        public required int BitsPerPixel { get; init; }

        public required int Pitch { get; init; }

        public required int MipMapCount { get; init; }

        public required string FourCc { get; init; }

        public required uint RedMask { get; init; }

        public required uint GreenMask { get; init; }

        public required uint BlueMask { get; init; }

        public required uint AlphaMask { get; init; }
    }
}

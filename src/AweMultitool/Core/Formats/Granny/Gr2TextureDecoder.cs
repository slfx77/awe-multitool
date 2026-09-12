using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Decodes the non-proprietary pixel encodings carried by Granny 2 textures.</summary>
internal static class Gr2TextureDecoder
{
    private const int ComponentCount = 4;
    private const int MaximumDimension = 65_536;

    /// <summary>
    ///     Decodes the first image's top mip when a reflected Granny texture uses Raw or S3TC pixels;
    ///     proprietary Granny Bink and user-defined encodings return null.
    /// </summary>
    public static ModelTexture? Decode(Gr2Object texture, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(fallbackName);

        var sourceName = texture["FromFileName"].ReadString();
        var stem = string.IsNullOrWhiteSpace(sourceName)
            ? fallbackName
            : SourceStem(sourceName);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = fallbackName;
        }

        var width = texture["Width"].ReadInt32();
        var height = texture["Height"].ReadInt32();
        var encoding = texture["Encoding"].ReadInt32();
        if (encoding is not (1 or 2))
        {
            return null;
        }

        var images = texture["Images"].ReadObjects();
        if (images.Count == 0 || images[0] is not { } image)
        {
            throw Invalid(stem, "supported texture has no image");
        }

        var mipLevels = image["MIPLevels"].ReadObjects();
        if (mipLevels.Count == 0 || mipLevels[0] is not { } mip)
        {
            throw Invalid(stem, "supported texture has no mip level");
        }

        var pixels = PixelMember(mip).ReadObjects().ReadRaw().Span;
        if (encoding == 2)
        {
            return DecodeS3tc(stem, width, height, texture["SubFormat"].ReadInt32(), pixels);
        }

        var layout = texture["Layout"].ReadObject() ??
                     throw Invalid(stem, "raw texture has no pixel layout");
        Span<int> shifts = stackalloc int[ComponentCount];
        Span<int> bits = stackalloc int[ComponentCount];
        for (var component = 0; component < ComponentCount; component++)
        {
            shifts[component] = layout["ShiftForComponent"].ReadInt32(component);
            bits[component] = layout["BitsForComponent"].ReadInt32(component);
        }

        return DecodeRaw(
            stem,
            width,
            height,
            mip["Stride"].ReadInt32(),
            layout["BytesPerPixel"].ReadInt32(),
            shifts,
            bits,
            pixels);
    }

    /// <summary>Decodes one top-level raw mip using its reflected <c>granny_pixel_layout</c>.</summary>
    public static ModelTexture DecodeRaw(
        string name,
        int width,
        int height,
        int stride,
        int bytesPerPixel,
        ReadOnlySpan<int> shifts,
        ReadOnlySpan<int> bits,
        ReadOnlySpan<byte> pixels)
    {
        ArgumentNullException.ThrowIfNull(name);
        var rgba = AllocateRgba(width, height, name);
        if (bytesPerPixel is <= 0 or > sizeof(ulong))
        {
            throw Invalid(name, $"raw layout has unsupported {bytesPerPixel}-byte pixels");
        }

        if (shifts.Length < ComponentCount || bits.Length < ComponentCount)
        {
            throw new ArgumentException("A Granny pixel layout needs four shifts and four bit widths.");
        }

        var packedBits = checked(bytesPerPixel * 8);
        for (var component = 0; component < ComponentCount; component++)
        {
            if (shifts[component] < 0 || bits[component] < 0 || bits[component] > 32 ||
                shifts[component] > packedBits || bits[component] > packedBits - shifts[component])
            {
                throw Invalid(name,
                    $"raw component {component} occupies invalid bits " +
                    $"{shifts[component]}+{bits[component]} of {packedBits}");
            }
        }

        var minimumStride = checked(width * bytesPerPixel);
        if (stride < minimumStride)
        {
            throw Invalid(name, $"raw stride {stride} is smaller than {minimumStride}");
        }

        var required = checked((long)stride * height);
        if (required != pixels.Length)
        {
            throw Invalid(name, $"raw mip has {pixels.Length} bytes, expected {required}");
        }

        for (var y = 0; y < height; y++)
        {
            var sourceRow = y * stride;
            for (var x = 0; x < width; x++)
            {
                var source = sourceRow + x * bytesPerPixel;
                ulong packed = 0;
                for (var index = 0; index < bytesPerPixel; index++)
                {
                    packed |= (ulong)pixels[source + index] << (index * 8);
                }

                var target = (y * width + x) * ComponentCount;
                for (var component = 0; component < ComponentCount; component++)
                {
                    rgba[target + component] = DecodeComponent(
                        packed, shifts[component], bits[component], component == 3 ? byte.MaxValue : (byte)0);
                }
            }
        }

        return CreateTexture(name, width, height, rgba);
    }

    /// <summary>
    ///     Decodes one top-level S3TC mip. Granny's reflected <c>Stride</c> is the uncompressed pixel
    ///     width for these textures, so compressed row pitch is derived from the 4-by-4 block geometry.
    /// </summary>
    public static ModelTexture DecodeS3tc(
        string name, int width, int height, int subFormat, ReadOnlySpan<byte> pixels)
    {
        ArgumentNullException.ThrowIfNull(name);
        var rgba = AllocateRgba(width, height, name);
        var blockBytes = subFormat switch
        {
            0 or 1 => 8,
            2 or 3 => 16,
            _ => throw new NotSupportedException(
                $"'{name}': Granny S3TC subformat {subFormat} is not implemented.")
        };

        var blocksWide = checked((width + 3) / 4);
        var blocksHigh = checked((height + 3) / 4);
        var required = checked(blocksWide * blocksHigh * blockBytes);
        if (pixels.Length != required)
        {
            throw Invalid(name, $"S3TC mip has {pixels.Length} bytes, expected {required}");
        }

        Span<uint> colours = stackalloc uint[4];
        Span<byte> alpha = stackalloc byte[16];
        var source = 0;
        for (var blockY = 0; blockY < blocksHigh; blockY++)
        {
            for (var blockX = 0; blockX < blocksWide; blockX++, source += blockBytes)
            {
                var block = pixels.Slice(source, blockBytes);
                var colourOffset = subFormat is 2 or 3 ? 8 : 0;
                DecodeColours(block[colourOffset..], subFormat != 1, colours);

                switch (subFormat)
                {
                    case 2:
                        DecodeDxt3Alpha(block, alpha);
                        break;
                    case 3:
                        DecodeDxt5Alpha(block, alpha);
                        break;
                    default:
                        alpha.Fill(byte.MaxValue);
                        break;
                }

                var colourIndices = ReadUInt32(block, colourOffset + 4);
                for (var pixel = 0; pixel < 16; pixel++)
                {
                    var localX = pixel & 3;
                    var localY = pixel >> 2;
                    var x = blockX * 4 + localX;
                    var y = blockY * 4 + localY;
                    if (x >= width || y >= height)
                    {
                        continue;
                    }

                    var colour = colours[(int)((colourIndices >> (pixel * 2)) & 3)];
                    var target = (y * width + x) * ComponentCount;
                    rgba[target] = (byte)colour;
                    rgba[target + 1] = (byte)(colour >> 8);
                    rgba[target + 2] = (byte)(colour >> 16);
                    rgba[target + 3] = subFormat == 1 && colour >> 24 == 0
                        ? (byte)0
                        : alpha[pixel];
                }
            }
        }

        return CreateTexture(name, width, height, rgba);
    }

    private static void DecodeColours(ReadOnlySpan<byte> block, bool forceFourColours, Span<uint> colours)
    {
        var colour0 = ReadUInt16(block, 0);
        var colour1 = ReadUInt16(block, 2);
        colours[0] = ExpandRgb565(colour0) | 0xff000000u;
        colours[1] = ExpandRgb565(colour1) | 0xff000000u;

        if (forceFourColours || colour0 > colour1)
        {
            colours[2] = Interpolate(colours[0], colours[1], 2, 1, 3) | 0xff000000u;
            colours[3] = Interpolate(colours[0], colours[1], 1, 2, 3) | 0xff000000u;
        }
        else
        {
            colours[2] = Interpolate(colours[0], colours[1], 1, 1, 2) | 0xff000000u;
            colours[3] = 0;
        }
    }

    private static void DecodeDxt3Alpha(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        for (var pixel = 0; pixel < 16; pixel++)
        {
            var nibble = (block[pixel >> 1] >> ((pixel & 1) * 4)) & 0x0f;
            alpha[pixel] = (byte)(nibble * 17);
        }
    }

    private static void DecodeDxt5Alpha(ReadOnlySpan<byte> block, Span<byte> alpha)
    {
        Span<byte> palette = stackalloc byte[8];
        palette[0] = block[0];
        palette[1] = block[1];
        if (palette[0] > palette[1])
        {
            for (var index = 1; index <= 6; index++)
            {
                palette[index + 1] = (byte)(((7 - index) * palette[0] + index * palette[1]) / 7);
            }
        }
        else
        {
            for (var index = 1; index <= 4; index++)
            {
                palette[index + 1] = (byte)(((5 - index) * palette[0] + index * palette[1]) / 5);
            }

            palette[6] = 0;
            palette[7] = byte.MaxValue;
        }

        ulong indices = 0;
        for (var index = 0; index < 6; index++)
        {
            indices |= (ulong)block[index + 2] << (index * 8);
        }

        for (var pixel = 0; pixel < 16; pixel++)
        {
            alpha[pixel] = palette[(int)((indices >> (pixel * 3)) & 7)];
        }
    }

    private static uint ExpandRgb565(ushort packed)
    {
        var red = (packed >> 11) & 0x1f;
        var green = (packed >> 5) & 0x3f;
        var blue = packed & 0x1f;
        return (uint)((red << 3) | (red >> 2) |
                      (((green << 2) | (green >> 4)) << 8) |
                      (((blue << 3) | (blue >> 2)) << 16));
    }

    private static uint Interpolate(uint first, uint second, int firstWeight, int secondWeight, int divisor)
    {
        uint result = 0;
        for (var shift = 0; shift < 24; shift += 8)
        {
            var value = (((first >> shift) & 0xff) * (uint)firstWeight +
                         ((second >> shift) & 0xff) * (uint)secondWeight) / (uint)divisor;
            result |= value << shift;
        }

        return result;
    }

    private static byte DecodeComponent(ulong packed, int shift, int bits, byte missing)
    {
        if (bits == 0)
        {
            return missing;
        }

        var maximum = (1UL << bits) - 1;
        var value = (packed >> shift) & maximum;
        return (byte)((value * byte.MaxValue + maximum / 2) / maximum);
    }

    private static byte[] AllocateRgba(int width, int height, string name)
    {
        if (width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension)
        {
            throw Invalid(name, $"texture has implausible dimensions {width}x{height}");
        }

        try
        {
            return new byte[checked(width * height * ComponentCount)];
        }
        catch (OverflowException error)
        {
            throw new InvalidDataException($"'{name}': texture dimensions overflow.", error);
        }
    }

    private static ModelTexture CreateTexture(string name, int width, int height, byte[] rgba)
    {
        var hasTransparency = false;
        var hasSoftAlpha = false;
        for (var index = 3; index < rgba.Length; index += ComponentCount)
        {
            hasTransparency |= rgba[index] < byte.MaxValue;
            hasSoftAlpha |= rgba[index] is > 0 and < byte.MaxValue;
        }

        return new ModelTexture
        {
            Name = name,
            PngBytes = ImageWriter.WritePngToMemory(width, height, rgba),
            Width = width,
            Height = height,
            HasTransparency = hasTransparency,
            HasSoftAlpha = hasSoftAlpha
        };
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset)
    {
        return (ushort)(bytes[offset] | (bytes[offset + 1] << 8));
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset)
    {
        return (uint)(bytes[offset] | (bytes[offset + 1] << 8) |
                      (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
    }

    private static InvalidDataException Invalid(string name, string detail)
    {
        return new InvalidDataException($"'{name}': {detail}.");
    }

    private static string SourceStem(string path)
    {
        // Artist paths were authored on Windows, but corpus tests and extraction also run on Unix,
        // where a backslash is not a native directory separator.
        var separator = path.LastIndexOfAny(['/', '\\']);
        var leaf = separator < 0 ? path : path[(separator + 1)..];
        return Path.GetFileNameWithoutExtension(leaf);
    }

    private static Gr2ObjectMember PixelMember(Gr2Object mip)
    {
        var name = mip.Type.Members.Any(member =>
            string.Equals(member.Name, "Pixels", StringComparison.Ordinal))
            ? "Pixels"
            : "PixelBytes";
        return mip[name];
    }
}
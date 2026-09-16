using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Decodes the non-proprietary pixel encodings carried by Granny 2 textures.</summary>
internal static class Gr2TextureDecoder
{
    private const int ComponentCount = 4;
    private const int MaximumDimension = 65_536;
    internal const long DefaultMaximumDecodedBytes = 256L * 1024 * 1024;

    /// <summary>
    ///     Decodes every authored mip of the first image when a reflected Granny texture uses Raw or S3TC pixels;
    ///     proprietary Granny Bink and user-defined encodings return null.
    /// </summary>
    /// <param name="texture">The reflected texture and its borrowed source payloads.</param>
    /// <param name="fallbackName">Label used when no authored source name exists.</param>
    /// <param name="maximumDecodedBytes">Positive aggregate RGBA byte budget, checked before any level is decoded.</param>
    /// <param name="cancellationToken">Cancellation before admission, during pixel loops and PNG encoding.</param>
    /// <returns>Top-level extraction pixels with immutable lower levels, or null for unsupported encodings.</returns>
    /// <exception cref="InvalidDataException">Dimensions, level count, layout, payload lengths or aggregate budget are invalid.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled preparation.</exception>
    public static ModelTexture? Decode(Gr2Object texture, string fallbackName,
        long maximumDecodedBytes = DefaultMaximumDecodedBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(fallbackName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDecodedBytes);
        cancellationToken.ThrowIfCancellationRequested();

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
        if (mipLevels.Count == 0)
        {
            throw Invalid(stem, "supported texture has no mip level");
        }

        var levelWidth = width;
        var levelHeight = height;
        long decodedBytes = 0;
        for (var level = 0; level < mipLevels.Count; level++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            decodedBytes = checked(decodedBytes + RgbaLength(levelWidth, levelHeight, stem));
            if (decodedBytes > maximumDecodedBytes) throw Invalid(stem, "authored mip chain exceeds the decoded-pixel budget");
            if (levelWidth == 1 && levelHeight == 1 && level + 1 < mipLevels.Count)
                throw Invalid(stem, "authored mip chain continues beyond 1x1");
            levelWidth = Math.Max(levelWidth / 2, 1);
            levelHeight = Math.Max(levelHeight / 2, 1);
        }

        Span<int> shifts = stackalloc int[ComponentCount];
        Span<int> bits = stackalloc int[ComponentCount];
        var bytesPerPixel = 0;
        var subFormat = encoding == 2 ? texture["SubFormat"].ReadInt32() : 0;
        if (encoding == 1)
        {
            var layout = texture["Layout"].ReadObject() ?? throw Invalid(stem, "raw texture has no pixel layout");
            bytesPerPixel = layout["BytesPerPixel"].ReadInt32();
            for (var component = 0; component < ComponentCount; component++)
            {
                shifts[component] = layout["ShiftForComponent"].ReadInt32(component);
                bits[component] = layout["BitsForComponent"].ReadInt32(component);
            }
            ValidateRawLayout(stem, bytesPerPixel, shifts, bits);
        }

        // Validate every borrowed payload before allocating the first decoded image. Level count is now bounded by dimensions.
        var payloads = new ReadOnlyMemory<byte>[mipLevels.Count];
        var strides = new int[mipLevels.Count];
        levelWidth = width;
        levelHeight = height;
        for (var level = 0; level < mipLevels.Count; level++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mip = mipLevels[level] ?? throw Invalid(stem, $"missing authored mip {level}");
            payloads[level] = PixelMember(mip).ReadObjects().ReadRaw();
            if (encoding == 1)
            {
                strides[level] = mip["Stride"].ReadInt32();
                ValidateRawPayload(stem, levelWidth, levelHeight, strides[level], bytesPerPixel, payloads[level].Length);
            }
            else ValidateS3tcPayload(stem, levelWidth, levelHeight, subFormat, payloads[level].Length);
            levelWidth = Math.Max(levelWidth / 2, 1);
            levelHeight = Math.Max(levelHeight / 2, 1);
        }

        ModelTexture? first = null;
        var lower = new List<SceneImageMipLevel>(mipLevels.Count - 1);
        levelWidth = width;
        levelHeight = height;
        for (var level = 0; level < mipLevels.Count; level++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var decoded = encoding == 1
                ? DecodeRaw(stem, levelWidth, levelHeight, strides[level], bytesPerPixel, shifts, bits, payloads[level].Span, cancellationToken)
                : DecodeS3tc(stem, levelWidth, levelHeight, subFormat, payloads[level].Span, cancellationToken);
            if (level == 0) first = decoded;
            else lower.Add(new SceneImageMipLevel(levelWidth, levelHeight, decoded.PngBytes));
            levelWidth = Math.Max(levelWidth / 2, 1);
            levelHeight = Math.Max(levelHeight / 2, 1);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new ModelTexture
        {
            Name = first!.Name, PngBytes = first.PngBytes, Width = width, Height = height,
            HasTransparency = first.HasTransparency, HasSoftAlpha = first.HasSoftAlpha, MipLevels = lower.AsReadOnly()
        };
    }

    /// <summary>Decodes one raw level using its reflected <c>granny_pixel_layout</c>.</summary>
    public static ModelTexture DecodeRaw(
        string name,
        int width,
        int height,
        int stride,
        int bytesPerPixel,
        ReadOnlySpan<int> shifts,
        ReadOnlySpan<int> bits,
        ReadOnlySpan<byte> pixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        cancellationToken.ThrowIfCancellationRequested();
        var length = RgbaLength(width, height, name);
        ValidateRawLayout(name, bytesPerPixel, shifts, bits);
        ValidateRawPayload(name, width, height, stride, bytesPerPixel, pixels.Length);
        var rgba = new byte[length];
        for (var y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceRow = y * stride;
            for (var x = 0; x < width; x++)
            {
                if ((x & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                var source = sourceRow + x * bytesPerPixel;
                ulong packed = 0;
                for (var index = 0; index < bytesPerPixel; index++)
                    packed |= (ulong)pixels[source + index] << (index * 8);
                var target = (y * width + x) * ComponentCount;
                for (var component = 0; component < ComponentCount; component++)
                    rgba[target + component] = DecodeComponent(
                        packed, shifts[component], bits[component], component == 3 ? byte.MaxValue : (byte)0);
            }
        }
        return CreateTexture(name, width, height, rgba, cancellationToken);
    }

    /// <summary>Checks the reflected component layout before any decoded image is allocated.</summary>
    private static void ValidateRawLayout(string name, int bytesPerPixel, ReadOnlySpan<int> shifts, ReadOnlySpan<int> bits)
    {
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
    }

    /// <summary>Requires an exact stored raw level including authored row padding.</summary>
    private static void ValidateRawPayload(string name, int width, int height, int stride, int bytesPerPixel, int payloadLength)
    {
        var minimumStride = checked(width * bytesPerPixel);
        if (stride < minimumStride)
        {
            throw Invalid(name, $"raw stride {stride} is smaller than {minimumStride}");
        }

        var required = checked((long)stride * height);
        if (required != payloadLength)
        {
            throw Invalid(name, $"raw mip has {payloadLength} bytes, expected {required}");
        }
    }

    /// <summary>
    ///     Decodes one S3TC level. Granny's reflected <c>Stride</c> is the uncompressed pixel
    ///     width for these textures, so compressed row pitch is derived from the 4-by-4 block geometry.
    /// </summary>
    public static ModelTexture DecodeS3tc(
        string name, int width, int height, int subFormat, ReadOnlySpan<byte> pixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        cancellationToken.ThrowIfCancellationRequested();
        var length = RgbaLength(width, height, name);
        var blockBytes = ValidateS3tcPayload(name, width, height, subFormat, pixels.Length);
        var rgba = new byte[length];
        var blocksWide = checked((width + 3) / 4);
        var blocksHigh = checked((height + 3) / 4);
        Span<uint> colours = stackalloc uint[4];
        Span<byte> alpha = stackalloc byte[16];
        var source = 0;
        for (var blockY = 0; blockY < blocksHigh; blockY++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var blockX = 0; blockX < blocksWide; blockX++, source += blockBytes)
            {
                if ((blockX & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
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

        return CreateTexture(name, width, height, rgba, cancellationToken);
    }

    /// <summary>Requires the exact block-compressed byte count, including the final edge blocks of a lower level.</summary>
    private static int ValidateS3tcPayload(string name, int width, int height, int subFormat, int payloadLength)
    {
        var blockBytes = subFormat switch
        {
            0 or 1 => 8, 2 or 3 => 16,
            _ => throw new NotSupportedException($"'{name}': Granny S3TC subformat {subFormat} is not implemented.")
        };
        var required = ((long)width + 3) / 4 * (((long)height + 3) / 4) * blockBytes;
        if (payloadLength != required) throw Invalid(name, $"S3TC mip has {payloadLength} bytes, expected {required}");
        return blockBytes;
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

    /// <summary>Validates dimensions and returns the exact managed RGBA length without allocating pixels.</summary>
    private static int RgbaLength(int width, int height, string name)
    {
        if (width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension)
        {
            throw Invalid(name, $"texture has implausible dimensions {width}x{height}");
        }

        var length = (long)width * height * ComponentCount;
        if (length > Array.MaxLength) throw Invalid(name, "texture dimensions exceed managed array limits");
        return (int)length;
    }

    /// <summary>Encodes one decoded level while preserving the original top-level transparency measurement.</summary>
    private static ModelTexture CreateTexture(string name, int width, int height, byte[] rgba, CancellationToken cancellationToken)
    {
        var hasTransparency = false;
        var hasSoftAlpha = false;
        for (var index = 3; index < rgba.Length; index += ComponentCount)
        {
            if ((index & 4095) == 3) cancellationToken.ThrowIfCancellationRequested();
            hasTransparency |= rgba[index] < byte.MaxValue;
            hasSoftAlpha |= rgba[index] is > 0 and < byte.MaxValue;
        }

        return new ModelTexture
        {
            Name = name,
            PngBytes = PngExporter.Encode(new DecodedImage(width, height, rgba), cancellationToken),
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

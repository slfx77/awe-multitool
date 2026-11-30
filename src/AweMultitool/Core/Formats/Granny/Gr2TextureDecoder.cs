using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Granny.Textures;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Decodes supported packed, S3TC and Granny Bink texture revisions with managed codecs.</summary>
internal static class Gr2TextureDecoder
{
    private const int ComponentCount = 4;
    private const int MaximumDimension = 65_536;
    internal const long DefaultMaximumDecodedBytes = 256L * 1024 * 1024;

    /// <summary>
    ///     Decodes every authored mip of the first image for supported pixel encodings;
    ///     unimplemented Granny Bink revisions and user-defined encodings return null.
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
        var subFormat = encoding is 2 or 3 ? texture["SubFormat"].ReadInt32() : 0;
        if (encoding is not (1 or 2 or 3) || encoding == 3 && !Gr2BinkTextureDecoder.IsSupported(subFormat))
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
            else if (encoding == 2) ValidateS3tcPayload(stem, levelWidth, levelHeight, subFormat, payloads[level].Length);
            else Gr2BinkTextureDecoder.Validate(payloads[level], levelWidth, levelHeight, subFormat);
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
            var decoded = encoding switch
            {
                1 => DecodeRaw(stem, levelWidth, levelHeight, strides[level], bytesPerPixel, shifts, bits, payloads[level].Span, cancellationToken),
                2 => DecodeS3tc(stem, levelWidth, levelHeight, subFormat, payloads[level].Span, cancellationToken),
                _ => CreateTexture(stem, levelWidth, levelHeight,
                    Gr2BinkTextureDecoder.Decode(payloads[level], levelWidth, levelHeight, subFormat,
                        cancellationToken: cancellationToken), cancellationToken)
            };
            if (level == 0) first = decoded;
            else lower.Add(new SceneImageMipLevel(levelWidth, levelHeight, decoded.PngBytes));
            levelWidth = Math.Max(levelWidth / 2, 1);
            levelHeight = Math.Max(levelHeight / 2, 1);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new ModelTexture
        {
            Name = first!.Name,
            PngBytes = first.PngBytes,
            Width = width,
            Height = height,
            HasTransparency = first.HasTransparency,
            HasSoftAlpha = first.HasSoftAlpha,
            MipLevels = lower.AsReadOnly()
        };
    }

    /// <summary>Decodes one raw level through the shared packed-pixel implementation after Granny admission.</summary>
    /// <param name="name">The source label retained in PNG/model output and existing diagnostics.</param>
    /// <param name="width">The positive decoded width, within the Granny dimension limit.</param>
    /// <param name="height">The positive decoded height, within the Granny dimension limit.</param>
    /// <param name="stride">The reflected stored row length including padding.</param>
    /// <param name="bytesPerPixel">The reflected little-endian pixel width, from one through eight bytes.</param>
    /// <param name="shifts">The first four reflected RGBA component offsets.</param>
    /// <param name="bits">The first four reflected RGBA component widths.</param>
    /// <param name="pixels">The exact borrowed level including row padding.</param>
    /// <param name="cancellationToken">Cancels shared pixel decoding and PNG publication.</param>
    /// <returns>PNG pixels with the existing top-level transparency flags.</returns>
    /// <exception cref="InvalidDataException">Dimensions, field layout, stride or stored payload extent are invalid.</exception>
    /// <exception cref="ArgumentException">The component descriptors contain fewer than four entries.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled preparation.</exception>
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
        var decoded = PackedPixelDecoder.Decode(pixels, width, height, stride, bytesPerPixel,
            shifts, bits, length, cancellationToken);
        return CreateTexture(name, width, height, decoded.Pixels, cancellationToken);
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
    /// <param name="name">The source label retained in the resulting texture and diagnostics.</param>
    /// <param name="width">The positive decoded width, within the existing Granny dimension limit.</param>
    /// <param name="height">The positive decoded height, within the existing Granny dimension limit.</param>
    /// <param name="subFormat">Granny's opaque BC1, one-bit-alpha BC1, BC2 or BC3 identifier.</param>
    /// <param name="pixels">The exact borrowed block payload, unchanged by decoding.</param>
    /// <param name="cancellationToken">Cancels shared pixel decoding and PNG publication.</param>
    /// <returns>PNG pixels and transparency flags for this authored mip level.</returns>
    /// <exception cref="InvalidDataException">Dimensions or the stored block count are invalid.</exception>
    /// <exception cref="NotSupportedException">The Granny subformat is not implemented.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled preparation.</exception>
    public static ModelTexture DecodeS3tc(
        string name, int width, int height, int subFormat, ReadOnlySpan<byte> pixels, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        cancellationToken.ThrowIfCancellationRequested();
        var length = RgbaLength(width, height, name);
        ValidateS3tcPayload(name, width, height, subFormat, pixels.Length);
        var decoded = S3tcDecoder.Decode(pixels, width, height, GetS3tcFormat(name, subFormat),
            length, cancellationToken);
        return CreateTexture(name, width, height, decoded.Pixels, cancellationToken);
    }

    /// <summary>Requires the exact block-compressed byte count, including the final edge blocks of a lower level.</summary>
    /// <param name="name">The original source label used in diagnostics.</param>
    /// <param name="width">The already admitted mip width.</param>
    /// <param name="height">The already admitted mip height.</param>
    /// <param name="subFormat">The reflected Granny S3TC encoding.</param>
    /// <param name="payloadLength">The complete borrowed mip payload length.</param>
    /// <exception cref="InvalidDataException">The stored payload has missing or trailing bytes.</exception>
    /// <exception cref="NotSupportedException">The reflected subformat has no shared decoder mapping.</exception>
    private static void ValidateS3tcPayload(string name, int width, int height, int subFormat, int payloadLength)
    {
        var required = S3tcDecoder.GetEncodedLength(width, height, GetS3tcFormat(name, subFormat));
        if (payloadLength != required) throw Invalid(name, $"S3TC mip has {payloadLength} bytes, expected {required}");
    }

    /// <summary>Maps Granny's reflected subformat to an explicit shared block color and alpha policy.</summary>
    /// <param name="name">The source label retained in existing unsupported-format diagnostics.</param>
    /// <param name="subFormat">Granny's original numeric S3TC subformat.</param>
    /// <returns>The corresponding shared format, including forced four-color opaque BC1.</returns>
    /// <exception cref="NotSupportedException">The reflected subformat has no implemented decoder.</exception>
    private static S3tcFormat GetS3tcFormat(string name, int subFormat) => subFormat switch
    {
        0 => S3tcFormat.Bc1FourColor,
        1 => S3tcFormat.Bc1PunchThroughAlpha,
        2 => S3tcFormat.Bc2,
        3 => S3tcFormat.Bc3,
        _ => throw new NotSupportedException($"'{name}': Granny S3TC subformat {subFormat} is not implemented.")
    };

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
    /// <param name="name">The source label retained by the encoded texture.</param>
    /// <param name="width">The admitted decoded width.</param>
    /// <param name="height">The admitted decoded height.</param>
    /// <param name="rgba">Borrowed straight RGBA pixels, retained until synchronous PNG encoding finishes.</param>
    /// <param name="cancellationToken">Cancels transparency measurement and encoding.</param>
    /// <returns>A texture with independently owned PNG bytes and the measured alpha flags.</returns>
    private static ModelTexture CreateTexture(string name, int width, int height, ReadOnlyMemory<byte> rgba, CancellationToken cancellationToken)
    {
        var pixels = rgba.Span;
        var hasTransparency = false;
        var hasSoftAlpha = false;
        for (var index = 3; index < rgba.Length; index += ComponentCount)
        {
            if ((index & 4095) == 3) cancellationToken.ThrowIfCancellationRequested();
            hasTransparency |= pixels[index] < byte.MaxValue;
            hasSoftAlpha |= pixels[index] is > 0 and < byte.MaxValue;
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

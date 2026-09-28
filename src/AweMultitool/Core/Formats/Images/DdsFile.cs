using System.Numerics;
using System.Runtime.InteropServices;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Media.Images;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Formats.Images;

/// <summary>
///     Reads Microsoft DirectDraw Surface files with AWE's packed-mask interpretation and Shared's typed BC7 decoding.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/dds.md</c>.</para>
///     <para>
///         <b>DDS is little-endian</b>, unlike every Open Media Toolkit structure in this tool, so nothing
///         here goes through <see cref="BigEndian" />.
///     </para>
///     <para>
///         Existing uncompressed layouts retain their floor-scaled masks and white missing channels.
///         DXGI BC7_UNORM and BC7_UNORM_SRGB delegate to Shared without linearizing sRGB samples.
///         Other compressed or extended formats remain unsupported by this application adapter.
///     </para>
///     <para>
///         Channels are extracted through their masks rather than by a per-layout branch, so the two shapes
///         that ship and the 16-bit ones that do not both fall out of the same arithmetic.
///     </para>
/// </remarks>
public static class DdsFile
{
    private const int HeaderSize = 128;
    private const int ExtendedHeaderSize = 148;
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
    ///     A surface larger than this is taken as a desynchronized read. The largest in the corpus is
    ///     256 x 220.
    /// </summary>
    private const int MaxPlausibleDimension = 65536;

    /// <summary>Whether <paramref name="payload" /> opens with the DDS magic.</summary>
    /// <param name="payload">Borrowed bytes whose initial four bytes are inspected when present.</param>
    /// <returns>True only for the exact DDS signature.</returns>
    public static bool IsDds(ReadOnlySpan<byte> payload)
    {
        return payload.Length >= 4 && LittleEndian.TagEquals(payload, 0, "DDS ");
    }

    /// <summary>Reads the header without decoding any pixels.</summary>
    /// <param name="payload">Borrowed DDS bytes containing at least the fixed header.</param>
    /// <param name="name">The source label included in format diagnostics.</param>
    /// <returns>The declared dimensions, depth, mip count and alpha mechanism of a supported surface.</returns>
    /// <exception cref="InvalidDataException">The signature, header or dimensions are malformed.</exception>
    /// <exception cref="NotSupportedException">The source declares an unsupported DDS layout.</exception>
    public static DdsInfo ReadInfo(ReadOnlySpan<byte> payload, string name = "surface")
    {
        if (IsTypedBc7(payload))
        {
            var info = DdsImageDecoder.InspectHeader(payload);
            return new DdsInfo(info.Width, info.Height, info.BitsPerPixel, checked((int)info.DeclaredMipCount),
                "DX10", info.HasAlphaChannel);
        }
        var header = ReadHeader(payload, payload.Length, name);
        return new DdsInfo(
            header.Width, header.Height, header.BitsPerPixel, header.MipMapCount,
            header.FourCc, header.AlphaMask != 0);
    }

    /// <summary>Decodes the top mip level to independently owned RGBA pixels.</summary>
    /// <param name="payload">Borrowed DDS header, pixel rows and any ignored trailing data.</param>
    /// <param name="name">The source label included in format diagnostics.</param>
    /// <returns>The top mip level, preserving its declared source bit depth.</returns>
    /// <exception cref="InvalidDataException">The header is malformed or the pixels are short.</exception>
    /// <exception cref="NotSupportedException">The surface uses an unimplemented layout, a cube map or a volume.</exception>
    public static CanvasImage Parse(ReadOnlySpan<byte> payload, string name = "surface")
    {
        if (IsTypedBc7(payload))
        {
            var info = DdsImageDecoder.Inspect(payload);
            return FromShared(DdsImageDecoder.Decode(payload, Array.MaxLength), info.BitsPerPixel);
        }
        var header = ReadHeader(payload, payload.Length, name);
        var rgbaLength = ValidatePixelStorage(header, payload.Length, name);
        var rgba = new byte[rgbaLength];
        var encodedRowLength = header.Width * (header.BitsPerPixel / 8);
        var decodedRowLength = header.Width * 4;

        for (var y = 0; y < header.Height; y++)
        {
            var row = HeaderSize + y * header.Pitch;
            DecodeRow(payload.Slice(row, encodedRowLength), rgba.AsSpan(y * decodedRowLength, decodedRowLength),
                header, CancellationToken.None);
        }

        return new CanvasImage(header.Width, header.Height, header.BitsPerPixel, rgba);
    }

    /// <summary>Decodes a seekable stream's top DDS mip without copying its complete encoded payload.</summary>
    /// <param name="stream">Borrowed readable, seekable source positioned at the DDS header; it remains open.</param>
    /// <param name="name">The source label included in format diagnostics.</param>
    /// <param name="cancellationToken">Cancels before allocation, while reading rows and while decoding pixels.</param>
    /// <returns>Owned RGBA pixels with the source bit depth. The source advances past the top mip, including row padding.</returns>
    /// <remarks>
    /// Header pitch admission uses the bytes remaining at the initial position, matching the span reader.
    /// One tightly packed encoded row is buffered, bounded to 256 KiB by the dimension limit.
    /// Validated row padding is skipped through seeking, including when the declared pitch is very large.
    /// BC7 uses Shared's bounded tiles. Remaining mip levels and trailing data are neither read nor retained.
    /// Failed or canceled decoding does not promise cursor preservation.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="NotSupportedException">The source cannot be read and sought, or the DDS layout is unsupported.</exception>
    /// <exception cref="InvalidDataException">The header or pixel extent is malformed, truncated or too large to allocate.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested before the decoded result is returned.</exception>
    /// <exception cref="IOException">The source reports an underlying read failure.</exception>
    public static CanvasImage Parse(Stream stream, string name = "surface", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
            throw new NotSupportedException($"'{name}': DDS decoding requires a readable, seekable stream.");

        var start = stream.Position;
        var length = stream.Length;
        if (start < 0 || start > length)
            throw new InvalidDataException($"'{name}': the DDS start position is outside the stream.");
        var available = length - start;
        Require(0, HeaderSize, available, name, "surface header");
        Span<byte> headerBytes = stackalloc byte[ExtendedHeaderSize];
        ReadExactly(stream, headerBytes[..HeaderSize], name, "surface header", cancellationToken);
        if (IsDx10(headerBytes[..HeaderSize]))
        {
            ReadExactly(stream, headerBytes[HeaderSize..], name, "extended surface header", cancellationToken);
            if (IsTypedBc7(headerBytes))
            {
                var info = DdsImageDecoder.InspectHeader(headerBytes, cancellationToken);
                stream.Position = start;
                var decoded = DdsImageDecoder.Decode(stream, Array.MaxLength, cancellationToken);
                stream.Position = checked(start + info.EncodedOffset + info.EncodedLength);
                return FromShared(decoded, info.BitsPerPixel);
            }
        }
        var header = ReadHeader(headerBytes[..HeaderSize], available, name);
        var rgbaLength = ValidatePixelStorage(header, available, name);
        cancellationToken.ThrowIfCancellationRequested();

        var rgba = new byte[rgbaLength];
        var encodedRowLength = header.Width * (header.BitsPerPixel / 8);
        var rowBuffer = new byte[encodedRowLength];
        var decodedRowLength = header.Width * 4;
        for (var y = 0; y < header.Height; y++)
        {
            ReadExactly(stream, rowBuffer, name, "surface pixels", cancellationToken);
            DecodeRow(rowBuffer, rgba.AsSpan(y * decodedRowLength, decodedRowLength), header, cancellationToken);
            var padding = header.Pitch - encodedRowLength;
            if (padding > 0)
            {
                if (stream.Position > stream.Length - padding)
                    throw new InvalidDataException($"'{name}': surface row padding extends beyond the stream.");
                stream.Seek(padding, SeekOrigin.Current);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new CanvasImage(header.Width, header.Height, header.BitsPerPixel, rgba);
    }

    /// <summary>Decodes an authored DDS mip using shared storage admission and AWE's existing mask interpretation.</summary>
    /// <param name="stream">Borrowed readable, seekable source positioned at the DDS header.</param>
    /// <param name="level">Zero-based authored mip; zero retains the existing tolerant top-level decoder.</param>
    /// <param name="name">The source label included in malformed-input diagnostics.</param>
    /// <param name="cancellationToken">Cancels header inspection and bounded row reads and decoding.</param>
    /// <returns>Owned pixels from the selected stored level, never resized or generated from another level.</returns>
    /// <remarks>Lower levels require an unambiguous complete shared mip layout. Existing top-level decoding
    /// remains available when strict chain inspection rejects malformed metadata or ambiguous row alignment.
    /// Only one encoded row and the selected RGBA image are allocated; skipped mip payloads are never read.
    /// The caller retains ownership of the stream, which advances past the selected level on success.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The requested level is negative or absent.</exception>
    /// <exception cref="InvalidDataException">The selected surface or declared mip chain is malformed or truncated.</exception>
    /// <exception cref="NotSupportedException">The source, layout, or lower-level row alignment is unsupported.</exception>
    /// <exception cref="OperationCanceledException">The decode was canceled before a complete result was returned.</exception>
    public static CanvasImage ParseLevel(Stream stream, int level, string name = "surface",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        if (level == 0) return Parse(stream, name, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
            throw new NotSupportedException($"'{name}': DDS decoding requires a readable, seekable stream.");

        var start = stream.Position;
        var chain = DdsImageDecoder.InspectMipChain(stream, cancellationToken);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, chain.Levels.Count);
        var selected = chain.Levels[level];
        if (chain.FormatId is DdsImageFormatIds.Bc7Unorm or DdsImageFormatIds.Bc7Srgb)
        {
            var decoded = DdsImageDecoder.DecodeLevel(stream, level, Array.MaxLength, cancellationToken);
            stream.Position = checked(start + selected.EncodedOffset + selected.EncodedLength);
            return FromShared(decoded, chain.BitsPerPixel);
        }
        var available = stream.Length - start;
        Span<byte> headerBytes = stackalloc byte[HeaderSize];
        ReadExactly(stream, headerBytes, name, "surface header", cancellationToken);
        var header = ReadHeader(headerBytes, available, name);
        var pixelCount = (long)selected.Width * selected.Height;
        if (pixelCount > Array.MaxLength / 4)
            throw new InvalidDataException($"'{name}': decoded surface pixels exceed the managed array limit.");
        cancellationToken.ThrowIfCancellationRequested();

        var rgba = new byte[(int)(pixelCount * 4)];
        var encodedRowLength = checked(selected.Width * (header.BitsPerPixel / 8));
        var rowBuffer = new byte[encodedRowLength];
        var decodedRowLength = selected.Width * 4;
        stream.Position = checked(start + selected.EncodedOffset);
        for (var y = 0; y < selected.Height; y++)
        {
            ReadExactly(stream, rowBuffer, name, $"mip {level} pixels", cancellationToken);
            DecodeRow(rowBuffer, rgba.AsSpan(y * decodedRowLength, decodedRowLength), header,
                cancellationToken, selected.Width);
            var padding = selected.RowPitch - encodedRowLength;
            if (padding > 0) stream.Seek(padding, SeekOrigin.Current);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new CanvasImage(selected.Width, selected.Height, header.BitsPerPixel, rgba);
    }

    /// <summary>Recognizes the extended-header marker without changing legacy flag or mask tolerance.</summary>
    /// <param name="header">Borrowed bytes containing the fixed DDS header when present.</param>
    /// <returns>Whether the source explicitly declares the DX10 extension.</returns>
    private static bool IsDx10(ReadOnlySpan<byte> header) => IsDds(header) && header.Length >= HeaderSize &&
        (LittleEndian.U32(header, 80) & FourCcPresent) != 0 && LittleEndian.TagEquals(header, 84, "DX10");

    /// <summary>Selects only the two typed BC7 DXGI identities; typeless BC7 and BC6 remain outside this adapter.</summary>
    /// <param name="header">Borrowed DDS bytes containing a DXGI identity when available.</param>
    /// <returns>Whether Shared should validate and decode this newly supported layout.</returns>
    private static bool IsTypedBc7(ReadOnlySpan<byte> header) => header.Length >= HeaderSize + 4 &&
        IsDx10(header) && LittleEndian.U32(header, HeaderSize) is 98 or 99;

    /// <summary>Transfers Shared's owned RGBA storage while preserving DDS source-depth metadata.</summary>
    /// <param name="image">The independently decoded selected level.</param>
    /// <param name="depth">Nominal source bits per texel, independent of the returned RGBA representation.</param>
    /// <returns>An application canvas without another copy when the shared result owns a complete managed array.</returns>
    private static CanvasImage FromShared(DecodedImage image, int depth)
    {
        var rgba = MemoryMarshal.TryGetArray(image.Pixels, out var buffer) &&
            buffer.Offset == 0 && buffer.Count == buffer.Array!.Length ? buffer.Array : image.Pixels.ToArray();
        return new CanvasImage(image.Width, image.Height, depth, rgba);
    }

    /// <summary>Checks top-mip extents and the managed RGBA allocation without overflowing intermediate products.</summary>
    /// <param name="header">Validated dimensions, source depth and selected row pitch.</param>
    /// <param name="available">Source bytes available from the DDS header onward.</param>
    /// <param name="name">The source label included in malformed-input diagnostics.</param>
    /// <returns>The representable decoded byte count.</returns>
    /// <exception cref="InvalidDataException">Pixel rows are truncated or the decoded array exceeds the runtime limit.</exception>
    private static int ValidatePixelStorage(DdsHeader header, long available, string name)
    {
        var pixelCount = (long)header.Width * header.Height;
        if (pixelCount > Array.MaxLength / 4)
            throw new InvalidDataException($"'{name}': decoded surface pixels exceed the managed array limit.");
        Require(HeaderSize, (long)header.Pitch * header.Height, available, name, "surface pixels");
        return (int)(pixelCount * 4);
    }

    /// <summary>Reads an exact bounded segment, honoring short reads and cancellation without owning the stream.</summary>
    /// <param name="stream">Borrowed input advanced by the number of bytes read.</param>
    /// <param name="destination">Caller-owned header or row storage.</param>
    /// <param name="name">The source label included in truncation diagnostics.</param>
    /// <param name="what">The DDS segment being read.</param>
    /// <param name="cancellationToken">Cancels between synchronous bounded read calls.</param>
    /// <exception cref="InvalidDataException">The stream ends before the destination is filled.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested during the read.</exception>
    private static void ReadExactly(Stream stream, Span<byte> destination, string name, string what,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < destination.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(destination[offset..]);
            if (read == 0)
                throw new InvalidDataException($"'{name}': {what} ended after {offset} of {destination.Length} required bytes.");
            offset += read;
        }
    }

    /// <summary>Decodes one uncompressed source row with the existing floor-scaled mask arithmetic.</summary>
    /// <param name="source">Tightly packed little-endian source pixels, without row padding.</param>
    /// <param name="destination">Exactly one destination RGBA row.</param>
    /// <param name="header">Source dimensions, bit depth and masks; sparse and overlapping masks retain their existing interpretation.</param>
    /// <param name="cancellationToken">Cancels at bounded pixel intervals without returning partial output.</param>
    /// <param name="width">Optional selected mip width; omitted for the header's top level.</param>
    /// <exception cref="OperationCanceledException">Cancellation is requested during row decoding.</exception>
    private static void DecodeRow(ReadOnlySpan<byte> source, Span<byte> destination, DdsHeader header,
        CancellationToken cancellationToken, int? width = null)
    {
        var bytesPerPixel = header.BitsPerPixel / 8;
        // Coverage-only textures modulate white; absent individual channels also retain the existing white default.
        var colorless = header.RedMask == 0 && header.GreenMask == 0 && header.BlueMask == 0;
        for (var x = 0; x < (width ?? header.Width); x++)
        {
            if ((x & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            var raw = ReadPixel(source, x * bytesPerPixel, bytesPerPixel);
            var target = x * 4;
            destination[target] = colorless ? (byte)0xFF : Channel(raw, header.RedMask);
            destination[target + 1] = colorless ? (byte)0xFF : Channel(raw, header.GreenMask);
            destination[target + 2] = colorless ? (byte)0xFF : Channel(raw, header.BlueMask);
            destination[target + 3] = header.AlphaMask == 0 ? (byte)0xFF : Channel(raw, header.AlphaMask);
        }
    }

    /// <summary>Extracts one channel and scales it to eight bits.</summary>
    /// <param name="raw">The little-endian source pixel.</param>
    /// <param name="mask">The exact declared source mask, including any gaps or overlap with other channels.</param>
    /// <returns>White for an absent mask; otherwise the existing floor-scaled mask value narrowed to eight bits.</returns>
    /// <remarks>
    ///     The shift and width come from the mask, so a 32-bit surface whose red sits at bits 16-23 —
    ///     which is byte order B, G, R, A on disk — needs no swapping branch, and a 5- or 6-bit channel
    ///     from a 16-bit surface scales exactly rather than by a shift that would lose its top values.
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
        var maximum = (1UL << width) - 1UL;
        return (byte)((ulong)value * 255UL / maximum);
    }

    /// <summary>Reads one validated little-endian source pixel of one to four bytes.</summary>
    /// <param name="payload">Borrowed source bytes whose pixel extent has already been validated.</param>
    /// <param name="offset">The pixel's zero-based byte position.</param>
    /// <param name="bytesPerPixel">The admitted source depth divided by eight.</param>
    /// <returns>The source pixel in the low bits of an unsigned integer.</returns>
    private static uint ReadPixel(ReadOnlySpan<byte> payload, int offset, int bytesPerPixel)
    {
        return bytesPerPixel switch
        {
            1 => payload[offset],
            2 => LittleEndian.U16(payload, offset),
            3 => (uint)(payload[offset] | (payload[offset + 1] << 8) | (payload[offset + 2] << 16)),
            _ => LittleEndian.U32(payload, offset)
        };
    }

    /// <summary>Validates the fixed DDS header and selects a row pitch against the complete remaining source extent.</summary>
    /// <param name="payload">At least the fixed header bytes; pixel data is never read here.</param>
    /// <param name="available">The complete available DDS extent, independent of the borrowed header buffer size.</param>
    /// <param name="name">The source label included in format diagnostics.</param>
    /// <returns>The supported uncompressed layout and its effective row pitch.</returns>
    /// <exception cref="InvalidDataException">The header, signature or dimensions are malformed.</exception>
    /// <exception cref="NotSupportedException">The source names a layout this decoder does not implement.</exception>
    private static DdsHeader ReadHeader(ReadOnlySpan<byte> payload, long available, string name)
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
                $"'{name}': '{fourCc}' is an unsupported block-compressed or extended format.");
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

        // The declared pitch is honored only when it is at least the row's real width and the
        // surface still fits; several writers leave it stale or zero.
        var minimumPitch = (width * bitsPerPixel + 7) / 8;
        var pitch = minimumPitch;
        if ((flags & PitchPresent) != 0)
        {
            var declaredPitch = (int)LittleEndian.U32(payload, 20);
            if (declaredPitch >= minimumPitch &&
                LittleEndian.IsRangeWithin(HeaderSize, (long)declaredPitch * height, available))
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
            AlphaMask = LittleEndian.U32(payload, 104)
        };
    }

    /// <summary>Rejects a source range that is negative, truncated or outside the available DDS bytes.</summary>
    /// <param name="offset">The segment's byte offset from the DDS header.</param>
    /// <param name="length">The required segment size, computed without narrowing.</param>
    /// <param name="available">The bytes available from the DDS header onward.</param>
    /// <param name="name">The source label included in truncation diagnostics.</param>
    /// <param name="what">The segment whose extent is being validated.</param>
    /// <exception cref="InvalidDataException">The segment is not wholly present.</exception>
    private static void Require(int offset, long length, long available, string name, string what)
    {
        if (!LittleEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the file is {available} bytes.");
        }
    }
}

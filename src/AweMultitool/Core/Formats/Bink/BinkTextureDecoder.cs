using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Bink;

/// <summary>Decodes the single-frame <c>BIKi</c> images embedded in Granny 1 textures.</summary>
/// <remarks>
///     This intentionally implements only the container profile present in the staged Granny 1 corpus:
///     one key frame, no audio tracks, even 4:2:0 dimensions, and optional alpha. The video-plane
///     implementation is derived from FFmpeg's LGPL-2.1-or-later Bink decoder; provenance is recorded in
///     <c>THIRD-PARTY-NOTICES.md</c>.
/// </remarks>
internal static class BinkTextureDecoder
{
    private const int HeaderSize = 44;
    private const int FrameIndexEntries = 2;
    private const int MaximumDimension = 4096;
    private const int MaximumPixels = 16 * 1024 * 1024;
    private const uint AlphaFlag = 0x0010_0000;
    private const uint KnownFlags = AlphaFlag;

    /// <summary>
    ///     Decodes one complete Bink container whose first bytes are <c>BIKi</c>, optionally requiring
    ///     dimensions and alpha that agree with its enclosing Granny record.
    /// </summary>
    public static BinkImage Decode(
        ReadOnlyMemory<byte> bink,
        uint? expectedWidth = null,
        uint? expectedHeight = null,
        bool? expectedAlpha = null)
    {
        var bytes = bink.Span;
        var minimumSize = HeaderSize + FrameIndexEntries * sizeof(uint);
        if (bytes.Length < minimumSize)
        {
            throw Invalid("container is truncated");
        }

        if (!bytes[..4].SequenceEqual("BIKi"u8))
        {
            throw Invalid("only BIKi video is supported");
        }

        var declaredSize = checked((long)ReadUInt32(bytes, 4) + 8);
        if (declaredSize != bytes.Length)
        {
            throw Invalid($"declared size {declaredSize} does not match {bytes.Length} bytes");
        }

        var frameCount = ReadUInt32(bytes, 8);
        if (frameCount != 1 || ReadUInt32(bytes, 16) != frameCount)
        {
            throw Invalid("only a single-frame Bink texture is supported");
        }

        var width = CheckedDimension(ReadUInt32(bytes, 20), "width");
        var height = CheckedDimension(ReadUInt32(bytes, 24), "height");
        if ((expectedWidth.HasValue && (uint)width != expectedWidth.Value) ||
            (expectedHeight.HasValue && (uint)height != expectedHeight.Value))
        {
            throw Invalid(
                $"dimensions {width}x{height} do not match the enclosing Granny wrapper");
        }

        if ((width & 1) != 0 || (height & 1) != 0)
        {
            throw Invalid($"4:2:0 dimensions must be even, got {width}x{height}");
        }

        if (checked((long)width * height) > MaximumPixels)
        {
            throw Invalid($"texture dimensions {width}x{height} exceed the pixel limit");
        }

        if (ReadUInt32(bytes, 28) == 0 || ReadUInt32(bytes, 32) == 0)
        {
            throw Invalid("frame rate has a zero numerator or denominator");
        }

        var flags = ReadUInt32(bytes, 36);
        if ((flags & ~KnownFlags) != 0)
        {
            throw Invalid($"unsupported video flags 0x{flags:x8}");
        }

        var hasAlpha = (flags & AlphaFlag) != 0;
        if (expectedAlpha.HasValue && hasAlpha != expectedAlpha.Value)
        {
            throw Invalid(
                $"alpha flag {hasAlpha} does not match the enclosing Granny wrapper " +
                $"{expectedAlpha.Value}");
        }

        if (ReadUInt32(bytes, 40) != 0)
        {
            throw Invalid("audio-bearing Bink files are not texture payloads");
        }

        var keyedFrameOffset = ReadUInt32(bytes, HeaderSize);
        if ((keyedFrameOffset & 1) == 0)
        {
            throw Invalid("the texture frame is not marked as a key frame");
        }

        var frameOffset = keyedFrameOffset & ~1u;
        var frameEnd = ReadUInt32(bytes, HeaderSize + sizeof(uint)) & ~1u;
        if (frameOffset != minimumSize || frameEnd != bytes.Length || frameOffset >= frameEnd)
        {
            throw Invalid($"invalid frame span {frameOffset}..{frameEnd}");
        }

        var frameLength = checked((int)(frameEnd - frameOffset));
        var largestFrame = ReadUInt32(bytes, 12);
        if (largestFrame != frameLength)
        {
            throw Invalid($"invalid largest-frame size {largestFrame}");
        }

        var frame = bink.Slice(checked((int)frameOffset), frameLength);
        return DecodeFrame(frame, width, height, hasAlpha);
    }

    private static BinkImage DecodeFrame(
        ReadOnlyMemory<byte> frame, int width, int height, bool hasAlpha)
    {
        var offset = 0;
        byte[]? alpha = null;
        if (hasAlpha)
        {
            alpha = DecodeSizedPlane(frame, ref offset, width, height, "alpha");
        }

        var luma = DecodeSizedPlane(frame, ref offset, width, height, "luma");
        if (offset >= frame.Length)
        {
            throw Invalid("frame has no chroma planes");
        }

        var chromaWidth = width / 2;
        var chromaHeight = height / 2;
        var chromaReader = new BinkBitReader(frame[offset..]);

        // BIKh/BIKi store their chroma bitstreams in Y, V, U order.
        var chromaV = BinkPlaneDecoder.Decode(chromaReader, chromaWidth, chromaHeight);
        var chromaU = BinkPlaneDecoder.Decode(chromaReader, chromaWidth, chromaHeight);
        if (chromaReader.BitsRemaining != 0)
        {
            throw Invalid($"frame has {chromaReader.BitsRemaining} trailing chroma bits");
        }

        return new BinkImage
        {
            Width = width,
            Height = height,
            HasAlpha = hasAlpha,
            Rgba = ConvertToRgba(luma, chromaU, chromaV, alpha, width, height)
        };
    }

    private static byte[] DecodeSizedPlane(
        ReadOnlyMemory<byte> frame, ref int offset, int width, int height, string label)
    {
        if (frame.Length - offset < sizeof(uint))
        {
            throw Invalid($"frame has no {label}-plane size");
        }

        var planeStart = offset;
        var byteCount = ReadUInt32(frame.Span, offset);
        offset += sizeof(uint);
        if (byteCount < sizeof(uint) || byteCount > int.MaxValue ||
            byteCount > frame.Length - planeStart || (byteCount & 3) != 0)
        {
            throw Invalid($"invalid {label}-plane size {byteCount}");
        }

        // BIKi's plane byte count includes this four-byte size word.
        var payloadSize = (int)byteCount - sizeof(uint);
        var reader = new BinkBitReader(frame.Slice(offset, payloadSize));
        var plane = BinkPlaneDecoder.Decode(reader, width, height);
        if (reader.BitsRemaining != 0)
        {
            throw Invalid($"{label} plane has {reader.BitsRemaining} trailing bits");
        }

        offset = planeStart + (int)byteCount;
        return plane;
    }

    private static byte[] ConvertToRgba(
        ReadOnlySpan<byte> luma,
        ReadOnlySpan<byte> chromaU,
        ReadOnlySpan<byte> chromaV,
        ReadOnlySpan<byte> alpha,
        int width,
        int height)
    {
        var pixelCount = checked(width * height);
        if (luma.Length != pixelCount ||
            chromaU.Length != pixelCount / 4 ||
            chromaV.Length != pixelCount / 4 ||
            (!alpha.IsEmpty && alpha.Length != pixelCount))
        {
            throw Invalid("decoded plane sizes do not match the image dimensions");
        }

        var rgba = new byte[checked(pixelCount * 4)];
        var chromaWidth = width / 2;
        for (var y = 0; y < height; y++)
        {
            var chromaRow = y / 2 * chromaWidth;
            for (var x = 0; x < width; x++)
            {
                var source = y * width + x;
                var chroma = chromaRow + x / 2;
                var yy = Math.Max(luma[source] - 16, 0);
                var uu = chromaU[chroma] - 128;
                var vv = chromaV[chroma] - 128;

                // ITU-R BT.601 limited-range YUV, evaluated as separate fixed-point luma/chroma
                // contributions. Division intentionally truncates toward zero, matching the
                // lookup-table construction used by contemporary integer converters.
                var scaledY = (76_309 * yy) >> 16;
                var target = source * 4;
                rgba[target] = ClampToByte(scaledY + 104_597 * vv / 65_536);
                rgba[target + 1] = ClampToByte(
                    scaledY - 25_675 * uu / 65_536 - 53_279 * vv / 65_536);
                rgba[target + 2] = ClampToByte(scaledY + 132_201 * uu / 65_536);
                rgba[target + 3] = alpha.IsEmpty ? byte.MaxValue : alpha[source];
            }
        }

        return rgba;
    }

    private static int CheckedDimension(uint value, string label)
    {
        if (value is 0 or > MaximumDimension)
        {
            throw Invalid($"implausible {label} {value}");
        }

        return (int)value;
    }

    private static byte ClampToByte(int value)
    {
        return (byte)Math.Clamp(value, 0, byte.MaxValue);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset)
    {
        if ((uint)offset > (uint)bytes.Length || bytes.Length - offset < sizeof(uint))
        {
            throw Invalid("container field runs past the input");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    }

    private static InvalidDataException Invalid(string detail)
    {
        return new InvalidDataException($"Invalid BIKi texture: {detail}.");
    }
}
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>A decoded canvas: 8-bit RGBA, top-left origin, <c>Width * Height * 4</c> bytes.</summary>
public sealed record CanvasImage(int Width, int Height, int Depth, byte[] Rgba);

/// <summary>How an image stores the pixels a viewer must not draw.</summary>
public enum TransparencyKind
{
    /// <summary>Opaque, or the header does not say.</summary>
    None,

    /// <summary>
    /// A colour key. <see cref="OmCvDecoder"/> emits alpha <c>0x00</c> or <c>0xFF</c> and nothing
    /// between, leaving the key colour in RGB; a PNG <c>tRNS</c> chunk means the same thing.
    /// </summary>
    ColorKey,

    /// <summary>A real per-pixel alpha channel, which may hold any value in between.</summary>
    AlphaChannel,
}

/// <summary>
/// The storage facts that belong to an OMT <c>Canv</c> chunk and to nothing else.
/// </summary>
/// <param name="PackUnitSize">RLE unit width in bytes: 1, 2 or 4.</param>
/// <param name="PaletteKind"><c>OmPa</c>, <c>OPa2</c>, or <c>none</c> for the 1602 unpalettised canvases.</param>
public sealed record OmtCanvasInfo(
    int RowBytes,
    int Version,
    int PackUnitSize,
    string PaletteKind,
    int PaletteEntries);

/// <summary>
/// What an image declares, read without unpacking the pixels.
/// </summary>
/// <remarks>
/// <para>
/// <paramref name="Omt"/> is null for anything that is not a <c>Canv</c> chunk, and that nullability
/// is the point of the split. A loose file used to fake row stride, pack mode and palette as zeros,
/// so a browser had no way to tell a declared zero from an absent one — which made the gallery's
/// depth and size filters lie about every loose file and grew an origin special case at two call
/// sites to hide it.
/// </para>
/// <para>
/// <paramref name="Transparency"/> is <em>declared</em>, not measured: it says the store carries a
/// mechanism, not that any pixel uses it. The measured question is
/// <c>EncodedTexture.HasTransparency</c>, and the model pipeline asks that one instead, because
/// assuming transparency costs a texture its anti-aliasing.
/// </para>
/// </remarks>
public sealed record CanvasInfo(
    int Width,
    int Height,
    int Depth,
    TransparencyKind Transparency,
    OmtCanvasInfo? Omt = null)
{
    /// <summary>Whether the image declares any way of being see-through.</summary>
    public bool HasTransparency => Transparency != TransparencyKind.None;
}

/// <summary>
/// Decoder for Open Media Toolkit canvas chunks — the <c>Canv</c> payloads inside <c>.omt</c> files,
/// identified by an <c>OmCv</c> or <c>OmMC</c> magic.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/omt-canvas.md</c>.</para>
/// <para>
/// Two details are easy to get wrong. Booleans are stored as 16-bit values, not bytes, so reading them
/// as bytes shifts every subsequent field. And while the header and pixels are big-endian, the RLE
/// control words are read <em>little-endian</em> and truncated to a signed 16-bit value regardless of
/// the unit size.
/// </para>
/// </remarks>
public static class OmCvDecoder
{
    private const uint NoTransparency = 0xFFFFFFFF;

    public static bool IsCanvas(ReadOnlySpan<byte> payload) =>
        BigEndian.TagEquals(payload, 0, "OmCv") || BigEndian.TagEquals(payload, 0, "OmMC");

    /// <summary>Decodes a canvas payload to RGBA.</summary>
    /// <param name="payload">The chunk payload, starting at the <c>OmCv</c> magic.</param>
    /// <param name="name">Chunk name, used only in error messages.</param>
    public static CanvasImage Decode(ReadOnlySpan<byte> payload, string name = "canvas") =>
        Decode(payload, name, out _);

    /// <summary>
    /// Decodes a canvas and reports how many bytes it consumed.
    /// </summary>
    /// <param name="consumed">
    /// Length of the canvas within <paramref name="payload"/>. For a chunk read from the directory this
    /// equals the chunk size; the carver relies on it to bound a canvas recovered from free space, where
    /// no directory entry states the length.
    /// </param>
    public static CanvasImage Decode(ReadOnlySpan<byte> payload, string name, out int consumed)
    {
        if (!IsCanvas(payload))
        {
            throw new InvalidDataException(
                $"'{name}': expected an 'OmCv' or 'OmMC' canvas, found '{BigEndian.Tag(payload, 0)}'.");
        }

        var header = ReadHeader(payload, name);
        var p = header.Length;
        var height = header.Height;
        var rowBytes = header.RowBytes;

        var surface = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
        {
            if (!BigEndian.IsRangeWithin(p, 2, payload.Length))
            {
                throw new InvalidDataException($"'{name}': scanline {y} header runs past the end of the chunk.");
            }

            int packedBytes = BigEndian.I16(payload, p);
            p += 2;
            UnpackScanline(
                payload, ref p, packedBytes, surface.AsSpan(y * rowBytes, rowBytes), header.UnitSize, name, y);
        }

        consumed = p;
        var rgba = ToRgba(
            surface, header.Width, height, header.Depth, rowBytes, header.Palette,
            header.DoTransparent, header.Transparent, name);
        return new CanvasImage(header.Width, height, header.Depth, rgba);
    }

    /// <summary>
    /// Reads what the header declares without unpacking any pixels.
    /// </summary>
    /// <remarks>
    /// A canvas header is about 30 bytes, so this is cheap enough to run over a whole container while
    /// building a listing — which is what lets a browser show dimensions, depth and transparency for
    /// every chunk without decoding one. It validates as far as the header goes, so a false return also
    /// means the payload is not a usable canvas.
    /// </remarks>
    public static bool TryReadInfo(ReadOnlySpan<byte> payload, out CanvasInfo info)
    {
        if (!IsCanvas(payload))
        {
            info = null!;
            return false;
        }

        try
        {
            var header = ReadHeader(payload, "canvas");
            info = new CanvasInfo(
                header.Width,
                header.Height,
                header.Depth,
                // Always a key, never a gradient: ToRgba writes 0x00 or 0xFF and nothing between.
                header.DoTransparent ? TransparencyKind.ColorKey : TransparencyKind.None,
                new OmtCanvasInfo(
                    header.RowBytes, header.Version, header.UnitSize,
                    header.PaletteKind, header.PaletteEntries));
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException
                                      or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            info = null!;
            return false;
        }
    }

    /// <summary>Everything the header states, plus where the pixel buffer begins.</summary>
    private sealed class Header
    {
        public int Width;
        public int Height;
        public int Depth;
        public int Version;
        public int RowBytes;
        public int UnitSize;
        public bool DoTransparent;
        public uint Transparent;
        public byte[][]? Palette;
        public string PaletteKind = "none";
        public int PaletteEntries;

        /// <summary>Offset of the first scanline, i.e. the header's own length.</summary>
        public int Length;
    }

    private static Header ReadHeader(ReadOnlySpan<byte> payload, string name)
    {
        var p = 4;
        p += 4; // attr — read and discarded by the reference reader

        if (!BigEndian.TagEquals(payload, p, "OmGW"))
        {
            throw new InvalidDataException(
                $"'{name}': expected an 'OmGW' graphics header, found '{BigEndian.Tag(payload, p)}'.");
        }

        p += 4;
        var header = new Header
        {
            Width = BigEndian.I16(payload, p),
            Height = BigEndian.I16(payload, p + 2),
            Depth = BigEndian.I16(payload, p + 4),
        };
        p += 6;

        int compression = (sbyte)payload[p];
        header.Version = (sbyte)payload[p + 1];
        p += 2;

        header.RowBytes = BigEndian.I16(payload, p);
        p += 2;

        header.DoTransparent = BigEndian.I16(payload, p) != 0;
        p += 2;

        header.Transparent = NoTransparency;
        ushort transparentRed = 0, transparentGreen = 0, transparentBlue = 0;
        if (header.Version == 0)
        {
            transparentRed = BigEndian.U16(payload, p);
            transparentGreen = BigEndian.U16(payload, p + 2);
            transparentBlue = BigEndian.U16(payload, p + 4);
            p += 6;
        }
        else if (header.DoTransparent)
        {
            header.Transparent = BigEndian.U32(payload, p);
            p += 4;
        }

        var doPalette = BigEndian.I16(payload, p) != 0;
        p += 2;

        if (doPalette)
        {
            header.Palette = ReadPalette(payload, ref p, name, out var kind, out var entries);
            header.PaletteKind = kind;
            header.PaletteEntries = entries;
        }

        if (header.Version == 0 && header.DoTransparent)
        {
            header.Transparent = ResolveLegacyTransparency(
                header.Depth, header.Palette, transparentRed, transparentGreen, transparentBlue);
        }

        if (header.Width <= 0 || header.Height <= 0 || header.RowBytes <= 0)
        {
            throw new InvalidDataException(
                $"'{name}': implausible canvas geometry {header.Width}x{header.Height}, rowBytes {header.RowBytes}.");
        }

        header.UnitSize = compression switch
        {
            0 => 1,
            1 => 2,
            2 => 4,
            _ => throw new InvalidDataException(
                $"'{name}': unknown RLE pack mode {compression}; expected 0, 1 or 2."),
        };

        var bufferSize = (int)BigEndian.U32(payload, p);
        p += 4;
        if (!BigEndian.IsRangeWithin(p, bufferSize, payload.Length))
        {
            throw new InvalidDataException(
                $"'{name}': pixel buffer of {bufferSize} bytes at {p} overruns the {payload.Length}-byte chunk.");
        }

        header.Length = p;
        return header;
    }

    /// <summary>
    /// PackBits over units of <paramref name="unitSize"/> bytes. A non-negative control word means a
    /// literal run of <c>n + 1</c> units; a negative one other than -128 means <c>-n + 1</c> repeats of
    /// the following unit; -128 is a no-op filler.
    /// </summary>
    private static void UnpackScanline(
        ReadOnlySpan<byte> source, ref int position, int packedBytes, Span<byte> destination,
        int unitSize, string name, int row)
    {
        var sourceUnits = packedBytes / unitSize;
        var destinationUnits = destination.Length / unitSize;
        var written = 0;

        while (destinationUnits > 0)
        {
            if (--sourceUnits < 0 || !BigEndian.IsRangeWithin(position, unitSize, source.Length))
            {
                throw new InvalidDataException($"'{name}': scanline {row} ran out of packed data.");
            }

            // Control words are little-endian and truncated to a signed 16-bit value regardless of
            // unit size; for 4-byte units only the low two bytes participate.
            var control = unitSize == 1
                ? (sbyte)source[position]
                : (short)(source[position] | (source[position + 1] << 8));
            position += unitSize;

            if (control >= 0)
            {
                var count = control + 1;
                sourceUnits -= count;
                destinationUnits -= count;
                if (sourceUnits < 0 || destinationUnits < 0 ||
                    !BigEndian.IsRangeWithin(position, count * unitSize, source.Length))
                {
                    throw new InvalidDataException($"'{name}': literal run overruns scanline {row}.");
                }

                source.Slice(position, count * unitSize).CopyTo(destination[written..]);
                position += count * unitSize;
                written += count * unitSize;
            }
            else if (control != -128)
            {
                var count = -control + 1;
                sourceUnits -= 1;
                destinationUnits -= count;
                if (sourceUnits < 0 || destinationUnits < 0 ||
                    !BigEndian.IsRangeWithin(position, unitSize, source.Length))
                {
                    throw new InvalidDataException($"'{name}': repeat run overruns scanline {row}.");
                }

                var unit = source.Slice(position, unitSize);
                position += unitSize;
                for (var i = 0; i < count; i++)
                {
                    unit.CopyTo(destination[written..]);
                    written += unitSize;
                }
            }
        }
    }

    private static byte[][] ReadPalette(
        ReadOnlySpan<byte> payload, ref int position, string name, out string kind, out int entries)
    {
        var magic = BigEndian.Tag(payload, position);
        position += 4;

        if (magic is not ("OmPa" or "OPa2"))
        {
            throw new InvalidDataException($"'{name}': unknown palette magic '{magic}'.");
        }

        kind = magic;

        _ = Omt.OmtFile.ReadOmString(payload, ref position); // description
        var entryCount = (int)BigEndian.U32(payload, position);
        entries = entryCount;
        position += 4;

        if (entryCount < 0 || !BigEndian.IsRangeWithin(position, (long)entryCount * 6, payload.Length))
        {
            throw new InvalidDataException($"'{name}': palette of {entryCount} entries does not fit.");
        }

        var palette = new byte[Math.Max(entryCount, 256)][];
        for (var i = 0; i < palette.Length; i++)
        {
            palette[i] = [0, 0, 0];
        }

        for (var i = 0; i < entryCount; i++)
        {
            // Channels are 16-bit; the high byte is the 8-bit value.
            palette[i] =
            [
                (byte)(BigEndian.U16(payload, position) >> 8),
                (byte)(BigEndian.U16(payload, position + 2) >> 8),
                (byte)(BigEndian.U16(payload, position + 4) >> 8),
            ];
            position += 6;
        }

        if (magic == "OPa2")
        {
            position += 16 * 16 * 16; // inverse-lookup cube, unused when decoding
        }

        // Degenerate palettes are overridden to white/black by the reference reader.
        if (entryCount <= 2)
        {
            palette[0] = [0xFF, 0xFF, 0xFF];
            palette[1] = [0x00, 0x00, 0x00];
        }

        return palette;
    }

    private static uint ResolveLegacyTransparency(
        int depth, byte[][]? palette, ushort red, ushort green, ushort blue)
    {
        switch (depth)
        {
            case 1 or 4 or 8 when palette is not null:
                for (var i = 0; i < palette.Length; i++)
                {
                    if (palette[i][0] == (byte)(red >> 8) &&
                        palette[i][1] == (byte)(green >> 8) &&
                        palette[i][2] == (byte)(blue >> 8))
                    {
                        return (uint)i;
                    }
                }

                return NoTransparency;

            case 16:
                return (uint)((((red >> 11) & 0x1F) << 10) | (((green >> 11) & 0x1F) << 5) | ((blue >> 11) & 0x1F));

            case 32:
                return (uint)((((red >> 8) & 0xFF) << 16) | (((green >> 8) & 0xFF) << 8) | ((blue >> 8) & 0xFF));

            default:
                return NoTransparency;
        }
    }

    private static byte[] ToRgba(
        ReadOnlySpan<byte> surface, int width, int height, int depth, int rowBytes,
        byte[][]? palette, bool doTransparent, uint transparent, string name)
    {
        var rgba = new byte[width * height * 4];
        var output = 0;

        for (var y = 0; y < height; y++)
        {
            var row = surface.Slice(y * rowBytes, rowBytes);
            for (var x = 0; x < width; x++, output += 4)
            {
                uint value;
                byte r, g, b;

                switch (depth)
                {
                    case 32:
                        // Stored big-endian as 00 RR GG BB.
                        value = BigEndian.U32(row, x * 4);
                        r = (byte)((value >> 16) & 0xFF);
                        g = (byte)((value >> 8) & 0xFF);
                        b = (byte)(value & 0xFF);
                        break;

                    case 16:
                        value = BigEndian.U16(row, x * 2);
                        r = (byte)(((value >> 10) & 0x1F) << 3);
                        g = (byte)(((value >> 5) & 0x1F) << 3);
                        b = (byte)((value & 0x1F) << 3);
                        break;

                    case 8:
                        value = row[x];
                        (r, g, b) = LookUp(palette, value);
                        break;

                    case 4:
                        value = (uint)((x & 1) != 0 ? row[x >> 1] >> 4 : row[x >> 1]) & 0xF;
                        (r, g, b) = LookUp(palette, value);
                        break;

                    case 1:
                        value = (uint)(row[x >> 3] >> (7 - (x & 7))) & 1;
                        (r, g, b) = LookUp(palette, value);
                        break;

                    default:
                        throw new InvalidDataException($"'{name}': unsupported canvas depth {depth}.");
                }

                rgba[output] = r;
                rgba[output + 1] = g;
                rgba[output + 2] = b;
                rgba[output + 3] = (byte)(doTransparent && value == transparent ? 0x00 : 0xFF);
            }
        }

        return rgba;
    }

    private static (byte R, byte G, byte B) LookUp(byte[][]? palette, uint index)
    {
        if (palette is null || index >= (uint)palette.Length)
        {
            var grey = (byte)index;
            return (grey, grey, grey);
        }

        var entry = palette[index];
        return (entry[0], entry[1], entry[2]);
    }
}

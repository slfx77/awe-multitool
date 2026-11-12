using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Decoder for Open Media Toolkit canvas chunks — the <c>Canv</c> payloads inside <c>.omt</c> files,
///     identified by an <c>OmCv</c> or <c>OmMC</c> magic.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/omt-canvas.md</c>.</para>
///     <para>
///         Two details are easy to get wrong. Booleans are stored as 16-bit values, not bytes, so reading them
///         as bytes shifts every subsequent field. And while the header and pixels are big-endian, the RLE
///         control words are read <em>little-endian</em> and truncated to a signed 16-bit value regardless of
///         the unit size.
///     </para>
///     <para>Decoding retains the final RGBA image and one unpacked scanline, not a second full source-pixel surface.
///     The existing signed 16-bit stride bounds the reusable scanline to 32,767 bytes. Caller preview admission remains separate.</para>
/// </remarks>
public static class OmCvDecoder
{
    private const uint NoTransparency = 0xFFFFFFFF;

    /// <summary>Recognizes either supported canvas signature without decoding its contents.</summary>
    public static bool IsCanvas(ReadOnlySpan<byte> payload)
    {
        return BigEndian.TagEquals(payload, 0, "OmCv") || BigEndian.TagEquals(payload, 0, "OmMC");
    }

    /// <summary>Decodes a canvas payload to RGBA.</summary>
    /// <param name="payload">The chunk payload, starting at the <c>OmCv</c> magic.</param>
    /// <param name="name">Chunk name, used only in error messages.</param>
    public static CanvasImage Decode(ReadOnlySpan<byte> payload, string name = "canvas")
    {
        return Decode(payload, name, out _);
    }

    /// <summary>
    ///     Decodes a canvas and reports how many bytes it consumed.
    /// </summary>
    /// <param name="consumed">
    ///     Length of the canvas within <paramref name="payload" />. For a chunk read from the directory this
    ///     equals the chunk size; the carver relies on it to bound a canvas recovered from free space, where
    ///     no directory entry states the length.
    /// </param>
    public static CanvasImage Decode(ReadOnlySpan<byte> payload, string name, out int consumed) =>
        Decode(new BorrowedBinaryReader(payload), name, out consumed);

    /// <summary>Decodes from the current position of a borrowed readable, seekable stream.</summary>
    /// <param name="stream">The payload beginning at the canvas signature; the stream stays open and its position is restored.</param>
    /// <param name="name">The chunk name used in malformed-input diagnostics.</param>
    /// <param name="consumed">The encoded canvas length, excluding any trailing bytes.</param>
    /// <param name="cancellationToken">Cancels reads, scanline decoding, palette preparation, and pixel conversion.</param>
    /// <returns>The decoded RGBA image.</returns>
    /// <exception cref="InvalidDataException">The canvas declares an invalid header or packed pixel run.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels decoding.</exception>
    public static CanvasImage Decode(
        Stream stream, string name, out int consumed, CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        try
        {
            return Decode(reader, name, out consumed);
        }
        finally
        {
            stream.Position = position;
        }
    }

    /// <summary>Decodes one borrowed canvas into final RGBA through one reusable source scanline.</summary>
    /// <param name="payload">The bounded canvas candidate, optionally followed by unrelated data.</param>
    /// <param name="name">The chunk name used in malformed-input diagnostics.</param>
    /// <param name="consumed">The actual bytes consumed by the header and packed scanlines.</param>
    /// <param name="beforePixels">Optional owner admission over the parsed header, before allocating scanline/RGBA buffers.</param>
    /// <returns>The decoded RGBA image.</returns>
    internal static CanvasImage Decode(BorrowedBinaryReader payload, string name, out int consumed,
        Action<CanvasInfo>? beforePixels = null)
    {
        var magic = ReadTag(payload, 0);
        if (magic is not ("OmCv" or "OmMC"))
            throw new InvalidDataException($"'{name}': expected an 'OmCv' or 'OmMC' canvas, found '{magic}'.");

        var header = ReadHeader(payload, name, beforePixels: beforePixels);
        var p = header.Length;
        var height = header.Height;
        var rowBytes = header.RowBytes;

        payload.CheckCancellation();
        var row = new byte[rowBytes];
        var rgba = new byte[checked(header.Width * height * 4)];
        var rgbaRowBytes = checked(header.Width * 4);
        for (var y = 0; y < height; y++)
        {
            payload.CheckCancellation();
            if (!BigEndian.IsRangeWithin(p, 2, payload.Length))
            {
                throw new InvalidDataException($"'{name}': scanline {y} header runs past the end of the chunk.");
            }

            int packedBytes = (short)ReadUInt16(payload, p);
            p += 2;
            // Preserve each original surface row's zero-initialized tail when stride is not a whole packed unit.
            row.AsSpan().Clear();
            UnpackScanline(payload, ref p, packedBytes, row, header.UnitSize, name, y);
            ConvertRowToRgba(row, rgba.AsSpan(y * rgbaRowBytes, rgbaRowBytes), header.Width, header.Depth,
                header.Palette, header.DoTransparent, header.Transparent, name, payload);
        }

        payload.CheckCancellation();
        consumed = p;
        return new CanvasImage(header.Width, height, header.Depth, rgba)
        {
            SourcePalette = CreateSourcePalette(header, magic, payload)
        };
    }

    /// <summary>Reads declared dimensions and storage metadata without unpacking pixels or allocating a palette.</summary>
    /// <param name="payload">The borrowed canvas payload.</param>
    /// <param name="info">The declared header facts, or null when the header is malformed.</param>
    /// <returns>Whether the header and its declared palette and pixel-buffer extents are valid.</returns>
    public static bool TryReadInfo(ReadOnlySpan<byte> payload, out CanvasInfo info) =>
        TryReadInfo(new BorrowedBinaryReader(payload), out info);

    /// <summary>Reads canvas metadata through bounded reads of a borrowed seekable stream.</summary>
    /// <param name="stream">The payload at its current position; the incoming position is restored and ownership remains with the caller.</param>
    /// <param name="info">The declared header facts, or null when the header is malformed or truncated.</param>
    /// <param name="cancellationToken">Cancels metadata reads; cancellation is propagated instead of reported as an invalid canvas.</param>
    /// <returns>Whether the declared header and its extents are valid; pixels are not decoded.</returns>
    public static bool TryReadInfo(Stream stream, out CanvasInfo info,
        CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var incomingPosition = stream.Position;
        try { return TryReadInfo(reader, out info); }
        finally { stream.Position = incomingPosition; }
    }

    /// <summary>Probes the same header parser used for decoding without materializing palette colors or pixel data.</summary>
    /// <param name="payload">The bounded candidate whose offsets and cancellation belong to its caller.</param>
    /// <param name="info">The declared metadata, or null for malformed or truncated input.</param>
    /// <returns>Whether metadata can be read without validating packed pixel runs.</returns>
    internal static bool TryReadInfo(BorrowedBinaryReader payload, out CanvasInfo info)
    {
        payload.CheckCancellation();
        info = null!;
        if (payload.Length < 4) return false;
        try
        {
            if (ReadTag(payload, 0) is not ("OmCv" or "OmMC")) return false;
            var header = ReadHeader(payload, "canvas", materializePalette: false);
            info = Describe(header);
            payload.CheckCancellation();
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException
                                       or IndexOutOfRangeException or EndOfStreamException)
        {
            info = null!;
            return false;
        }
    }

    /// <summary>Shares header facts between metadata probing and allocation admission without reparsing bytes.</summary>
    private static CanvasInfo Describe(Header header) => new(header.Width, header.Height, header.Depth,
        header.DoTransparent ? TransparencyKind.ColorKey : TransparencyKind.None,
        new OmtCanvasInfo(header.RowBytes, header.Version, header.UnitSize, header.PaletteKind, header.PaletteEntries));

    /// <summary>Reads the bounded header and validates the declared palette and pixel-buffer extents.</summary>
    /// <param name="payload">The bounded borrowed canvas.</param>
    /// <param name="name">The name used for malformed-input diagnostics.</param>
    /// <param name="materializePalette">Whether decoding needs palette colors and a resolved legacy transparency key.</param>
    /// <param name="beforePixels">Optional admission after complete metadata validation and before palette or pixel allocation.</param>
    /// <returns>Header facts and, only for decoding, retained palette colors.</returns>
    private static Header ReadHeader(BorrowedBinaryReader payload, string name, bool materializePalette = true,
        Action<CanvasInfo>? beforePixels = null)
    {
        var p = 4;
        p += 4; // attr — read and discarded by the reference reader

        if (ReadTag(payload, p) != "OmGW")
        {
            throw new InvalidDataException(
                $"'{name}': expected an 'OmGW' graphics header, found '{ReadTag(payload, p)}'.");
        }

        p += 4;
        var header = new Header
        {
            Width = (short)ReadUInt16(payload, p),
            Height = (short)ReadUInt16(payload, p + 2),
            Depth = (short)ReadUInt16(payload, p + 4)
        };
        p += 6;

        Span<byte> modes = stackalloc byte[2];
        payload.Read(p, modes);
        int compression = (sbyte)modes[0];
        header.Version = (sbyte)modes[1];
        p += 2;

        header.RowBytes = (short)ReadUInt16(payload, p);
        p += 2;

        header.DoTransparent = (short)ReadUInt16(payload, p) != 0;
        p += 2;

        header.Transparent = NoTransparency;
        ushort transparentRed = 0, transparentGreen = 0, transparentBlue = 0;
        if (header.Version == 0)
        {
            transparentRed = ReadUInt16(payload, p);
            transparentGreen = ReadUInt16(payload, p + 2);
            transparentBlue = ReadUInt16(payload, p + 4);
            p += 6;
        }
        else if (header.DoTransparent)
        {
            header.Transparent = ReadUInt32(payload, p);
            p += 4;
        }

        var doPalette = (short)ReadUInt16(payload, p) != 0;
        p += 2;
        var paletteOffset = p;

        if (doPalette)
        {
            header.Palette = ReadPalette(payload, ref p, name, materializePalette && beforePixels is null, out var kind, out var entries,
                out var originalColors);
            header.PaletteKind = kind;
            header.PaletteEntries = entries;
            header.OriginalColors = originalColors;
        }

        if (materializePalette && beforePixels is null && header.Version == 0 && header.DoTransparent)
        {
            header.Transparent = ResolveLegacyTransparency(
                header.Depth, header.Palette, transparentRed, transparentGreen, transparentBlue, payload);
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
                $"'{name}': unknown RLE pack mode {compression}; expected 0, 1 or 2.")
        };

        var bufferSize = (int)ReadUInt32(payload, p);
        p += 4;
        if (!BigEndian.IsRangeWithin(p, bufferSize, payload.Length))
        {
            throw new InvalidDataException(
                $"'{name}': pixel buffer of {bufferSize} bytes at {p} overruns the {payload.Length}-byte chunk.");
        }

        header.Length = p;
        if (beforePixels is not null)
        {
            payload.CheckCancellation();
            beforePixels(Describe(header));
            payload.CheckCancellation();
            if (doPalette && materializePalette)
            {
                // Only palette bytes are reread; its allocation bounds must match the admitted metadata.
                var paletteEnd = paletteOffset;
                header.Palette = ReadPalette(payload, ref paletteEnd, name, true, out _, out _,
                    out var originalColors, header.PaletteKind, header.PaletteEntries);
                header.OriginalColors = originalColors;
            }
            if (materializePalette && header.Version == 0 && header.DoTransparent)
                header.Transparent = ResolveLegacyTransparency(
                    header.Depth, header.Palette, transparentRed, transparentGreen, transparentBlue, payload);
        }
        return header;
    }

    /// <summary>
    ///     PackBits over units of <paramref name="unitSize" /> bytes. A non-negative control word means a
    ///     literal run of <c>n + 1</c> units; a negative one other than -128 means <c>-n + 1</c> repeats of
    ///     the following unit; -128 is a no-op filler.
    /// </summary>
    private static void UnpackScanline(
        BorrowedBinaryReader source, ref int position, int packedBytes, Span<byte> destination,
        int unitSize, string name, int row)
    {
        var sourceUnits = packedBytes / unitSize;
        var destinationUnits = destination.Length / unitSize;
        var written = 0;
        Span<byte> unitBuffer = stackalloc byte[4];
        var unit = unitBuffer[..unitSize];

        while (destinationUnits > 0)
        {
            if (--sourceUnits < 0 || !BigEndian.IsRangeWithin(position, unitSize, source.Length))
            {
                throw new InvalidDataException($"'{name}': scanline {row} ran out of packed data.");
            }

            // Control words are little-endian and truncated to a signed 16-bit value regardless of
            // unit size; for 4-byte units only the low two bytes participate.
            source.Read(position, unit);
            var control = unitSize == 1
                ? (sbyte)unit[0]
                : (short)(unit[0] | (unit[1] << 8));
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

                source.Read(position, destination.Slice(written, count * unitSize));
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

                source.Read(position, unit);
                position += unitSize;
                for (var i = 0; i < count; i++)
                {
                    unit.CopyTo(destination[written..]);
                    written += unitSize;
                }
            }
        }
    }

    /// <summary>Validates palette storage and optionally reads colors without retaining its description or inverse-lookup cube.</summary>
    /// <param name="payload">The bounded canvas candidate.</param>
    /// <param name="position">The cursor advanced past the complete declared palette.</param>
    /// <param name="name">The name used in malformed-input diagnostics.</param>
    /// <param name="materialize">Whether to allocate and read colors for pixel decoding.</param>
    /// <param name="kind">The original OmPa or OPa2 signature.</param>
    /// <param name="entries">The declared number of colors before the legacy white/black override.</param>
    /// <param name="originalColors">Owned original color-table bytes within the shared palette entry bound, excluding descriptions and inverse tables.</param>
    /// <param name="expectedKind">An admitted palette signature, or null for the unchanged ordinary decode path.</param>
    /// <param name="expectedEntries">The admitted number of palette colors when a signature is supplied.</param>
    /// <returns>Colors when requested, or null for metadata-only callers.</returns>
    private static byte[][]? ReadPalette(
        BorrowedBinaryReader payload, ref int position, string name, bool materialize, out string kind, out int entries,
        out byte[]? originalColors, string? expectedKind = null, int expectedEntries = 0)
    {
        originalColors = null;
        var magic = ReadTag(payload, position);
        position += 4;

        if (magic is not ("OmPa" or "OPa2"))
        {
            throw new InvalidDataException($"'{name}': unknown palette magic '{magic}'.");
        }

        kind = magic;

        _ = OmtFile.ReadOmString(payload, ref position, decodeText: false);
        var entryCount = (int)ReadUInt32(payload, position);
        entries = entryCount;
        position += 4;

        if (entryCount < 0 || !BigEndian.IsRangeWithin(position, (long)entryCount * 6, payload.Length))
        {
            throw new InvalidDataException($"'{name}': palette of {entryCount} entries does not fit.");
        }
        if (expectedKind is not null && (magic != expectedKind || entryCount != expectedEntries))
            throw new IOException("The selected canvas palette changed after memory admission.");

        payload.CheckCancellation();
        if (!materialize)
        {
            position = checked(position + checked(entryCount * 6));
            if (magic == "OPa2") position = checked(position + 16 * 16 * 16);
            return null;
        }

        var palette = new byte[Math.Max(entryCount, 256)][];
        for (var i = 0; i < palette.Length; i++)
        {
            payload.CheckCancellation();
            palette[i] = [0, 0, 0];
        }

        if (entryCount <= ScenePalette.MaximumEntries)
            originalColors = new byte[checked(entryCount * 6)];
        Span<byte> color = stackalloc byte[6];
        for (var i = 0; i < entryCount; i++)
        {
            payload.CheckCancellation();
            payload.Read(position, color);
            // Preserve the same original bytes used for high-byte expansion, before effective-color overrides.
            palette[i] = [color[0], color[2], color[4]];
            if (originalColors is not null) color.CopyTo(originalColors.AsSpan(i * 6, 6));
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

    /// <summary>Snapshots the bounded original table without confusing source colors with decoder-effective overrides.</summary>
    /// <param name="header">The parsed header and resolved pixel transparency; source bytes exclude descriptions and inverse tables.</param>
    /// <param name="canvasKind">The original OmCv or OmMC signature, independent of the diagnostic display name.</param>
    /// <param name="payload">The borrowed reader used only to observe cancellation.</param>
    /// <returns>The immutable source palette, or null when absent or above the shared entry bound.</returns>
    /// <remarks>Color-table entries remain opaque. Separate indices describe only existing, addressable source entries.</remarks>
    private static ScenePalette? CreateSourcePalette(Header header, string canvasKind, BorrowedBinaryReader payload)
    {
        if (header.OriginalColors is not { } original) return null;
        payload.CheckCancellation();
        var entries = new ScenePaletteEntry[header.PaletteEntries];
        for (var i = 0; i < entries.Length; i++)
        {
            payload.CheckCancellation();
            var offset = i * 6;
            entries[i] = new ScenePaletteEntry(original[offset], original[offset + 2], original[offset + 4], 255);
        }

        const string expansionEvidence = "OmPa/OPa2 color entries contain big-endian 16-bit R, G and B. " +
            "The decoder expands each component's high byte and retains source entries as opaque RGBA. " +
            "Encoding is Unknown because the shared encoding enum has no RGB16 big-endian member. " +
            "Original bytes contain only the six-byte color entries; the description and OPa2 inverse cube are excluded. " +
            "Reference interpretation: docs/formats/omt-canvas.md and OmCvDecoder.ReadPalette.";
        var evidence = header.PaletteEntries <= 2
            ? expansionEvidence + " For pixel decoding only, tables with at most two entries are overridden to white at index 0 " +
                "and black at index 1; the source entries retained here are not overridden."
            : expansionEvidence;
        ScenePaletteRule? transparencyRule = null;
        int[] transparentIndices = [];
        if (header.DoTransparent && header.Depth is 1 or 4 or 8)
        {
            var addressableEntries = Math.Min(entries.Length, 1 << header.Depth);
            if (header.Transparent < addressableEntries) transparentIndices = [(int)header.Transparent];
            transparencyRule = header.Version == 0
                ? new ScenePaletteRule("omt.palette.legacy-rgb-first-effective-match", SceneValueProvenance.ReverseEngineered,
                    "Version-zero RGB color keys use their component high bytes and select only the first matching " +
                    "decoder-effective palette entry, after the at-most-two-entry white/black override and black padding. " +
                    "Only a match within the original table and the pixel depth's addressable domain is retained as a source index. " +
                    "Empty indices mean no such source entry; source RGBA alpha remains opaque.")
                : new ScenePaletteRule("omt.palette.stored-pixel-index", SceneValueProvenance.ReverseEngineered,
                    "The stored nonzero-version color key is compared with the source pixel index. " +
                    "Only a key within the original table and the pixel depth's addressable domain is retained as a source index. " +
                    "Empty indices mean no such source entry; source RGBA alpha remains opaque.");
        }

        var palette = new ScenePalette(header.PaletteKind, ScenePaletteEncoding.Unknown, canvasKind, original,
            entries, new ScenePaletteRule("omt.palette.rgb16be.high-byte", SceneValueProvenance.ReverseEngineered, evidence),
            transparentIndices: transparentIndices, transparencyRule: transparencyRule);
        payload.CheckCancellation();
        return palette;
    }

    /// <summary>Resolves the version-zero RGB key to the source pixel or palette representation.</summary>
    private static uint ResolveLegacyTransparency(
        int depth, byte[][]? palette, ushort red, ushort green, ushort blue, BorrowedBinaryReader payload)
    {
        switch (depth)
        {
            case 1 or 4 or 8 when palette is not null:
                for (var i = 0; i < palette.Length; i++)
                {
                    payload.CheckCancellation();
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

    /// <summary>Converts one unpacked scanline directly into its final RGBA row, retaining palette and color-key rules.</summary>
    /// <param name="row">The complete unpacked source stride, including original zero padding.</param>
    /// <param name="rgba">The exact width-times-four destination slice in the privately owned final image.</param>
    /// <param name="width">The original declared pixel width.</param>
    /// <param name="depth">The original source depth; unsupported depths retain their decoder failure.</param>
    /// <param name="palette">The original resolved palette, or null for grayscale fallback.</param>
    /// <param name="doTransparent">Whether the source enables its color key.</param>
    /// <param name="transparent">The original or version-zero resolved source-pixel key.</param>
    /// <param name="name">The original diagnostic name.</param>
    /// <param name="payload">The borrowed reader supplying the unchanged cancellation lifetime.</param>
    private static void ConvertRowToRgba(
        ReadOnlySpan<byte> row, Span<byte> rgba, int width, int depth,
        byte[][]? palette, bool doTransparent, uint transparent, string name, BorrowedBinaryReader payload)
    {
        payload.CheckCancellation();
        var output = 0;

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

    /// <summary>Resolves a palette entry, retaining the grayscale fallback for missing entries.</summary>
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

    /// <summary>Reads a single big-endian 16-bit field through a fixed-size buffer.</summary>
    private static ushort ReadUInt16(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[2];
        payload.Read(offset, bytes);
        return BigEndian.U16(bytes, 0);
    }

    /// <summary>Reads a single big-endian 32-bit field through a fixed-size buffer.</summary>
    private static uint ReadUInt32(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        payload.Read(offset, bytes);
        return BigEndian.U32(bytes, 0);
    }

    /// <summary>Reads a four-byte format tag without buffering the rest of the candidate.</summary>
    private static string ReadTag(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        payload.Read(offset, bytes);
        return BigEndian.Tag(bytes, 0);
    }

    /// <summary>Everything the header states, plus where the pixel buffer begins.</summary>
    private sealed class Header
    {
        public int Depth;
        public bool DoTransparent;
        public int Height;

        /// <summary>Offset of the first scanline, i.e. the header's own length.</summary>
        public int Length;

        public byte[][]? Palette;
        /// <summary>Bounded original six-byte color entries before decoder-effective overrides.</summary>
        public byte[]? OriginalColors;
        public int PaletteEntries;
        public string PaletteKind = "none";
        public int RowBytes;
        public uint Transparent;
        public int UnitSize;
        public int Version;
        public int Width;
    }
}

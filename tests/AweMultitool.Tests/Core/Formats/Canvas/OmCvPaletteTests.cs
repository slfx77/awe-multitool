using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Separates original palette bytes and colors from decoder-effective pixels and transparency.</summary>
public sealed class OmCvPaletteTests
{
    /// <summary>Both source encodings preserve order, duplicate colors, low component bytes and independent ownership.</summary>
    /// <param name="kind">The original palette signature, including the optional inverse cube.</param>
    [Theory]
    [InlineData("OmPa")]
    [InlineData("OPa2")]
    public void OriginalColorsAndBytesRemainOwnedInSourceOrder(string kind)
    {
        byte[] original = [0x12, 0x34, 0x56, 0x78, 0x9a, 0xbc,
            0x22, 0x11, 0x44, 0x33, 0x66, 0x55,
            0x12, 0x34, 0x56, 0x78, 0x9a, 0xbc];
        var fixture = CreateCanvas(kind, original, [2, 1, 0]);

        var image = OmCvDecoder.Decode(fixture.Payload);
        var palette = Assert.IsType<ScenePalette>(image.SourcePalette);
        fixture.Payload.AsSpan(fixture.ColorOffset, original.Length).Fill(0xff);

        Assert.Equal(kind, palette.Name);
        Assert.Equal("OmCv", palette.Container);
        Assert.Equal(ScenePaletteEncoding.Unknown, palette.Encoding);
        Assert.Equal("omt.palette.rgb16be.high-byte", palette.ExpansionRule.Id);
        Assert.Equal(SceneValueProvenance.ReverseEngineered, palette.ExpansionRule.Provenance);
        Assert.Equal(original, palette.CopyOriginalContent());
        ScenePaletteEntry[] expected = [new(0x12, 0x56, 0x9a, 255), new(0x22, 0x44, 0x66, 255), new(0x12, 0x56, 0x9a, 255)];
        Assert.Equal(expected, palette.Entries);
        Assert.Empty(palette.TransparentIndices);
        Assert.Null(palette.TransparencyRule);
        Assert.Empty(palette.AuxiliaryTables);
        Assert.Null(palette.Location);
        byte[] expectedPixels = [0x12, 0x56, 0x9a, 255, 0x22, 0x44, 0x66, 255, 0x12, 0x56, 0x9a, 255];
        Assert.Equal(expectedPixels, image.Rgba);
        var borrowedCopy = palette.CopyOriginalContent();
        borrowedCopy.AsSpan().Clear();
        Assert.Equal(original, palette.CopyOriginalContent());
    }

    /// <summary>RGB matching uses the first effective duplicate while stored index keys identify their exact occurrence.</summary>
    /// <param name="version">Zero stores an RGB key; one stores the original pixel index.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TransparencyDoesNotRewriteSourceColorsOrAllDuplicateOccurrences(int version)
    {
        byte[] colors = [0x12, 0x01, 0x34, 0x02, 0x56, 0x03,
            0x12, 0xfe, 0x34, 0xfd, 0x56, 0xfc, 0xab, 0, 0xcd, 0, 0xef, 0];
        byte[] rgbKey = [0x12, 0xaa, 0x34, 0xbb, 0x56, 0xcc];
        var fixture = CreateCanvas("OmPa", colors, [0, 1, 2], version, transparent: true,
            pixelKey: 1, rgbKey: rgbKey);

        var image = OmCvDecoder.Decode(fixture.Payload);
        var palette = Assert.IsType<ScenePalette>(image.SourcePalette);

        Assert.Equal(version == 0 ? 0 : 1, Assert.Single(palette.TransparentIndices));
        Assert.Equal(version == 0 ? "omt.palette.legacy-rgb-first-effective-match" : "omt.palette.stored-pixel-index",
            palette.TransparencyRule?.Id);
        Assert.All(palette.Entries, entry => Assert.Equal(255, entry.A));
        Assert.Equal(version == 0 ? 0 : 255, image.Rgba[3]);
        Assert.Equal(version == 0 ? 255 : 0, image.Rgba[7]);
        Assert.Equal(255, image.Rgba[11]);
    }

    /// <summary>Zero-, one- and two-entry tables retain authored colors even when pixel decoding supplies white and black.</summary>
    /// <param name="count">The actual number of entries; no padded entry is invented in the source palette.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyWhiteBlackOverrideRemainsPixelOnly(int count)
    {
        byte[] colors = [0x22, 0x11, 0x44, 0x33, 0x66, 0x55, 0x88, 0x77, 0xaa, 0x99, 0xcc, 0xbb];
        byte[] rgbKey = [255, 255, 255, 255, 255, 255];
        var fixture = CreateCanvas("OPa2", colors[..(count * 6)], [0, 1], version: 0,
            transparent: true, rgbKey: rgbKey);

        var image = OmCvDecoder.Decode(fixture.Payload);
        var palette = Assert.IsType<ScenePalette>(image.SourcePalette);

        Assert.Equal(count, palette.Entries.Count);
        Assert.Equal(colors[..(count * 6)], palette.CopyOriginalContent());
        if (count > 0)
        {
            Assert.Equal(new ScenePaletteEntry(0x22, 0x44, 0x66, 255), palette.Entries[0]);
            Assert.Equal(0, Assert.Single(palette.TransparentIndices));
        }
        else Assert.Empty(palette.TransparentIndices);
        Assert.Contains("white at index 0", palette.ExpansionRule.Evidence, StringComparison.Ordinal);
        Assert.Contains("after the at-most-two-entry white/black override", palette.TransparencyRule?.Evidence,
            StringComparison.Ordinal);
        byte[] expectedPixels = [255, 255, 255, 0, 0, 0, 0, 255];
        Assert.Equal(expectedPixels, image.Rgba);
    }

    /// <summary>A match in decoder padding must not claim that an original color-table entry was transparent.</summary>
    [Fact]
    public void LegacyPaddingMatchDoesNotInventSourceEntry()
    {
        byte[] colors = [1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0, 7, 0, 8, 0, 9, 0];
        var fixture = CreateCanvas("OmPa", colors, [3], version: 0, transparent: true);

        var image = OmCvDecoder.Decode(fixture.Payload);
        var palette = Assert.IsType<ScenePalette>(image.SourcePalette);

        Assert.Equal(3, palette.Entries.Count);
        Assert.Empty(palette.TransparentIndices);
        Assert.NotNull(palette.TransparencyRule);
        byte[] expectedPixels = [0, 0, 0, 0];
        Assert.Equal(expectedPixels, image.Rgba);
    }

    /// <summary>A stored key outside an eight-bit pixel's addressable domain cannot declare a transparent source entry.</summary>
    [Fact]
    public void UnaddressableStoredKeyDoesNotDeclareTransparency()
    {
        var colors = new byte[257 * 6];
        var fixture = CreateCanvas("OmPa", colors, [0], transparent: true, pixelKey: 256);

        var image = OmCvDecoder.Decode(fixture.Payload);
        var palette = Assert.IsType<ScenePalette>(image.SourcePalette);

        Assert.Equal(257, palette.Entries.Count);
        Assert.Empty(palette.TransparentIndices);
        Assert.NotNull(palette.TransparencyRule);
        Assert.Equal(255, image.Rgba[3]);
    }

    /// <summary>The optional inspection limit never truncates the source table or changes existing decoder pixels.</summary>
    [Theory]
    [InlineData(ScenePalette.MaximumEntries, true)]
    [InlineData(ScenePalette.MaximumEntries + 1, false)]
    public void RetentionBoundDoesNotChangePixelDecoding(int count, bool retained)
    {
        var colors = new byte[count * 6];
        byte[] first = [0x23, 0xaa, 0x45, 0xbb, 0x67, 0xcc];
        first.CopyTo(colors, 0);
        var fixture = CreateCanvas("OmPa", colors, [0]);

        var image = OmCvDecoder.Decode(fixture.Payload);

        byte[] expectedPixels = [0x23, 0x45, 0x67, 255];
        Assert.Equal(expectedPixels, image.Rgba);
        Assert.Equal(retained, image.SourcePalette is not null);
        if (retained) Assert.Equal(count, image.SourcePalette!.Entries.Count);
        Assert.True(OmCvDecoder.TryReadInfo(fixture.Payload, out var metadata));
        Assert.Equal(count, metadata.Omt?.PaletteEntries);
    }

    /// <summary>Cancellation during a table read publishes no partial palette and restores the borrowed cursor.</summary>
    [Fact]
    public void PaletteReadCancellationRestoresBorrowedOrigin()
    {
        byte[] colors = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18];
        var fixture = CreateCanvas("OPa2", colors, [0, 1, 2]);
        const int origin = 11;
        var container = new byte[fixture.Payload.Length + origin];
        fixture.Payload.CopyTo(container, origin);
        using var cancellation = new CancellationTokenSource();
        using var stream = new PaletteCancelStream(container, origin + fixture.ColorOffset, cancellation) { Position = origin };

        Assert.Throws<OperationCanceledException>(() => OmCvDecoder.Decode(stream, "palette cancellation", out _, cancellation.Token));

        Assert.Equal(origin, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Writes one literal indexed scanline with the original palette bytes and version-specific transparency fields.</summary>
    /// <param name="kind">OmPa or OPa2, the latter carrying a skipped 4096-byte inverse cube.</param>
    /// <param name="colors">Exact six-byte RGB16 big-endian entries, preserving low bytes and duplicates.</param>
    /// <param name="pixels">One to 128 original eight-bit indices.</param>
    /// <param name="version">Zero for RGB-key storage or one for optional pixel-index storage.</param>
    /// <param name="transparent">Whether the original header enables color-key transparency.</param>
    /// <param name="pixelKey">The version-one index, which may lie outside the source table.</param>
    /// <param name="rgbKey">The exact version-zero RGB16 key, defaulting to black.</param>
    /// <returns>The encoded canvas and its first original color-entry offset.</returns>
    internal static (byte[] Payload, int ColorOffset) CreateCanvas(string kind, byte[] colors, byte[] pixels,
        int version = 1, bool transparent = false, uint pixelKey = 0, byte[]? rgbKey = null)
    {
        var transparencyBytes = version == 0 ? 6 : 0;
        if (version != 0 && transparent) transparencyBytes = 4;
        var paletteOffset = 26 + transparencyBytes;
        var colorOffset = paletteOffset + 4 + 1 + 4;
        var bufferOffset = colorOffset + colors.Length + (kind == "OPa2" ? 4096 : 0);
        var packedLength = pixels.Length + 1;
        var payload = new byte[bufferOffset + 4 + 2 + packedLength];
        "OmCv"u8.CopyTo(payload);
        "OmGW"u8.CopyTo(payload.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), checked((short)pixels.Length));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(16), 8);
        payload[19] = checked((byte)version);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), checked((short)pixels.Length));
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(22), transparent ? (short)1 : (short)0);
        if (version == 0 && rgbKey is not null) rgbKey.CopyTo(payload, 24);
        if (version != 0 && transparent) BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(24), pixelKey);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(paletteOffset - 2), 1);
        System.Text.Encoding.ASCII.GetBytes(kind).CopyTo(payload, paletteOffset);
        BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(colorOffset - 4), colors.Length / 6);
        colors.CopyTo(payload, colorOffset);
        BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(bufferOffset), packedLength + 2);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(bufferOffset + 4), checked((short)packedLength));
        payload[bufferOffset + 6] = checked((byte)(pixels.Length - 1));
        pixels.CopyTo(payload, bufferOffset + 7);
        return (payload, colorOffset);
    }

    /// <summary>Cancels after a real palette-color read while leaving borrowed stream ownership with the test.</summary>
    /// <param name="bytes">The entire fixture including its prefix.</param>
    /// <param name="colorOffset">The absolute position of the first source entry.</param>
    /// <param name="cancellation">The decoder's caller-owned cancellation source.</param>
    private sealed class PaletteCancelStream(byte[] bytes, int colorOffset, CancellationTokenSource cancellation)
        : MemoryStream(bytes)
    {
        /// <summary>Reads normally and cancels only after the decoder has reached original palette content.</summary>
        /// <param name="buffer">The decoder's bounded destination.</param>
        /// <returns>The number of bytes read before cancellation becomes observable.</returns>
        public override int Read(Span<byte> buffer)
        {
            var start = Position;
            var read = base.Read(buffer);
            if (start >= colorOffset) cancellation.Cancel();
            return read;
        }
    }
}

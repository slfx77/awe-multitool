// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises encoded-only OMT inspection and explicitly derived PNG preparation through actual canvas payloads.</summary>
public sealed class OmtModelCanvasTests
{
    /// <summary>Both signatures and admitted revisions retain their source bytes and unknown color metadata without a PNG.</summary>
    [Theory]
    [InlineData("OmCv", 0)]
    [InlineData("OmCv", 1)]
    [InlineData("OmMC", 0)]
    [InlineData("OmMC", 1)]
    public void InspectionRetainsOriginalAndRestoresBorrowedPosition(string magic, int version)
    {
        var bytes = Canvas(32, 1, [[0, 0x12, 0x34, 0x56]], magic: magic, version: version);
        using var stream = new MemoryStream([0xee, 0xdd, .. bytes], writable: false);
        stream.Position = 2;
        var location = new SceneSourceLocation("archive/occurrence:7", "canvas:3", 90, bytes.Length);
        var image = OmtModelCanvasBuilder.Read(stream, "duplicate name", location, ModelReadPurpose.Inspection,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, stream.Position);
        Assert.True(stream.CanRead);
        var source = Assert.IsType<SceneImageSource>(image.Source);
        Assert.Same(location, source.Location);
        Assert.Equal(magic, source.Container);
        Assert.Equal(SceneImageOrigin.SourceReference, source.Origin);
        Assert.Equal(bytes, source.Original!.Content.ToArray());
        Assert.NotEmpty(source.Original.Sha256);
        Assert.Null(source.Derivation);
        Assert.Null(source.StandardPayload);
        Assert.Null(source.MissingReason);
        Assert.Equal(1, source.Descriptor.Width);
        Assert.Equal(1, source.Descriptor.Height);
        Assert.Equal(32, source.Descriptor.BitsPerPixel);
        Assert.Equal(SceneTextureChannels.Rgb, source.Descriptor.Channels);
        Assert.Equal(SceneColorSpace.Unknown, source.Descriptor.ColorSpace);
        Assert.Equal(SceneValueProvenance.Unknown, source.Descriptor.ColorSpaceProvenance);
        Assert.Empty(source.Descriptor.MipLevels);
    }

    /// <summary>A framed but corrupt run can be inspected without decoding, while conversion rejects it and restores the stream.</summary>
    [Fact]
    public void InspectionDoesNotDecodeCorruptPixelRuns()
    {
        var bytes = Canvas(32, 1, [[0, 0x12, 0x34, 0x56]]);
        bytes[32] = 127; // A literal count larger than the encoded and output row domains.
        using var stream = new MemoryStream(bytes, writable: false);
        var image = Read(stream, ModelReadPurpose.Inspection);
        Assert.Null(image.Source!.Derivation);
        Assert.Throws<InvalidDataException>(() => Read(stream, ModelReadPurpose.Conversion));
        Assert.Equal(0, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>The writer-selected PNG has correct source colors and binary color-key alpha, with the original still owned separately.</summary>
    [Theory]
    [InlineData(ModelReadPurpose.Conversion)]
    [InlineData(ModelReadPurpose.Preview)]
    public void ConversionCreatesDerivedRgbaWithoutReplacingOriginal(ModelReadPurpose purpose)
    {
        var bytes = Canvas(32, 2, [[0, 0xff, 0, 0xff, 0, 0x12, 0x34, 0x56]], transparent: true, key: 0x00ff00ff);
        using var stream = new MemoryStream(bytes, writable: false);
        var image = Read(stream, purpose);
        var source = image.Source!;
        Assert.Equal(SceneImageOrigin.Derived, source.Origin);
        Assert.Equal(bytes, source.Original!.Content.ToArray());
        Assert.Null(source.StandardPayload);
        var derivation = Assert.IsType<SceneImageDerivation>(source.Derivation);
        Assert.Empty(derivation.InputImageIndices);
        Assert.Equal("png", derivation.Payload!.Container);
        Assert.Equal(32, derivation.Descriptor!.BitsPerPixel);
        Assert.Equal(SceneTextureChannels.Rgba, derivation.Descriptor.Channels);
        Assert.Equal(SceneAlphaMeaning.Straight, derivation.Descriptor.AlphaMeaning);
        Assert.Equal(SceneColorSpace.Unknown, derivation.Descriptor.ColorSpace);
        Assert.Equal("row-major", derivation.Descriptor.Layout);
        Assert.Empty(derivation.Descriptor.MipLevels);
        using var png = SixLabors.ImageSharp.Image.Load<Rgba32>(derivation.Payload.Content);
        Assert.Equal(new Rgba32(255, 0, 255, 0), png[0, 0]);
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56, 255), png[1, 0]);
        using var details = JsonDocument.Parse(derivation.DetailsJson!);
        Assert.False(details.RootElement.GetProperty("losslessSourceEquivalent").GetBoolean());
        Assert.Contains("color key", details.RootElement.GetProperty("alphaRule").GetString(), StringComparison.Ordinal);
        Assert.InRange(details.RootElement.GetProperty("admittedWorkingBytes").GetInt64(), 1, OmtModelCanvasBuilder.MaximumWorkingBytes);
        Assert.Equal(0, stream.Position);
    }

    /// <summary>Palette RGB16 low bytes remain in original bytes and their RGBA8 reduction is disclosed.</summary>
    [Fact]
    public void ConversionRetainsPalettePrecisionEvidence()
    {
        ushort[][] palette = [[0x1234, 0x5678, 0x9abc], [0x1111, 0x2222, 0x3333], [0xff01, 0x8002, 0x4003]];
        var bytes = Canvas(8, 2, [[0, 2]], palette: palette);
        using var stream = new MemoryStream(bytes, writable: false);
        var image = Read(stream, ModelReadPurpose.Conversion);
        Assert.Equal(SceneTextureChannels.Indexed, image.Source!.Descriptor.Channels);
        Assert.Equal(8, image.Source.Descriptor.BitsPerPixel);
        Assert.Equal(bytes, image.Source.Original!.Content.ToArray());
        var derivation = image.Source.Derivation!;
        using var png = SixLabors.ImageSharp.Image.Load<Rgba32>(derivation.Payload!.Content);
        Assert.Equal(new Rgba32(0x12, 0x56, 0x9a, 255), png[0, 0]);
        Assert.Equal(new Rgba32(0xff, 0x80, 0x40, 255), png[1, 0]);
        using var details = JsonDocument.Parse(derivation.DetailsJson!);
        Assert.Equal(3, details.RootElement.GetProperty("paletteEntries").GetInt32());
        Assert.Contains("low bytes omitted", details.RootElement.GetProperty("paletteReduction").GetString(), StringComparison.Ordinal);
    }

    /// <summary>Sixteen-bit expansion uses the existing decoder's five-bit shift, independently of its ignored high bit.</summary>
    [Fact]
    public void SixteenBitPresentationReportsItsExpansion()
    {
        using var stream = new MemoryStream(Canvas(16, 2, [[0x7f, 0xff, 0xff, 0xff]]), writable: false);
        var image = Read(stream, ModelReadPurpose.Conversion);
        using var png = SixLabors.ImageSharp.Image.Load<Rgba32>(image.Source!.Derivation!.Payload!.Content);
        Assert.Equal(new Rgba32(248, 248, 248, 255), png[0, 0]);
        Assert.Equal(png[0, 0], png[1, 0]);
        using var details = JsonDocument.Parse(image.Source.Derivation.DetailsJson!);
        Assert.Contains("shifted left by 3", details.RootElement.GetProperty("sourceColorExpansion").GetString(), StringComparison.Ordinal);
        Assert.Equal(16, image.Source.Descriptor.BitsPerPixel);
    }

    /// <summary>All three pack-unit sizes feed the existing decoder with its little-endian, low-word control convention.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ConversionSupportsDeclaredPackUnits(int packMode)
    {
        using var stream = new MemoryStream(PackedUnitsCanvas(packMode), writable: false);
        var image = Read(stream, ModelReadPurpose.Conversion);
        using var png = SixLabors.ImageSharp.Image.Load<Rgba32>(image.Source!.Derivation!.Payload!.Content);
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56, 255), png[0, 0]);
        Assert.Equal(new Rgba32(0x78, 0x9a, 0xbc, 255), png[1, 0]);
    }

    /// <summary>Unsupported revision/depth and malformed framing never produce an inspection success.</summary>
    [Theory]
    [InlineData("trailing")]
    [InlineData("buffer-size")]
    [InlineData("row-size")]
    [InlineData("row-stride")]
    [InlineData("revision")]
    [InlineData("depth")]
    public void InspectionRejectsUnsupportedOrInexactChunks(string kind)
    {
        var bytes = Canvas(32, 1, [[0, 0x12, 0x34, 0x56]]);
        switch (kind)
        {
            case "trailing": bytes = [.. bytes, 0xee]; break;
            case "buffer-size": BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(26), 6); break;
            case "row-size": BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(30), 6); break;
            case "row-stride": BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(20), 3); break;
            case "revision": bytes[19] = 2; break;
            case "depth": BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(16), 24); break;
        }
        using var stream = new MemoryStream(bytes, writable: false);
        if (kind is "revision" or "depth")
            Assert.Throws<NotSupportedException>(() => Read(stream, ModelReadPurpose.Inspection));
        else
            Assert.Throws<InvalidDataException>(() => Read(stream, ModelReadPurpose.Inspection));
        Assert.Equal(0, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Large declared output is inspectable but fails conversion admission before pixels can be allocated.</summary>
    [Fact]
    public void WorkingMemoryAdmissionPrecedesPixelDecoding()
    {
        var bytes = LargeRepeatedCanvas();
        using var stream = new MemoryStream(bytes, writable: false);
        var inspected = Read(stream, ModelReadPurpose.Inspection);
        Assert.Equal(4000, inspected.Source!.Descriptor.Width);
        Assert.Equal(2000, inspected.Source.Descriptor.Height);
        var error = Assert.Throws<InvalidDataException>(() => Read(stream, ModelReadPurpose.Conversion));
        Assert.Contains("working-memory admission", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, stream.Position);
    }

    /// <summary>A nested borrowed-reader slice retains only its selected canvas, not either neighbor.</summary>
    [Fact]
    public void BorrowedSliceIsExactAndCancellationLeavesStreamOpen()
    {
        var bytes = Canvas(32, 1, [[0, 0x12, 0x34, 0x56]]);
        using var stream = new MemoryStream([0xee, .. bytes, 0xdd], writable: false);
        var reader = new BorrowedBinaryReader(stream, TestContext.Current.CancellationToken);
        var image = OmtModelCanvasBuilder.Read(reader.Slice(1, bytes.Length), "slice", Location(), ModelReadPurpose.Inspection,
            TestContext.Current.CancellationToken);
        Assert.Equal(bytes, image.Source!.Original!.Content.ToArray());
        stream.Position = 1;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => OmtModelCanvasBuilder.Read(stream, "canceled", Location(),
            ModelReadPurpose.Conversion, canceled.Token));
        Assert.Equal(1, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Supplies one stable occurrence to each standalone test canvas.</summary>
    private static SceneSourceLocation Location() => new("source:canvas-test", "entry:0");

    /// <summary>Reads an exact fixture with the current test's cancellation token.</summary>
    private static SceneImage Read(Stream stream, ModelReadPurpose purpose) =>
        OmtModelCanvasBuilder.Read(stream, "canvas", Location(), purpose, TestContext.Current.CancellationToken);

    /// <summary>Builds a complete canvas with literal byte-unit rows and optional original RGB16 palette data.</summary>
    private static byte[] Canvas(int depth, int width, byte[][] rows, string magic = "OmCv", int version = 1,
        bool transparent = false, uint key = 0, ushort[][]? palette = null)
    {
        using var output = new MemoryStream();
        output.Write(magic == "OmCv" ? "OmCv"u8 : "OmMC"u8);
        WriteUInt32(output, 0);
        output.Write("OmGW"u8);
        WriteUInt16(output, width);
        WriteUInt16(output, rows.Length);
        WriteUInt16(output, depth);
        output.WriteByte(0);
        output.WriteByte((byte)version);
        WriteUInt16(output, rows[0].Length);
        WriteUInt16(output, transparent ? 1 : 0);
        if (version == 0)
        {
            WriteUInt16(output, (int)((key >> 16) & 255) << 8);
            WriteUInt16(output, (int)((key >> 8) & 255) << 8);
            WriteUInt16(output, (int)(key & 255) << 8);
        }
        else if (transparent) WriteUInt32(output, key);
        WriteUInt16(output, palette is null ? 0 : 1);
        if (palette is not null)
        {
            output.Write("OmPa"u8);
            output.WriteByte(0); // Empty original description.
            WriteUInt32(output, (uint)palette.Length);
            foreach (var color in palette)
            {
                foreach (var channel in color)
                {
                    WriteUInt16(output, channel);
                }
            }
        }
        WriteUInt32(output, (uint)rows.Sum(static row => row.Length + 3));
        foreach (var row in rows)
        {
            WriteUInt16(output, row.Length + 1);
            output.WriteByte((byte)(row.Length - 1));
            output.Write(row);
        }
        return output.ToArray();
    }

    /// <summary>Builds eight million declared pixels using only 132 KiB of valid repeat-coded source rows.</summary>
    private static byte[] LargeRepeatedCanvas()
    {
        var header = Canvas(8, 1, [[0]]);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(12), 4000);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(14), 2000);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(20), 4000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(26), 2000 * 66);
        using var output = new MemoryStream();
        output.Write(header.AsSpan(0, 30));
        for (var row = 0; row < 2000; row++)
        {
            WriteUInt16(output, 64);
            for (var run = 0; run < 32; run++)
            {
                output.WriteByte(run < 31 ? (byte)129 : (byte)225); // 31*128 + 32 pixels.
                output.WriteByte(0);
            }
        }
        return output.ToArray();
    }

    /// <summary>Creates a complete literal row using one, two, or four-byte controls instead of the fixture's default byte units.</summary>
    private static byte[] PackedUnitsCanvas(int packMode)
    {
        byte[] pixels = [0, 0x12, 0x34, 0x56, 0, 0x78, 0x9a, 0xbc];
        var header = Canvas(32, 2, [pixels]);
        var unit = 1 << packMode;
        header[18] = (byte)packMode;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(26), (uint)(2 + unit + pixels.Length));
        using var output = new MemoryStream();
        output.Write(header.AsSpan(0, 30));
        WriteUInt16(output, unit + pixels.Length);
        Span<byte> control = stackalloc byte[4];
        control.Clear();
        control[0] = (byte)(pixels.Length / unit - 1);
        if (unit == 4)
        {
            control[2] = 0xfa;
            control[3] = 0xbc; // Only the low 16 bits of a four-byte control are interpreted.
        }
        output.Write(control[..unit]);
        output.Write(pixels);
        return output.ToArray();
    }

    /// <summary>Writes an admitted small signed-header field in big-endian order.</summary>
    private static void WriteUInt16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value));
        stream.Write(bytes);
    }

    /// <summary>Writes an unsigned encoded length or color in big-endian order.</summary>
    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}

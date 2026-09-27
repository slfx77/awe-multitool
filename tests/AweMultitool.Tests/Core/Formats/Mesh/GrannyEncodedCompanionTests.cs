// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks that Granny inspection retains ordered original companions without relying on successful pixel decoding.</summary>
public sealed class GrannyEncodedCompanionTests
{
    /// <summary>A preferred image with a readable header and absent pixels stays ahead of the usable lower-priority image.</summary>
    [Fact]
    public async Task MalformedPixelsRemainAheadOfFallbackAndAreNotReopened()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var truncated = DdsHeader();
        var fallback = ImageWriter.WritePngToMemory(1, 1, [31, 71, 193, 255]);
        var preferred = source.Add("png/art.png", truncated, "archive:7");
        var other = source.Add("art.png", fallback, "archive:19");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        var candidates = textures.Inspect("C:\\artist\\art.bmp");
        Assert.Equal(2, candidates.Count);
        Assert.Equal(new[] { preferred.Reference, other.Reference }, source.Opened);
        Assert.Equal(new[] { preferred.Reference, other.Reference }, candidates.Select(image => image.Source!.Location!.AssetReference));
        Assert.Equal("dds", candidates[0].Source!.Container);
        Assert.Equal(1, candidates[0].Source!.Descriptor.Width);
        Assert.Equal(truncated, candidates[0].Source!.Original!.CopyContent());
        Assert.Equal(fallback, candidates[1].Source!.Original!.CopyContent());
        Assert.All(candidates, image =>
        {
            Assert.Equal(SceneAlphaMeaning.Unknown, image.Source!.Descriptor.AlphaMeaning);
            Assert.Null(image.Source.Derivation);
            Assert.Null(image.Source.StandardPayload);
            Assert.Equal(0, image.ByteLength);
        });
        Assert.Same(candidates, textures.Inspect("ART.bmp"));
        Assert.Equal(2, source.Opened.Count);
        Assert.Empty(textures.Diagnostics);
        await source.DisposeAsync();
        Assert.Equal(truncated, candidates[0].Source!.Original!.CopyContent());
    }

    /// <summary>An unrecognized header retains its exact bytes and explains why format and dimensions remain unknown.</summary>
    [Fact]
    public async Task MalformedHeaderRemainsAnExplicitCandidate()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("body.grn", []));
        byte[] original = [1, 2, 3];
        source.Add("art.png", original, "opaque-entry");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        var image = Assert.Single(textures.Inspect("art.bmp"));
        Assert.Equal(original, image.Source!.Original!.CopyContent());
        Assert.Equal("unknown", image.Source.Container);
        Assert.Null(image.Source.Descriptor.Width);
        Assert.Equal(SceneAlphaMeaning.Unknown, image.Source.Descriptor.AlphaMeaning);
        using var extras = JsonDocument.Parse(image.ExtrasJson!);
        Assert.False(string.IsNullOrWhiteSpace(extras.RootElement.GetProperty("headerIssue").GetString()));
        Assert.Equal(".png", extras.RootElement.GetProperty("sourceExtension").GetString());
        Assert.Equal("awt.granny.companion-header", Assert.Single(textures.Diagnostics).Code);
    }

    /// <summary>The exact canvas comes first; a permitted largest-canvas fallback follows loose art without copying the same occurrence twice.</summary>
    [Fact]
    public async Task SiblingCanvasPreservesFullPayloadAndOccurrenceAcrossNames()
    {
        using var fixture = new OmtThumbnailFixture();
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var container = source.Add("models/body.omt", OmtNativePreviewAdmissionTests.Container(fixture.Payload), "bundle:12");
        var loose = source.Add("artwork.png", DdsHeader(), "bundle:27");
        var alternate = source.Add("other.png", DdsHeader(), "bundle:29");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), true,
            TestContext.Current.CancellationToken);

        var exact = textures.Inspect("artwork.bmp");
        Assert.Equal(2, exact.Count);
        Assert.Equal(container.Reference, exact[0].Source!.Location!.AssetReference);
        Assert.Equal(loose.Reference, exact[1].Source!.Location!.AssetReference);
        Assert.Equal(fixture.Payload, exact[0].Source!.Original!.CopyContent());
        Assert.Equal("OmCv", exact[0].Source!.Container);
        Assert.Equal(3, exact[0].Source!.Descriptor.Width);
        Assert.Equal(SceneAlphaMeaning.Unknown, exact[0].Source!.Descriptor.AlphaMeaning);
        Assert.Equal("canvas:0", exact[0].Source!.Location!.ElementIdentity);
        var location = exact[0].Source!.Location!;
        Assert.True(location.ByteOffset > 0);
        Assert.Equal(fixture.Payload.Length, location.ByteLength);
        using var extras = JsonDocument.Parse(exact[0].ExtrasJson!);
        Assert.Equal(0, extras.RootElement.GetProperty("canvasOrdinal").GetInt32());
        Assert.Equal(42, extras.RootElement.GetProperty("chunkId").GetInt32());
        Assert.Equal(location.ByteOffset, extras.RootElement.GetProperty("canvasOffset").GetInt64());

        var fallback = textures.Inspect("other.bmp");
        Assert.Equal(2, fallback.Count);
        Assert.Equal(alternate.Reference, fallback[0].Source!.Location!.AssetReference);
        Assert.Same(exact[0], fallback[1]);
        Assert.Equal(new[] { container.Reference, loose.Reference, alternate.Reference }, source.Opened);
        Assert.Equal(3, textures.NativeStates.Count);
    }

    /// <summary>An exact canvas suppresses the unrelated largest-canvas fallback, matching the conversion resolver.</summary>
    [Fact]
    public async Task ExactCanvasDoesNotAdmitUnreachableLargerCanvas()
    {
        using var fixture = new OmtThumbnailFixture();
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        source.Add("models/body.omt", CanvasContainer(("artwork", fixture.Payload), ("unrelated", new byte[128])));
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), true,
            TestContext.Current.CancellationToken);

        var image = Assert.Single(textures.Inspect("artwork.bmp"));
        Assert.Equal(fixture.Payload, image.Source!.Original!.CopyContent());
        Assert.Empty(textures.Diagnostics);
    }

    /// <summary>A malformed canvas header remains available for diagnosis without entering the canvas pixel decoder.</summary>
    [Fact]
    public async Task MalformedCanvasHeaderRetainsOriginalEncodedChunk()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        byte[] malformed = [1, 2, 3];
        source.Add("models/body.omt", OmtNativePreviewAdmissionTests.Container(malformed));
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        var image = Assert.Single(textures.Inspect("artwork.bmp"));
        Assert.Equal(malformed, image.Source!.Original!.CopyContent());
        Assert.Equal("omt.canvas", image.Source.Container);
        Assert.Null(image.Source.Descriptor.Width);
        Assert.Equal("awt.granny.companion-header", Assert.Single(textures.Diagnostics).Code);
    }

    /// <summary>Missing references report once and duplicate archive identities retain the existing ambiguity failure.</summary>
    [Fact]
    public async Task MissingAndAmbiguousCompanionsRemainExplicit()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        source.Add("art.png", DdsHeader(), "first");
        source.Add("art.png", DdsHeader(), "second");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        var missing = textures.Inspect("missing.bmp");
        Assert.Empty(missing);
        Assert.Same(missing, textures.Inspect("MISSING.png"));
        Assert.Equal("awt.granny.companion-missing", Assert.Single(textures.Diagnostics).Code);
        Assert.Throws<InvalidDataException>(() => textures.Inspect("art.bmp"));
        Assert.Empty(source.Opened);
    }

    /// <summary>The existing per-name occurrence budget fails before any matched payload opens.</summary>
    [Fact]
    public async Task RequestedNameBudgetPrecedesPayloadReads()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        for (var index = 0; index < 257; index++) source.Add($"folder{index}/art.png", []);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.Throws<NotSupportedException>(() => textures.Inspect("art.bmp"));
        Assert.Empty(source.Opened);
    }

    /// <summary>The aggregate image-count bound fails before opening a further occurrence even when each name is individually admissible.</summary>
    [Fact]
    public async Task AggregateImageBudgetPrecedesNextPayloadRead()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var header = DdsHeader();
        for (var index = 0; index < GrannyModelSourceTextures.MaximumInspectedImages; index++)
            source.Add($"folder{index}/art{index / 256}.dds", header);
        source.Add("extra.dds", header);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        for (var group = 0; group < GrannyModelSourceTextures.MaximumInspectedImages / 256; group++)
            Assert.Equal(256, textures.Inspect($"art{group}.bmp").Count);
        var failure = Assert.Throws<NotSupportedException>(() => textures.Inspect("extra.bmp"));
        Assert.Contains("image occurrences", failure.Message, StringComparison.Ordinal);
        Assert.Equal(GrannyModelSourceTextures.MaximumInspectedImages, source.Opened.Count);
        Assert.Empty(textures.Diagnostics);
    }

    /// <summary>Cancellation also rejects a cached result, preserving the read context's retirement semantics.</summary>
    [Fact]
    public async Task CancellationRejectsCachedInspection()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("body.grn", []));
        source.Add("art.dds", DdsHeader());
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false, cancellation.Token);
        Assert.Single(textures.Inspect("art.bmp"));
        await cancellation.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => textures.Inspect("art.bmp"));
        Assert.Single(source.Opened);
    }

    /// <summary>Builds a sibling container holding ordered canvas occurrences without geometry or pixel interpretation.</summary>
    private static byte[] CanvasContainer(params (string Name, byte[] Bytes)[] canvases)
    {
        using var output = new MemoryStream();
        output.Write("0MF2"u8);
        WriteWord(output, 0);
        var offsets = new int[canvases.Length];
        for (var index = 0; index < canvases.Length; index++)
        {
            offsets[index] = checked((int)output.Position);
            output.Write(canvases[index].Bytes);
        }
        var directory = checked((int)output.Position);
        WriteWord(output, 1);
        output.Write("Canv"u8);
        WriteWord(output, canvases.Length);
        for (var index = 0; index < canvases.Length; index++)
        {
            WriteWord(output, index + 1);
            WriteWord(output, offsets[index]);
            WriteWord(output, canvases[index].Bytes.Length);
            var name = Encoding.ASCII.GetBytes(canvases[index].Name);
            output.WriteByte(checked((byte)name.Length));
            output.Write(name);
        }
        WriteWord(output, 0);
        var bytes = output.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), directory);
        return bytes;
    }

    /// <summary>Appends one big-endian OMT directory word without allocating a temporary array.</summary>
    private static void WriteWord(Stream output, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        output.Write(bytes);
    }

    /// <summary>Builds a legal one-pixel RGBA DDS header with its entire pixel body intentionally absent.</summary>
    private static byte[] DdsHeader()
    {
        var bytes = new byte[128];
        "DDS "u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 0x41);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(88), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(92), 0xff);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(96), 0xff00);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), 0xff0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 0xff000000);
        return bytes;
    }
}

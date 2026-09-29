// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks bounded sibling streaming, original provenance, catalog reuse and complete ownership retirement.</summary>
public sealed class GrannyStreamedCompanionTests
{
    /// <summary>A tiny leaf beyond the old whole-input admission limit keeps its exact appearance and encoded identity.</summary>
    /// <param name="inspectFirst">Whether metadata inspection precedes PNG conversion on the same retained sibling.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeSiblingKeepsTinyLeafAndFullProvenanceWithBoundedAllocation(bool inspectFirst)
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("unrelated", canvas.Payload), ("artwork", canvas.Payload));
        await using var source = new GrannyStreamedCompanionFixture(bytes, relocatedDirectory: 129 * 1024 * 1024,
            origin: inspectFirst ? 17 : 0);
        var expectedHash = source.ComputeSha256(token);
        using var expectedInput = new MemoryStream(canvas.Payload, writable: false);
        var expected = OmtTextureSource.Encode(expectedInput, "artwork", token);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(source.Model, input, cache), false, token);

        var before = GC.GetAllocatedBytesForCurrentThread();
        if (inspectFirst) Assert.Single(textures.Inspect("artwork.bmp"));
        else Assert.NotNull(textures.Resolve("artwork.bmp"));
        var opened = Assert.IsType<GrannyStreamedCompanionFixture.TrackedStream>(source.OpenedStream);
        var directoryReads = opened.DirectoryBytesRead;
        var image = Assert.Single(textures.Inspect("ARTWORK.bmp"));
        var texture = Assert.IsType<ModelTexture>(textures.Resolve("ARTWORK.bmp"));
        Assert.NotNull(textures.Resolve("unrelated.bmp"));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 16L * 1024 * 1024, $"The tiny leaf allocated {allocated:N0} bytes.");
        Assert.Equal(expected.Png, texture.PngBytes);
        Assert.Equal(expected.Width, texture.Width);
        Assert.Equal(expected.Height, texture.Height);
        Assert.Equal(expected.HasTransparency, texture.HasTransparency);
        Assert.Equal(expected.HasSoftAlpha, texture.HasSoftAlpha);
        Assert.Equal(canvas.Payload, image.Source!.Original!.CopyContent());
        Assert.Equal(source.Sibling.Reference, image.Source.Location!.AssetReference);
        Assert.Equal("canvas:1", image.Source.Location.ElementIdentity);
        Assert.Equal(8 + canvas.Payload.Length, image.Source.Location.ByteOffset);
        Assert.Equal(canvas.Payload.Length, image.Source.Location.ByteLength);
        using var extras = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(1, extras.RootElement.GetProperty("canvasOrdinal").GetInt32());
        Assert.Equal(42, extras.RootElement.GetProperty("chunkId").GetInt32());
        AssertProvenance(textures, source, expectedHash);
        Assert.Equal(1, source.OpenCount);
        Assert.True(directoryReads > 0);
        Assert.Equal(directoryReads, opened.DirectoryBytesRead);
        Assert.True(opened.BytesRead >= source.Sibling.Length);
        Assert.Equal(0, opened.Disposals);

        textures.Dispose();
        Assert.Equal(1, opened.Disposals);
        Assert.False(source.Disposed);
        Assert.Equal(canvas.Payload, image.Source.Original.CopyContent());
    }

    /// <summary>A known nonseekable input uses shared temporary staging and releases its input and staged file independently.</summary>
    [Fact]
    public async Task NonseekableSiblingStagesOnceAndRetiresBothOwners()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("artwork", canvas.Payload));
        await using var source = new GrannyStreamedCompanionFixture(bytes, seekable: false);
        using var prepared = GrannySiblingTextureSource.Open(new ModelSourceItem(source, source.Sibling),
            AseModelReadCache.MaximumCompanionBytes, token);
        var stagedPath = Assert.IsType<FileStream>(prepared.Rewind()).Name;
        var stagedDirectory = Path.GetDirectoryName(stagedPath)!;
        var sharedRoot = Path.Combine(Path.GetTempPath(), "Multitool.Shared", "media-preview") + Path.DirectorySeparatorChar;
        Assert.StartsWith(sharedRoot, stagedPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(stagedPath, token));
        Assert.Equal(1, source.OpenCount);
        Assert.Equal(1, source.OpenedStream!.Disposals);
        Assert.Equal(source.ComputeSha256(token), prepared.Sha256);
        var selected = Assert.Single(CanvasCatalog.ReadLive(source.Sibling.Reference.Path, prepared.Rewind(), token));
        Assert.Equal("artwork", selected.Name);

        prepared.Dispose();
        Assert.False(File.Exists(stagedPath));
        Assert.False(Directory.Exists(stagedDirectory));
        Assert.False(source.Disposed);
        Assert.Throws<ObjectDisposedException>(() => prepared.Rewind());
    }

    /// <summary>Invalid directories and early EOF cannot retain a partially admitted nonseekable source.</summary>
    /// <param name="truncate">Whether the advertised extent exceeds the readable stream instead of containing an invalid header.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedNonseekableAdmissionRetiresInput(bool truncate)
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("artwork", canvas.Payload));
        if (!truncate) bytes[0] = (byte)'!';
        await using var source = new GrannyStreamedCompanionFixture(bytes, seekable: false,
            readableLength: truncate ? bytes.Length - 1 : null);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(source.Model, input, cache), false, token);

        if (truncate) Assert.Throws<EndOfStreamException>(() => textures.Inspect("artwork.bmp"));
        else Assert.Throws<InvalidDataException>(() => textures.Inspect("artwork.bmp"));

        Assert.Equal(1, source.OpenCount);
        Assert.Equal(1, source.OpenedStream!.Disposals);
        if (truncate) Assert.Empty(textures.NativeStates);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation during initial copying or fingerprinting retires the opened sibling before it can publish provenance.</summary>
    /// <param name="seekable">Whether cancellation occurs in direct source hashing or nonseekable staging.</param>
    /// <param name="unknownLength">Whether a forward-only source must discover its extent during snapshot capture.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CanceledAdmissionRetiresInputWithoutProvenance(bool seekable, bool unknownLength)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("artwork", canvas.Payload));
        await using var source = new GrannyStreamedCompanionFixture(bytes, seekable,
            beforeFirstRead: cancellation.Cancel, unknownLength: unknownLength);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(source.Model, input, cache), false, cancellation.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => textures.Resolve("artwork.bmp"));

        Assert.Equal(1, source.OpenCount);
        Assert.Equal(1, source.OpenedStream!.Disposals);
        Assert.Empty(textures.NativeStates);
        Assert.False(source.Disposed);
    }

    /// <summary>Repeated labels with the same ID stay ambiguous after extraction-name suffixes, while tied fallback keeps the first ordinal.</summary>
    [Fact]
    public async Task DuplicateLabelsPreserveAmbiguityAndStableLargestFallback()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        using var duplicate = new OmtAssetSourceFixture(("Canv", 41, "shared", canvas.Payload),
            ("Canv", 41, "shared", canvas.Payload));
        var bytes = await File.ReadAllBytesAsync(duplicate.FilePath, token);
        await using var source = new GrannyStreamedCompanionFixture(bytes);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(source.Model, input, cache);

        using (var resolving = new GrannyModelSourceTextures(context, true, token))
        {
            Assert.Throws<InvalidDataException>(() => resolving.Resolve("shared_41.bmp"));
            Assert.Equal(1, source.OpenedStream!.Disposals);
            Assert.Throws<ObjectDisposedException>(() => resolving.Resolve("missing.bmp"));
        }
        using (var inspecting = new GrannyModelSourceTextures(context, true, token))
        {
            Assert.Throws<InvalidDataException>(() => inspecting.Inspect("shared_41.bmp"));
            Assert.Equal(1, source.OpenedStream!.Disposals);
            Assert.Throws<ObjectDisposedException>(() => inspecting.Inspect("missing.bmp"));
        }
        using var textures = new GrannyModelSourceTextures(context, true, token);

        var image = Assert.Single(textures.Inspect("missing.bmp"));
        var other = Assert.Single(textures.Inspect("another.bmp"));
        Assert.Same(image, other);
        Assert.Equal("canvas:0", image.Source!.Location!.ElementIdentity);
        Assert.Equal(canvas.Payload, image.Source.Original!.CopyContent());
        Assert.Equal("shared_41", textures.Resolve("missing.bmp")!.Name);
        Assert.Equal(3, source.OpenCount);
        Assert.Single(textures.NativeStates);
        Assert.Contains(textures.Diagnostics, diagnostic => diagnostic.Code == "awt.granny.companion-fallback");
    }

    /// <summary>An unknown forward-only extent is staged with bounded allocation and opens its occurrence only once.</summary>
    /// <param name="directoryOffset">An optional directory offset beyond virtual padding, or zero for the ordinary small container.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(32 * 1024 * 1024)]
    public async Task UnknownLengthNonseekableSiblingStreamsWithBoundedAllocation(int directoryOffset)
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("artwork", canvas.Payload));
        await using var source = new GrannyStreamedCompanionFixture(bytes, seekable: false, unknownLength: true,
            relocatedDirectory: directoryOffset == 0 ? null : directoryOffset);
        var expectedHash = source.ComputeSha256(token);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(source.Model, input, cache), false, token);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var image = Assert.Single(textures.Inspect("artwork.bmp"));
        Assert.NotNull(textures.Resolve("artwork.bmp"));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 16L * 1024 * 1024, $"The unknown-length sibling allocated {allocated:N0} bytes.");
        Assert.Equal(canvas.Payload, image.Source!.Original!.CopyContent());
        Assert.Equal(1, source.OpenCount);
        Assert.Equal(1, source.OpenedStream!.Disposals);
        Assert.False(source.Disposed);
        using var provenance = JsonDocument.Parse(Assert.Single(textures.NativeStates).PayloadJson);
        Assert.Equal(source.OpenedStream.BytesRead, provenance.RootElement.GetProperty("length").GetInt64());
        Assert.Equal(expectedHash, provenance.RootElement.GetProperty("sha256").GetString());
    }

    /// <summary>Snapshot staging keeps the existing encoded admission limit and retires both its cursor and borrowed input.</summary>
    [Fact]
    public async Task UnknownLengthAdmissionLimitAndRetirementRemainExplicit()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = await ContainerAsync(("artwork", canvas.Payload));
        await using var source = new GrannyStreamedCompanionFixture(bytes, seekable: false, unknownLength: true);
        var item = new ModelSourceItem(source, source.Sibling);

        Assert.Throws<NotSupportedException>(() => GrannySiblingTextureSource.Open(item, bytes.Length - 1, token));
        Assert.Equal(1, source.OpenedStream!.Disposals);
        using var prepared = GrannySiblingTextureSource.Open(item, bytes.Length, token);
        var cursor = prepared.Rewind();
        Assert.True(cursor.CanRead);
        Assert.True(cursor.CanSeek);
        Assert.Equal(bytes.Length, prepared.BudgetedBytes);
        Assert.Equal(bytes.Length, prepared.Length);
        Assert.Equal(source.ComputeSha256(token), prepared.Sha256);
        Assert.Equal(1, source.OpenedStream.Disposals);

        prepared.Dispose();
        Assert.False(cursor.CanRead);
        Assert.Throws<ObjectDisposedException>(() => prepared.Rewind());
        Assert.False(source.Disposed);
    }

    /// <summary>Uses the independent OMT fixture writer to retain distinct original directory ordinals and identifiers.</summary>
    private static async Task<byte[]> ContainerAsync(params (string Name, byte[] Bytes)[] canvases)
    {
        using var fixture = new OmtAssetSourceFixture(canvases.Select((canvas, ordinal) =>
            ("Canv", 41 + ordinal, canvas.Name, canvas.Bytes)).ToArray());
        return await File.ReadAllBytesAsync(fixture.FilePath, TestContext.Current.CancellationToken);
    }

    /// <summary>Checks the original version-one whole-companion digest and occurrence rather than a selected-leaf digest.</summary>
    private static void AssertProvenance(GrannyModelSourceTextures textures, GrannyStreamedCompanionFixture source, string expectedHash)
    {
        var state = Assert.Single(textures.NativeStates);
        Assert.Equal("awt.granny.companion", state.Kind);
        Assert.Equal(1, state.Version);
        Assert.Equal(source.Sibling.Reference, state.SourceLocation!.AssetReference);
        Assert.False(state.HasRawContent);
        using var json = JsonDocument.Parse(state.PayloadJson);
        Assert.Equal(source.Sibling.Reference.Path, json.RootElement.GetProperty("path").GetString());
        Assert.Equal(source.Id, json.RootElement.GetProperty("sourceId").GetString());
        Assert.Equal("bundle:12", json.RootElement.GetProperty("occurrence").GetString());
        Assert.Equal(source.Sibling.Length, json.RootElement.GetProperty("length").GetInt64());
        Assert.Equal(expectedHash, json.RootElement.GetProperty("sha256").GetString());
    }
}

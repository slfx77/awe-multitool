using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks exact OMT source ownership, companion resolution and occurrence identity at the Files model operation.</summary>
public sealed class ArchiveModelPreviewOperationTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Same-name, same-ID shapes retain their distinct geometry and serialized original references with real material/canvas companions.</summary>
    /// <returns>Completion after both preparations and another original-source read succeed.</returns>
    [Fact]
    public async Task DuplicateShapeOccurrencesRetainGeometryCompanionsAndOriginalIdentity()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        var originalBytes = await File.ReadAllBytesAsync(fixture.FilePath, token);
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        Assert.Equal(source.Catalog[0].OriginalPath, source.Catalog[1].OriginalPath);
        Assert.Equal(source.Catalog[0].OmtEntry!.Id, source.Catalog[1].OmtEntry!.Id);
        Assert.NotEqual(source.Catalog[0].Reference, source.Catalog[1].Reference);

        var first = await AweOperations.PrepareArchiveModelPreviewAsync(new(source, source.Catalog[0].Reference), token);
        var second = await AweOperations.PrepareArchiveModelPreviewAsync(new(source, source.Catalog[1].Reference), token);

        AssertPrepared(first, source.Catalog[0].Reference, 0, 1);
        AssertPrepared(second, source.Catalog[1].Reference, 1, 9);
        Assert.NotEqual(first.SharedScene!.SourceIdentity, second.SharedScene!.SourceIdentity);
        await AssertSourceReadableAsync(source, source.Catalog[0].Reference, fixture.FirstShape, token);
        await AssertSourceReadableAsync(source, source.Catalog[1].Reference, fixture.SecondShape, token);
        await AssertSourceReadableAsync(source, source.Catalog[4].Reference, fixture.Canvas, token);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(fixture.FilePath, token));

        await source.DisposeAsync();
        // Deferred scene output can only use owned preparation: the original file is now exclusively held.
        using var exclusive = new FileStream(fixture.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(originalBytes.Length, exclusive.Length);
        Assert.NotNull(first.GetGlb(token).Glb);
        Assert.NotNull(second.GetGlb(token).Glb);
        AssertPrepared(first, source.Catalog[0].Reference, 0, 1);
    }

    /// <summary>Collision selection retains the original node while only an explicit request exposes its neutral fallback geometry.</summary>
    /// <param name="includeCollision">Whether the caller requests the selected unmaterialed shape.</param>
    /// <returns>Completion after checking the independently expected hidden or visible result.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollisionOptInAppliesToTheExactSelectedShape(bool includeCollision)
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var reference = source.Catalog[2].Reference;
        var prepared = await AweOperations.PrepareArchiveModelPreviewAsync(new(source, reference, includeCollision), token);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(JsonSerializer.Serialize(reference, FixtureJson), scene.SourceIdentity);
        var node = Assert.Single(scene.Nodes);
        Assert.Empty(scene.Images);
        if (!includeCollision)
        {
            Assert.Null(node.MeshIndex);
            Assert.Empty(scene.Meshes);
            Assert.Empty(scene.Materials);
            Assert.Equal(0, prepared.Triangles);
            return;
        }
        Assert.Equal(1, prepared.Triangles);
        var material = Assert.Single(scene.Materials);
        Assert.True(material.Unlit);
        Assert.True(material.DoubleSided);
        Assert.Equal(Vector4.One, material.BaseColor);
        Assert.Null(material.Texture);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(new Vector3(1, 2, -6), primitive.Vertices[0].Position);
    }

    /// <summary>A reference from another source cannot silently select the same ordinal, name or chunk ID.</summary>
    /// <returns>Completion after rejection and a successful read from the still-live original source.</returns>
    [Fact]
    public async Task ForeignSourceReferenceIsRejectedWithoutRetiringOriginalSource()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        using var otherFixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        await using var other = new OmtAssetSource(otherFixture.FilePath, token);

        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(source, other.Catalog[0].Reference), token));

        await AssertSourceReadableAsync(source, source.Catalog[0].Reference, fixture.FirstShape, token);
    }

    /// <summary>Material and canvas records remain companion inputs rather than accidentally becoming standalone models.</summary>
    /// <param name="ordinal">The exact non-shape directory occurrence.</param>
    /// <returns>Completion after typed-record rejection.</returns>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task NonShapeReferenceIsRejected(int ordinal)
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);

        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(source, source.Catalog[ordinal].Reference), token));

        await AssertSourceReadableAsync(source, source.Catalog[0].Reference, fixture.FirstShape, token);
    }

    /// <summary>Ambiguous material or canvas links fail explicitly without selecting a same-ID companion by directory order.</summary>
    /// <param name="canvas">Whether the ambiguous companion is the canvas instead of its material.</param>
    /// <returns>Completion after explicit ambiguity rejection and a subsequent exact source read.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateCompanionLinkDoesNotChooseAnOccurrence(bool canvas)
    {
        using var fixture = new ArchiveModelPreviewFixture(duplicateMaterial: !canvas, duplicateCanvas: canvas);
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);

        var failure = await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(source, source.Catalog[0].Reference), token));

        Assert.Contains(canvas ? "canvas link 42" : "material link 10", failure.Message, StringComparison.Ordinal);
        Assert.Contains("ambiguous", failure.Message, StringComparison.Ordinal);
        await AssertSourceReadableAsync(source, source.Catalog[0].Reference, fixture.FirstShape, token);
    }

    /// <summary>Malformed selected shape bytes fail without substituting the valid duplicate-ID occurrence or retiring its source.</summary>
    /// <returns>Completion after malformed input rejection and successful preparation of the distinct valid occurrence.</returns>
    [Fact]
    public async Task MalformedShapeDoesNotSelectItsValidDuplicate()
    {
        using var fixture = new ArchiveModelPreviewFixture(malformedShape: true);
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);

        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(source, source.Catalog[0].Reference), token));

        await AssertSourceReadableAsync(source, source.Catalog[0].Reference, fixture.FirstShape, token);
        var valid = await AweOperations.PrepareArchiveModelPreviewAsync(new(source, source.Catalog[1].Reference), token);
        AssertPrepared(valid, source.Catalog[1].Reference, 1, 9);
    }

    /// <summary>A canceled request retains its original token, publishes no model and leaves the browser source reusable.</summary>
    /// <returns>Completion after cancellation and a subsequent live preparation.</returns>
    [Fact]
    public async Task CancellationDoesNotRetireBorrowedSource()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(source, source.Catalog[0].Reference), canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        var valid = await AweOperations.PrepareArchiveModelPreviewAsync(new(source, source.Catalog[0].Reference), token);
        AssertPrepared(valid, source.Catalog[0].Reference, 0, 1);
    }

    /// <summary>Changing the original container after catalog creation fails its source stamp instead of reopening a replacement as the old occurrence.</summary>
    /// <returns>Completion after the source-change failure.</returns>
    [Fact]
    public async Task ChangedContainerCannotReuseOldCatalogIdentity()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var reference = source.Catalog[0].Reference;
        await using (var changed = new FileStream(fixture.FilePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            await changed.WriteAsync(new ReadOnlyMemory<byte>([0]), token);

        await Assert.ThrowsAsync<IOException>(() => AweOperations.PrepareArchiveModelPreviewAsync(new(source, reference), token));
    }

    /// <summary>Compares source geometry, native metadata and decoded companion pixels against independently authored literals.</summary>
    /// <param name="prepared">The operation's owned model result.</param><param name="reference">The original source occurrence.</param>
    /// <param name="ordinal">The expected all-entry directory ordinal.</param><param name="firstX">The independently changed first source X.</param>
    private static void AssertPrepared(ModelPreviewPreparation prepared, AssetReference reference, int ordinal, float firstX)
    {
        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Equal(1, prepared.Triangles);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var identity = JsonSerializer.Serialize(reference, FixtureJson);
        Assert.Equal(identity, scene.SourceIdentity);
        Assert.Equal("same", scene.Name);
        Assert.Equal("OMT", scene.SourceFormat);
        Assert.Single(scene.Nodes);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(Enumerable.Range(0, 3), primitive.Indices);
        Assert.Equal(new Vector3(firstX, 2, -6), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(3, 2, -6), primitive.Vertices[1].Position);
        Assert.Equal(new Vector3(1, 4, -6), primitive.Vertices[2].Position);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
        Assert.Equal(Vector2.Zero, primitive.Vertices[0].TexCoord);
        Assert.Equal(new Vector2(2, 0), primitive.Vertices[1].TexCoord);
        Assert.Equal(new Vector2(0, 1), primitive.Vertices[2].TexCoord);
        var material = Assert.Single(scene.Materials);
        Assert.True(material.Unlit);
        Assert.Equal(SceneAlphaMode.Mask, material.AlphaMode);
        Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(scene.Samplers).WrapU);
        Assert.Equal(0, material.Texture!.Value.ImageIndex);
        using var pixels = Image.Load<Rgba32>(Assert.Single(scene.Images).CopyContent());
        Assert.Equal((3, 2), (pixels.Width, pixels.Height));
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        var shape = Assert.Single(scene.NativeStates, state => state.Kind == "awt.omt.appearance-shape");
        var metadata = JsonNode.Parse(shape.PayloadJson)!;
        Assert.Equal(identity, metadata["sourceIdentity"]!.GetValue<string>());
        Assert.Equal(ordinal, metadata["directoryOrdinal"]!.GetValue<int>());
        Assert.Equal(7, metadata["chunkId"]!.GetValue<int>());
        var materialState = Assert.Single(scene.NativeStates, state => state.Kind == "awt.omt.appearance-material");
        var materialMetadata = JsonNode.Parse(materialState.PayloadJson)!;
        Assert.Equal(10, materialMetadata["chunkId"]!.GetValue<int>());
        Assert.Equal(42, materialMetadata["textureChunkId"]!.GetValue<int>());
    }

    /// <summary>Reads exact original bytes through the same browser source after model work has completed or failed.</summary>
    /// <param name="source">The caller-owned source, which must remain open.</param><param name="reference">Exact occurrence to reopen.</param>
    /// <param name="expected">Independently retained original payload.</param><param name="cancellationToken">The live test lifetime.</param>
    /// <returns>Completion after the independent cursor closes.</returns>
    private static async Task AssertSourceReadableAsync(OmtAssetSource source, AssetReference reference, byte[] expected,
        CancellationToken cancellationToken)
    {
        await using var input = await source.OpenReadAsync(reference, cancellationToken);
        var actual = new byte[expected.Length];
        await input.ReadExactlyAsync(actual, cancellationToken);
        Assert.Equal(expected, actual);
        Assert.Equal(-1, input.ReadByte());
    }
}

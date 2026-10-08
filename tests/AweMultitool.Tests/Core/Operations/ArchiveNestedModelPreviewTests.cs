// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises exact embedded OMT shape discovery and native appearance through retained archive records.</summary>
public sealed class ArchiveNestedModelPreviewTests
{
    private static readonly int[] ShapeOrdinals = [1, 3];
    private static readonly int[] OuterRecords = [0, 2];

    /// <summary>Duplicate raw and compressed outer records preserve inner all-entry ordinals, artwork and independent thumbnail identities.</summary>
    [Fact]
    public async Task DuplicateContainersPrepareExactShapesAndOwnDeferredOutput()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        var (cabinet, payloads) = await ModelArchiveSourceTests.CreateCabinetAsync(artwork.Payload, token);
        using var fixture = cabinet;
        await using var source = ArchiveAssetSources.Open(fixture.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var models = new List<ModelPreviewPreparation>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var outer in OuterRecords)
        {
            var reference = catalog.Catalog[outer].Reference;
            var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, reference, token);
            Assert.Equal(reference, discovered.Reference);
            Assert.NotEmpty(discovered.DirectoryFingerprint);
            Assert.Equal(ShapeOrdinals, discovered.Shapes.Select(shape => shape.Ordinal));
            Assert.All(discovered.Shapes, shape =>
            {
                Assert.Equal(-7, shape.Id);
                Assert.Equal("repeated", shape.Name);
            });
            foreach (var shape in discovered.Shapes)
            {
                var request = new ArchiveModelPreviewRequest(catalog, reference, omtDirectoryOrdinal: shape.Ordinal,
                    expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint);
                var prepared = await AweOperations.PrepareArchiveModelThumbnailAsync(request, token);
                models.Add(prepared.Model);
                AssertAppearance(prepared.Model, shape.Ordinal == 1 ? 1 : 9, outer == 2);
                AssertIdentity(prepared.Model, reference, shape.Ordinal, discovered.DirectoryFingerprint);
                Assert.True(identities.Add(prepared.Model.SharedScene!.SourceIdentity!));
                var key = ArchiveModelThumbnailIdentity.Create(request, prepared, 0, 128);
                Assert.NotNull(key);
                Assert.True(keys.Add(key.Digest));
                // Hold the consumed bytes and prepared scene fixed to prove the selection itself belongs to the cache key.
                var otherOrdinal = shape.Ordinal == 1 ? 3 : 1;
                var other = new ArchiveModelPreviewRequest(catalog, reference, omtDirectoryOrdinal: otherOrdinal,
                    expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint);
                Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(other, prepared, 0, 128));
                var changedFingerprint = new ArchiveModelPreviewRequest(catalog, reference, omtDirectoryOrdinal: shape.Ordinal,
                    expectedOmtDirectoryFingerprint: DifferentFingerprint(discovered.DirectoryFingerprint));
                Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(changedFingerprint, prepared, 0, 128));
            }
            await using var reopened = await catalog.OpenReadAsync(reference, token);
            Assert.False(reopened.CanSeek);
            Assert.Equal(SHA256.HashData(payloads[outer]), await SHA256.HashDataAsync(reopened, token));
        }
        await source.DisposeAsync();
        await using var exclusive = new FileStream(fixture.Volume, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        foreach (var model in models) Assert.NotNull(model.GetGlb(token).Glb);
    }

    /// <summary>Selection ambiguity, stale directories and malformed outer records never substitute a valid shape or close their source.</summary>
    [Fact]
    public async Task InvalidSelectionsPreserveOriginalRecordAndRequireFreshFingerprint()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        var (cabinet, payloads) = await ModelArchiveSourceTests.CreateCabinetAsync(artwork.Payload, token);
        using var fixture = cabinet;
        await using var source = ArchiveAssetSources.Open(fixture.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var reference = catalog.Catalog[0].Reference;
        var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, reference, token);

        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(catalog, reference), token));
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchiveModelThumbnailAsync(
            new(catalog, reference), token));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(catalog, reference, omtDirectoryOrdinal: 0, expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint), token));
        await Assert.ThrowsAsync<IOException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(catalog, reference, omtDirectoryOrdinal: 1,
                expectedOmtDirectoryFingerprint: DifferentFingerprint(discovered.DirectoryFingerprint)), token));
        await Assert.ThrowsAsync<InvalidDataException>(() => ArchiveModelShapeDiscovery.ListAsync(
            catalog, catalog.Catalog[1].Reference, token));
        await Assert.ThrowsAsync<ArgumentException>(() => ArchiveModelShapeDiscovery.ListAsync(
            catalog, new AssetReference("foreign", reference.Path), token));

        var valid = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, reference, omtDirectoryOrdinal: 3,
            expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint), token);
        AssertAppearance(valid, 9, false);
        await using var reopened = await catalog.OpenReadAsync(reference, token);
        Assert.Equal(SHA256.HashData(payloads[0]), await SHA256.HashDataAsync(reopened, token));
    }

    /// <summary>A sole shape is selected automatically using its original all-entry ordinal rather than a compact shape index.</summary>
    [Fact]
    public async Task SingleShapeAutomaticSelectionMatchesExplicitOriginalOrdinal()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        var original = await ModelDirectorySourceTests.InterleavedContainerAsync(artwork.Payload, token);
        var directory = OmtFile.ReadStrict(original, token);
        using var inner = new OmtAssetSourceFixture(directory.SourceEntries.Where(entry => entry.Ordinal != 3)
            .Select(entry => (entry.Type, entry.Id, entry.Name, original.AsSpan(entry.Offset, entry.Length).ToArray())).ToArray());
        var bytes = await File.ReadAllBytesAsync(inner.FilePath, token);
        using var cabinet = new CabinetFixture(("one.omt", bytes, true));
        await using var source = ArchiveAssetSources.Open(cabinet.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var reference = Assert.Single(catalog.Catalog).Reference;
        var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, reference, token);
        Assert.Equal(1, Assert.Single(discovered.Shapes).Ordinal);

        var automatic = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, reference), token);
        var selected = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, reference, omtDirectoryOrdinal: 1,
            expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint), token);

        AssertAppearance(automatic, 1, false);
        Assert.Equal(selected.SharedScene!.SourceIdentity, automatic.SharedScene!.SourceIdentity);
        AssertIdentity(automatic, reference, 1, discovered.DirectoryFingerprint);
    }

    /// <summary>Embedded collision visibility matches the established standalone appearance policy for the exact unmaterialed shape.</summary>
    /// <param name="includeCollision">Whether the selected collision shape is explicitly visible.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmbeddedCollisionKeepsStandaloneVisibilityPolicy(bool includeCollision)
    {
        var token = TestContext.Current.CancellationToken;
        using var inner = new ArchiveModelPreviewFixture();
        var bytes = await File.ReadAllBytesAsync(inner.FilePath, token);
        using var cabinet = new CabinetFixture(("level.omt", bytes, true));
        await using var source = ArchiveAssetSources.Open(cabinet.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var reference = Assert.Single(catalog.Catalog).Reference;
        var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, reference, token);
        var model = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, reference, includeCollision,
            omtDirectoryOrdinal: 2, expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint), token);

        AssertIdentity(model, reference, 2, discovered.DirectoryFingerprint);
        var scene = Assert.IsType<ModelDocument>(model.SharedScene);
        Assert.Empty(scene.Images);
        if (!includeCollision)
        {
            Assert.Equal(0, model.Triangles);
            Assert.Null(Assert.Single(scene.Nodes).MeshIndex);
            Assert.Empty(scene.Meshes);
            Assert.Empty(scene.Materials);
            return;
        }
        Assert.Equal(1, model.Triangles);
        var material = Assert.Single(scene.Materials);
        Assert.True(material.Unlit);
        Assert.True(material.DoubleSided);
        Assert.Equal(Vector4.One, material.BaseColor);
        Assert.Null(material.Texture);
        Assert.Equal(new Vector3(1, 2, -6), Assert.Single(Assert.Single(scene.Meshes).Primitives).Vertices[0].Position);
    }

    /// <summary>Indexed RGB16 duplicate colors retain pixel-index transparency through compressed embedded model preparation.</summary>
    [Fact]
    public async Task EmbeddedIndexedCanvasPreservesDuplicateColorTransparency()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] colors = [0x12, 0x01, 0x34, 0x02, 0x56, 0x03,
            0x12, 0xfe, 0x34, 0xfd, 0x56, 0xfc, 0xab, 0, 0xcd, 0, 0xef, 0];
        var canvas = OmCvPaletteTests.CreateCanvas("OPa2", colors, [0, 1, 2], transparent: true, pixelKey: 1).Payload;
        var bytes = await ModelDirectorySourceTests.InterleavedContainerAsync(canvas, token);
        using var cabinet = new CabinetFixture(("indexed.omt", bytes, true));
        await using var source = ArchiveAssetSources.Open(cabinet.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var reference = Assert.Single(catalog.Catalog).Reference;
        var model = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, reference, omtDirectoryOrdinal: 3), token);

        Assert.Null(model.NativeUnsupportedReason);
        Assert.Equal(1, model.Triangles);
        var scene = Assert.IsType<ModelDocument>(model.SharedScene);
        using var pixels = Image.Load<Rgba32>(Assert.Single(scene.Images).CopyContent());
        Assert.Equal((3, 1), (pixels.Width, pixels.Height));
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56, 255), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x12, 0x34, 0x56, 0), pixels[1, 0]);
        Assert.Equal(new Rgba32(0xab, 0xcd, 0xef, 255), pixels[2, 0]);
        Assert.Equal(SceneAlphaMode.Mask, Assert.Single(scene.Materials).AlphaMode);
    }

    /// <summary>Cancellation after opening a sequential container retires its cursors and leaves exact outer-record reads reusable.</summary>
    [Fact]
    public async Task CancellationAfterOpenRetiresOnlyBorrowedReaders()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        var bytes = await ModelDirectorySourceTests.InterleavedContainerAsync(artwork.Payload, token);
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("models", "repeated.omt", bytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        source.OnOpened = _ => canceled.Cancel();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(catalog, entry.Reference, omtDirectoryOrdinal: 1), canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.All(source.Opened, reference => Assert.Equal(entry.Reference, reference));
        source.OnOpened = null;
        var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, entry.Reference, token);
        var valid = await AweOperations.PrepareArchiveModelThumbnailAsync(new(catalog, entry.Reference, omtDirectoryOrdinal: 3,
            expectedOmtDirectoryFingerprint: discovered.DirectoryFingerprint), token);
        AssertAppearance(valid.Model, 9, false);
        Assert.NotNull(valid.ContentHash);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.All(source.Opened, reference => Assert.Equal(entry.Reference, reference));
    }

    /// <summary>Checks prepared geometry and decoded art against the independent encoded fixture values.</summary>
    private static void AssertAppearance(ModelPreviewPreparation prepared, float firstX, bool secondRecord)
    {
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Equal(1, prepared.Triangles);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(SceneHandedness.RightHanded, scene.SourceBasis!.Handedness);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(new Vector3(firstX, 2, -6), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(3, 2, -6), primitive.Vertices[1].Position);
        Assert.Equal(new Vector3(1, 4, -6), primitive.Vertices[2].Position);
        Assert.Equal(new Vector2(0, 1), primitive.Vertices[2].TexCoord);
        Assert.True(Assert.Single(scene.Materials).Unlit);
        using var pixels = Image.Load<Rgba32>(Assert.Single(scene.Images).CopyContent());
        Assert.Equal((3, 2), (pixels.Width, pixels.Height));
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0xdd, 0xee, secondRecord ? (byte)0xbf : (byte)0xff, 255), pixels[2, 1]);
    }

    /// <summary>Checks serialized source ownership and the original all-entry ordinal retained in appearance metadata.</summary>
    private static void AssertIdentity(ModelPreviewPreparation prepared, AssetReference outer, int ordinal, string fingerprint)
    {
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var occurrence = (outer.OccurrenceId is null ? "" : outer.OccurrenceId + "/") + "omt-shape:" +
            ordinal.ToString(CultureInfo.InvariantCulture) + "/directory-sha256:" + fingerprint;
        var expected = new AssetReference(outer.SourceId, outer.Path, occurrence);
        Assert.Equal(JsonSerializer.Serialize(expected, ArchiveModelIdentityContext.Default.AssetReference), scene.SourceIdentity);
        using var metadata = JsonDocument.Parse(Assert.Single(scene.NativeStates,
            state => state.Kind == "awt.omt.appearance-shape").PayloadJson);
        Assert.Equal(ordinal, metadata.RootElement.GetProperty("directoryOrdinal").GetInt32());
        Assert.Equal(scene.SourceIdentity, metadata.RootElement.GetProperty("sourceIdentity").GetString());
    }

    /// <summary>Changes one valid hexadecimal directory fingerprint without changing its serialized extent.</summary>
    private static string DifferentFingerprint(string fingerprint) =>
        string.Concat(fingerprint[0] == 'a' ? "b" : "a", fingerprint.AsSpan(1));
}

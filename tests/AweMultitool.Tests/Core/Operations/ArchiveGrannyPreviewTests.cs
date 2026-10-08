// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks original archive model occurrences, retained companion resolution and borrowed-source lifetimes.</summary>
public sealed class ArchiveGrannyPreviewTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Changed loose lengths are rejected on the opened handle, which closes before the caller retries through its still-live source.</summary>
    [Fact]
    public async Task LooseGrowthAfterCatalogEnumerationClosesRejectedInput()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "actor.gr2");
        await File.WriteAllBytesAsync(path, [11], token);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var original = Assert.Single(catalog.Catalog);
        await using var projection = new ArchiveModelAssetSource(catalog, token);
        var item = projection.GetItem(original.Reference);
        await File.WriteAllBytesAsync(path, [11, 12], token);

        var failure = await Assert.ThrowsAsync<IOException>(() => item.OpenReadAsync(token).AsTask());
        Assert.Contains("length changed", failure.Message, StringComparison.Ordinal);
        using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(2, exclusive.Length);
        await using var current = await source.OpenReadAsync(original.Reference, token);
        Assert.Equal(2, current.Length);
        Assert.Equal(11, current.ReadByte());
        Assert.Equal(12, current.ReadByte());
        Assert.Equal(1, original.Length);
    }

    /// <summary>Projected paths preserve duplicate occurrences, exclude unsafe originals and route every read back to its original key.</summary>
    [Fact]
    public async Task CompanionProjectionRetainsExactRecordsWithoutOwningSource()
    {
        await using var source = new ArchiveModelTestSource();
        var first = source.Add("Models", "same.gr2", [11]);
        var second = source.Add("Models", "same.gr2", [29]);
        var unsafeEntry = source.Add("..", "escape.gr2", [37]);
        var token = TestContext.Current.CancellationToken;
        var projection = new ArchiveModelAssetSource(AssetBrowserCatalog.FromArchive(source), token);
        var firstItem = projection.GetItem(first.Reference);
        var secondItem = projection.GetItem(second.Reference);
        Assert.Equal("Models/same.gr2", firstItem.Reference.Path);
        Assert.Equal(firstItem.Reference.Path, secondItem.Reference.Path);
        Assert.Equal("0", firstItem.Reference.OccurrenceId);
        Assert.Equal("1", secondItem.Reference.OccurrenceId);
        Assert.NotEqual(firstItem.Reference, secondItem.Reference);
        Assert.Equal(1, projection.ExcludedPathCount);
        Assert.Throws<NotSupportedException>(() => projection.GetItem(unsafeEntry.Reference));
        var entries = new List<AssetEntry>();
        await foreach (var entry in projection.EnumerateAsync("models", token)) entries.Add(entry);
        Assert.Equal(2, entries.Count);
        Assert.Empty(source.Opened);
        await using (var input = await secondItem.OpenReadAsync(token))
        {
            Assert.Equal(29, input.ReadByte());
            await projection.DisposeAsync();
            Assert.True(input.CanRead);
            Assert.False(source.Disposed);
            Assert.Equal(1, source.ActiveStreams);
        }
        Assert.Equal(0, source.ActiveStreams);
        Assert.Equal(second.Reference, Assert.Single(source.Opened));
        Assert.Throws<ObjectDisposedException>(() => projection.GetItem(first.Reference));
        await using var original = await source.OpenReadAsync(first.Reference, token);
        Assert.Equal(11, original.ReadByte());
    }

    /// <summary>Content probing recognizes duplicate misnamed models and decodes their companion through original archive records.</summary>
    [Fact]
    public async Task DuplicateModelsRetainIdentityTexturePixelsAndOwnedGeometry()
    {
        var model = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [0xfe]));
        byte[] pixels = [31, 71, 193, 255, 91, 27, 201, 128];
        var art = ImageWriter.WritePngToMemory(2, 1, pixels);
        await using var source = new ArchiveModelTestSource();
        var first = source.Add("models", "same.bin", model);
        var second = source.Add("models", "same.bin", model);
        var companion = source.Add("png", "authored.png", art);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var firstPrepared = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, first.Reference), token);
        var secondPrepared = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, second.Reference), token);
        var firstScene = Assert.IsType<ModelDocument>(firstPrepared.SharedScene);
        var secondScene = Assert.IsType<ModelDocument>(secondPrepared.SharedScene);
        Assert.Equal(JsonSerializer.Serialize(first.Reference, FixtureJson), firstScene.SourceIdentity);
        Assert.Equal(JsonSerializer.Serialize(second.Reference, FixtureJson), secondScene.SourceIdentity);
        Assert.NotEqual(firstScene.SourceIdentity, secondScene.SourceIdentity);
        Assert.Equal("same", firstScene.Name);
        Assert.Equal(1, firstPrepared.Triangles);
        Assert.Equal(SceneValueProvenance.Unknown, firstScene.Units!.Provenance);
        Assert.NotEmpty(firstScene.Skins);
        Assert.Equal(Vector3.UnitX, Assert.Single(Assert.Single(firstScene.Meshes).Primitives).Vertices[1].Position);
        var image = Assert.Single(firstScene.Images);
        using var decoded = Image.Load<Rgba32>(image.CopyContent());
        var actual = new byte[pixels.Length];
        decoded.CopyPixelDataTo(actual);
        Assert.Equal(pixels, actual);
        Assert.Contains(first.Reference, source.Opened);
        Assert.Contains(second.Reference, source.Opened);
        Assert.Equal(2, source.Opened.Count(reference => reference == companion.Reference));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        await using (var stillOpen = await source.OpenReadAsync(first.Reference, token)) Assert.Equal(model[0], stillOpen.ReadByte());
        await source.DisposeAsync();
        model.AsSpan().Clear();
        art.AsSpan().Clear();
        using var retained = Image.Load<Rgba32>(image.CopyContent());
        Assert.Equal(new Rgba32(91, 27, 201, 128), retained[1, 0]);
        Assert.Equal(1, firstPrepared.Triangles);
    }

    /// <summary>A requested duplicate clip uses its explicit occurrence and ignores the malformed equal-name alternative.</summary>
    [Fact]
    public async Task ExplicitAnimationSelectionUsesProjectedOccurrenceAndCapturedOptions()
    {
        var model = GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity));
        await using var source = new ArchiveModelTestSource();
        var selected = source.Add("models", "actor.gr2", model);
        var rejectedClip = source.Add("clips", "idle.gr2", [1, 2, 3]);
        var clip = source.Add("clips", "idle.gr2", Gr2RootPlacementFixture.Create());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = "clips/idle.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "2"
        };
        var request = new ArchiveModelPreviewRequest(catalog, selected.Reference, readerOptions: options);
        options[GrannyModelSourceOptions.AnimationOccurrenceOption] = "1";
        var token = TestContext.Current.CancellationToken;
        var rest = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, selected.Reference), token);
        Assert.Empty(rest.SharedScene!.Animations);
        Assert.DoesNotContain(clip.Reference, source.Opened);
        var animated = await AweOperations.PrepareArchiveModelPreviewAsync(request, token);
        var animation = Assert.Single(animated.SharedScene!.Animations);
        Assert.Equal(2, animation.DurationSeconds);
        Assert.Contains(clip.Reference, source.Opened);
        Assert.DoesNotContain(rejectedClip.Reference, source.Opened);
        Assert.Equal("2", request.ReaderOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Ambiguous art is an explicit failure, and all operation-owned streams retire without closing the source.</summary>
    [Fact]
    public async Task DuplicateCompanionPathsFailWithoutSelectingFirstArt()
    {
        var model = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [0xfe]));
        await using var source = new ArchiveModelTestSource();
        var selected = source.Add("models", "actor.gr2", model);
        var first = source.Add("png", "authored.png", [1]);
        var second = source.Add("png", "authored.png", [2]);
        var token = TestContext.Current.CancellationToken;
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchiveModelPreviewAsync(
            new(AssetBrowserCatalog.FromArchive(source), selected.Reference), token));
        Assert.Contains("ambiguous", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(first.Reference, source.Opened);
        Assert.DoesNotContain(second.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        await using var stillOpen = await source.OpenReadAsync(selected.Reference, token);
        Assert.Equal(model[0], stillOpen.ReadByte());
    }

    /// <summary>Pre-cancellation reads no payload and cannot retire the caller's source; later active preparation succeeds.</summary>
    [Fact]
    public async Task CancellationDoesNotTakeSourceOwnership()
    {
        var model = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));
        await using var source = new ArchiveModelTestSource();
        var selected = source.Add("models", "actor.grn", model);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), selected.Reference);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.PrepareArchiveModelPreviewAsync(request, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        var prepared = await AweOperations.PrepareArchiveModelPreviewAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(0, source.ActiveStreams);
        await source.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            AweOperations.PrepareArchiveModelPreviewAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(1, prepared.Triangles);
    }
}

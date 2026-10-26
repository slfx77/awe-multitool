// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks exact Files artwork preparation, same-read cache invalidation and borrowed source ownership.</summary>
public sealed class ArchiveModelThumbnailOperationTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Scheduling uses bounded suffix hints without decoding assets or presenting unknown extensions as implemented.</summary>
    /// <param name="name">The original catalog filename.</param><param name="expected">Whether it is a model artwork candidate.</param>
    [Theory]
    [InlineData("actor.ASE", true)]
    [InlineData("actor.GRN", true)]
    [InlineData("actor.gr2", true)]
    [InlineData("actor.GLB", true)]
    [InlineData("actor.bin", false)]
    [InlineData("actor.omt", true)]
    [InlineData("actor.png", false)]
    public async Task CandidateHintsDoNotReadPayloads(string name, bool expected)
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", name, [0]);
        Assert.Equal(expected, ArchiveModelThumbnailOperation.CanRequestThumbnail(entry));
        Assert.Empty(source.Opened);
        var oversized = source.Add("models", name, [0], ArchiveCatalogEntry.MaximumEntryBytes + 1);
        Assert.False(ArchiveModelThumbnailOperation.CanRequestThumbnail(oversized));
    }

    /// <summary>Duplicate authored names retain original record identities in both prepared scenes and persistent artwork keys.</summary>
    [Fact]
    public async Task DuplicateAseOccurrencesKeepExactIdentityAndPreviewPose()
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true, animated: true));
        var first = source.Add("ase", "__same.ASE", bytes);
        var second = source.Add("ase", "__same.ASE", bytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var firstRequest = new ArchiveModelPreviewRequest(catalog, first.Reference);
        var secondRequest = new ArchiveModelPreviewRequest(catalog, second.Reference);
        var one = await PrepareAsync(firstRequest, token);
        var two = await PrepareAsync(secondRequest, token);
        var again = await PrepareAsync(firstRequest, token);
        var preview = await new ArchiveModelPreviewOperation().ExecuteAsync(firstRequest, token);

        Assert.Equal(JsonSerializer.Serialize(first.Reference, FixtureJson), one.Model.SharedScene!.SourceIdentity);
        Assert.Equal(JsonSerializer.Serialize(second.Reference, FixtureJson), two.Model.SharedScene!.SourceIdentity);
        Assert.NotEqual(one.ContentHash, two.ContentHash);
        Assert.Equal(one.ContentHash, again.ContentHash);
        Assert.NotEqual(Key(firstRequest, one), Key(secondRequest, two));
        Assert.Equal(Key(firstRequest, one), Key(firstRequest, again));
        Assert.Equal(0, one.Animation!.ClipIndex);
        Assert.Null(one.IdleBinding);
        Assert.Equal(preview.Frames, one.Model.Frames);
        Assert.Equal(preview.SharedScene!.Animations.Select(clip => clip.DurationSeconds),
            one.Model.SharedScene.Animations.Select(clip => clip.DurationSeconds));
        Assert.Equal(preview.SharedScene.Meshes[0].Primitives[0].Vertices, one.Model.SharedScene.Meshes[0].Primitives[0].Vertices);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>A changed same-length companion updates both retained artwork and cache identity despite unchanged catalog metadata.</summary>
    [Fact]
    public async Task SameLengthCompanionChangeInvalidatesOriginalModelArtwork()
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("ase", "__fixture.ASE", Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true, "face.bmp")));
        var art = Bitmap(new Rgba32(41, 131, 211, 255));
        var changed = Bitmap(new Rgba32(199, 23, 71, 255));
        Assert.Equal(art.Length, changed.Length);
        // Existing content probing accepts an authored .png path containing an ordinary BMP image.
        var companion = source.Add("png", "face.png", art);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), model.Reference);
        var token = TestContext.Current.CancellationToken;
        var first = await PrepareAsync(request, token);
        var firstKey = Key(request, first);
        changed.CopyTo(art, 0);
        var second = await PrepareAsync(request, token);

        Assert.NotEqual(first.ContentHash, second.ContentHash);
        Assert.NotEqual(firstKey, Key(request, second));
        Assert.Equal(2, source.Opened.Count(reference => reference == companion.Reference));
        AssertColor(first, new Rgba32(41, 131, 211, 255));
        AssertColor(second, new Rgba32(199, 23, 71, 255));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Same-length primary changes cannot reuse earlier artwork even when the original catalog reference remains unchanged.</summary>
    [Fact]
    public async Task SameLengthPrimaryChangeInvalidatesGeometry()
    {
        await using var source = new ArchiveModelTestSource();
        var text = AseSourceAppearanceFixture.Ase(true);
        var bytes = Encoding.UTF8.GetBytes(text);
        var changed = Encoding.UTF8.GetBytes(text.Replace("*MESH_VERTEX 1 1 0", "*MESH_VERTEX 1 7 0", StringComparison.Ordinal));
        Assert.Equal(bytes.Length, changed.Length);
        var entry = source.Add("ase", "__fixture.ASE", bytes);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var token = TestContext.Current.CancellationToken;
        var first = await PrepareAsync(request, token);
        changed.CopyTo(bytes, 0);
        var second = await PrepareAsync(request, token);
        Assert.NotEqual(first.ContentHash, second.ContentHash);
        Assert.NotEqual(Key(request, first), Key(request, second));
        Assert.NotEqual(first.Model.SharedScene!.Meshes[0].Primitives[0].Vertices[1].Position,
            second.Model.SharedScene!.Meshes[0].Primitives[0].Vertices[1].Position);
    }

    /// <summary>OMT duplicate shape IDs retain exact occurrences and include consumed material and canvas bytes in their artwork identity.</summary>
    [Fact]
    public async Task OmtArtworkRetainsDuplicateOccurrencesAndCompanions()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var firstRequest = new ArchiveModelPreviewRequest(source, source.Catalog[0].Reference);
        var secondRequest = new ArchiveModelPreviewRequest(source, source.Catalog[1].Reference);
        var one = await PrepareAsync(firstRequest, token);
        var two = await PrepareAsync(secondRequest, token);
        Assert.True(ArchiveModelThumbnailOperation.CanRequestThumbnail(source.Catalog[0]));
        Assert.False(ArchiveModelThumbnailOperation.CanRequestThumbnail(source.Catalog[4]));
        Assert.NotNull(one.ContentHash);
        Assert.NotEqual(one.ContentHash, two.ContentHash);
        Assert.NotEqual(Key(firstRequest, one), Key(secondRequest, two));
        Assert.Equal(1, one.Model.Triangles);
        Assert.Equal(1, two.Model.Triangles);
        Assert.Single(one.Model.SharedScene!.Images);
        Assert.Null(one.Animation);
        await using var stillOpen = await source.OpenReadAsync(source.Catalog[4].Reference, token);
        Assert.Equal(fixture.Canvas.Length, stillOpen.Length);
    }

    /// <summary>OMT canvas-only byte changes invalidate artwork even when directory fingerprint, occurrence and sizes are unchanged.</summary>
    [Fact]
    public async Task OmtSameLengthCanvasChangeInvalidatesArtwork()
    {
        using var fixture = new ArchiveModelPreviewFixture();
        var token = TestContext.Current.CancellationToken;
        ModelThumbnailPreparation first;
        string? firstKey;
        string catalogHash;
        long canvasOffset;
        await using (var source = new OmtAssetSource(fixture.FilePath, token))
        {
            var request = new ArchiveModelPreviewRequest(source, source.Catalog[0].Reference);
            first = await PrepareAsync(request, token);
            firstKey = Key(request, first);
            catalogHash = source.CatalogFingerprint;
            canvasOffset = source.Catalog[4].Offset;
        }
        var bytes = await File.ReadAllBytesAsync(fixture.FilePath, token);
        // The independent fixture's final literal pixel ends with this blue component.
        bytes[checked((int)canvasOffset + fixture.Canvas.Length - 1)] = 0x17;
        await File.WriteAllBytesAsync(fixture.FilePath, bytes, token);
        await using var changed = new OmtAssetSource(fixture.FilePath, token);
        Assert.Equal(catalogHash, changed.CatalogFingerprint);
        var changedRequest = new ArchiveModelPreviewRequest(changed, changed.Catalog[0].Reference);
        var second = await PrepareAsync(changedRequest, token);
        Assert.NotEqual(first.ContentHash, second.ContentHash);
        Assert.NotEqual(firstKey, Key(changedRequest, second));
        using var originalPixels = Image.Load<Rgba32>(Assert.Single(first.Model.SharedScene!.Images).CopyContent());
        using var changedPixels = Image.Load<Rgba32>(Assert.Single(second.Model.SharedScene!.Images).CopyContent());
        Assert.Equal(0xff, originalPixels[2, 1].B);
        Assert.Equal(0x17, changedPixels[2, 1].B);
    }

    /// <summary>Both Granny generations use the existing Files bind pose and retain their complete rig instead of inventing an idle.</summary>
    /// <param name="granny2">Whether the original model uses Granny 2 storage.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrannyArtworkUsesExistingSourcePreview(bool granny2)
    {
        var bytes = granny2
            ? GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity))
            : GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", granny2 ? "actor.gr2" : "actor.grn", bytes);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var token = TestContext.Current.CancellationToken;
        var thumbnail = await PrepareAsync(request, token);
        var preview = await new ArchiveModelPreviewOperation().ExecuteAsync(request, token);
        Assert.NotNull(thumbnail.ContentHash);
        Assert.Null(thumbnail.Animation);
        Assert.Null(thumbnail.IdleBinding);
        Assert.False(thumbnail.IsCharacter);
        Assert.Equal(preview.Triangles, thumbnail.Model.Triangles);
        Assert.Equal(preview.SharedScene!.Nodes.Select(node => node.LocalTransform),
            thumbnail.Model.SharedScene!.Nodes.Select(node => node.LocalTransform));
        Assert.Equal(preview.SharedScene.Skins[0].InverseBindMatrices, thumbnail.Model.SharedScene.Skins[0].InverseBindMatrices);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>GLB artwork uses the exact original bytes for both import and fingerprint, preserving independent source ownership.</summary>
    /// <param name="forwardOnly">Whether the source provides a bounded nonseekable cursor.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GlbRetainsExactBytesAndSameReadFingerprint(bool forwardOnly)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await GlbBytesAsync(token);
        var original = bytes.ToArray();
        await using var source = new ArchiveModelTestSource { ForwardOnly = forwardOnly };
        var entry = source.Add("models", "retained.glb", bytes);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var result = await PrepareAsync(request, token);
        using var expected = new SourceReadFingerprint(token);
        expected.Record(JsonSerializer.Serialize(entry.Reference, FixtureJson), bytes);
        Assert.Equal(expected.Complete(), result.ContentHash);
        Assert.Equal(JsonSerializer.Serialize(entry.Reference, FixtureJson), result.Model.SharedScene!.SourceIdentity);
        Assert.NotNull(Key(request, result));
        bytes.AsSpan().Clear();
        await source.DisposeAsync();
        Assert.Equal(original, result.Model.GetGlb(token).Glb);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>A GLB's authored simultaneous timeline survives Files artwork preparation instead of becoming an arbitrary single clip.</summary>
    [Fact]
    public async Task GlbArtworkRetainsExplicitMultipleClipTimeline()
    {
        var token = TestContext.Current.CancellationToken;
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.Zero)], [0, 1, 2]);
        var scene = new ModelDocument("AWE-test", "timeline", [new SceneDefinition("scene", [0, 1])],
            [new SceneNode("first", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), meshIndex: 0),
             new SceneNode("second", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), meshIndex: 0)],
            [new SceneMesh("mesh", [primitive])], animations:
            [new("same", [], transformTracks: [new(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])], durationSeconds: 1),
             new("same", [], transformTracks: [new(1, SceneTransformProperty.Translation, [0, 2], [0, 0, 0, 0, 1, 0])], durationSeconds: 2)]);
        var timeline = new SceneAnimationTimeline(scene,
            [new(1, 2, loop: true, weight: .75f), new(0, 1, loop: false, weight: .25f)], token);
        var original = ModelPreviewPreparation.FromTimeline(timeline, 2, token);
        var bytes = Assert.IsType<byte[]>(original.GetExportGlb(token).Glb);
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", "timeline.glb", bytes);
        var result = await PrepareAsync(new(AssetBrowserCatalog.FromArchive(source), entry.Reference), token);
        var restored = Assert.IsType<SceneAnimationTimeline>(result.Model.AnimationTimeline);
        Assert.Equal(timeline.Clips.Select(clip => (clip.ClipIndex, clip.IntervalEndSeconds, clip.Loop, clip.Weight)),
            restored.Clips.Select(clip => (clip.ClipIndex, clip.IntervalEndSeconds, clip.Loop, clip.Weight)));
        Assert.Equal(new SceneAnimationLayer[] { new(1, 0, .75f), new(0, 0, .25f) },
            CaptureAnimationPolicy.CreateLayers(result.Model.SharedScene!, 0, token));
        Assert.Equal(bytes, result.Model.GetGlb(token).Glb);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Untrusted captured GLB lengths are rejected before opening or allocating their declared payload.</summary>
    [Fact]
    public async Task GlbMetadataByteLimitRejectsBeforeOpening()
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", "too-large.glb", new byte[12], (long)new SceneGlbImportLimits().MaximumInputBytes + 1);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        await Assert.ThrowsAsync<NotSupportedException>(() => PrepareAsync(request, TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Changed actual GLB length cannot use a stale catalog budget, including nonseekable extra bytes detected at EOF.</summary>
    /// <param name="forwardOnly">Whether length changes must be found through the final bounded read.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GlbActualLengthMismatchClosesInput(bool forwardOnly)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await GlbBytesAsync(token);
        var extended = new byte[bytes.Length + 1];
        bytes.CopyTo(extended, 0);
        await using var source = new ArchiveModelTestSource { ForwardOnly = forwardOnly };
        var entry = source.Add("models", "changed.glb", extended, bytes.Length);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        await Assert.ThrowsAsync<IOException>(() => PrepareAsync(request, token));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>A .glb suffix cannot turn malformed source bytes into a successful model thumbnail.</summary>
    [Fact]
    public async Task GlbRequiresValidContentHeader()
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", "invalid.glb", "not a model container"u8.ToArray());
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        await Assert.ThrowsAsync<InvalidDataException>(() => PrepareAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation immediately after source admission closes opened cursors without retiring their browser source.</summary>
    /// <param name="glb">Whether to exercise the self-contained GLB or companion-aware model path.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterOpenClosesInputsAndLeavesSourceOwned(bool glb)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = glb ? await GlbBytesAsync(token) : Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", glb ? "actor.glb" : "__fixture.ase", bytes);
        source.OnOpened = _ => canceled.Cancel();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PrepareAsync(request, canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        source.OnOpened = null;
        await using var original = await source.OpenReadAsync(entry.Reference, token);
        Assert.Equal(bytes[0], original.ReadByte());
    }

    /// <summary>Forward-only model decoding retains a bounded same-read identity suitable for persistent artwork.</summary>
    [Fact]
    public async Task ForwardOnlyAsePreparationKeepsPreviewAndPersistentKey()
    {
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("ase", "__fixture.ase", Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true)));
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var result = await PrepareAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Model.Triangles);
        Assert.NotNull(result.ContentHash);
        Assert.NotNull(Key(request, result));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Real compressed cabinet streams retain stable persistent keys and invalidate same-length companion-only changes.</summary>
    [Fact]
    public async Task CompressedCabinetCompanionsPersistAndInvalidateSameLengthChanges()
    {
        var token = TestContext.Current.CancellationToken;
        var model = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        var firstArt = Bitmap(new Rgba32(41, 131, 211, 255));
        var secondArt = Bitmap(new Rgba32(199, 23, 71, 255));
        Assert.Equal(firstArt.Length, secondArt.Length);
        using var fixture = new CabinetFixture(CompressionLevel.NoCompression,
            ("ase/__fixture.ase", model, true), ("png/face.png", firstArt, true));
        using var changed = new CabinetFixture(CompressionLevel.NoCompression,
            ("ase/__fixture.ase", model, true), ("png/face.png", secondArt, true));
        var originalHeader = await File.ReadAllBytesAsync(fixture.Header, token);
        Assert.Equal(originalHeader, await File.ReadAllBytesAsync(changed.Header, token));
        Assert.Equal(new FileInfo(fixture.Volume).Length, new FileInfo(changed.Volume).Length);
        ModelThumbnailPreparation first;
        string? firstKey;
        string catalogFingerprint;
        await using (var source = new InstallShieldAssetSource(fixture.Header))
        {
            Assert.All(source.Catalog, entry => Assert.True(entry.IsCompressed));
            await using (var cursor = await source.OpenReadAsync(source.Catalog[0].Reference, token))
                Assert.False(cursor.CanSeek);
            var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), source.Catalog[0].Reference);
            first = await PrepareAsync(request, token);
            firstKey = Key(request, first);
            Assert.NotNull(first.ContentHash);
            Assert.NotNull(firstKey);
            var repeat = await PrepareAsync(request, token);
            Assert.Equal(first.ContentHash, repeat.ContentHash);
            Assert.Equal(firstKey, Key(request, repeat));
            catalogFingerprint = source.CatalogFingerprint;
        }
        await File.WriteAllBytesAsync(fixture.Volume, await File.ReadAllBytesAsync(changed.Volume, token), token);
        await using var refreshed = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal(catalogFingerprint, refreshed.CatalogFingerprint);
        var updatedRequest = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(refreshed), refreshed.Catalog[0].Reference);
        var updated = await PrepareAsync(updatedRequest, token);
        Assert.NotNull(updated.ContentHash);
        Assert.NotNull(Key(updatedRequest, updated));
        Assert.NotEqual(first.ContentHash, updated.ContentHash);
        Assert.NotEqual(firstKey, Key(updatedRequest, updated));
        AssertColor(first, new Rgba32(41, 131, 211, 255));
        AssertColor(updated, new Rgba32(199, 23, 71, 255));
    }

    /// <summary>Identity includes output dimensions, authored scene, exact content and options while oversized or unavailable fingerprints disable persistence.</summary>
    [Fact]
    public async Task IdentityIncludesOutputRecipeAndRequiresSameReadDigest()
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("ase", "__fixture.ase", Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true)));
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var prepared = await PrepareAsync(request, TestContext.Current.CancellationToken);
        var key = ArchiveModelThumbnailIdentity.Create(request, prepared, 0, 128);
        Assert.NotNull(key);
        Assert.False(prepared.IsCharacter);
        var character = prepared with { IsCharacter = true };
        Assert.Same(prepared.Model, character.Model);
        Assert.Same(prepared.ContentHash, character.ContentHash);
        Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(request, character, 0, 128));
        Assert.Equal(key, ArchiveModelThumbnailIdentity.Create(request, character with { IsCharacter = false }, 0, 128));
        Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(request, prepared, 0, 256));
        Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(request, prepared, 1, 128));
        Assert.Null(ArchiveModelThumbnailIdentity.Create(request, prepared with { ContentHash = null }, 0, 128));
        Assert.Null(ArchiveModelThumbnailIdentity.Create(request, prepared with { ContentHash = [0] }, 0, 128));
        var changed = (byte[])prepared.ContentHash!.Clone();
        changed[0] ^= 0xff;
        Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(request, prepared with { ContentHash = changed }, 0, 128));
        var collision = new ArchiveModelPreviewRequest(request.Source, request.Reference, includeCollision: true);
        Assert.NotEqual(key, ArchiveModelThumbnailIdentity.Create(collision, prepared, 0, 128));
    }

    /// <summary>Registered aliases invalidate old full-model artwork while legacy and unrelated identities keep their keys.</summary>
    /// <param name="sourceFormat">The exact reader identity, independent of source bytes and display labels.</param>
    /// <param name="invalidate">Whether this reader previously bypassed anatomy dispatch.</param>
    [Theory]
    [InlineData("awt.grn", true)]
    [InlineData("awt.gr2", true)]
    [InlineData("Granny1", false)]
    [InlineData("Granny2", false)]
    [InlineData("awt.ase", false)]
    [InlineData("awt.bfbb.appearance", false)]
    [InlineData("AWT.GR2", false)]
    [InlineData("unknown", false)]
    public async Task RegisteredPortraitPolicyInvalidatesOnlyItsExactReaders(string sourceFormat, bool invalidate)
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", "unchanged.bin", [1]);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var token = TestContext.Current.CancellationToken;
        var previous = new ModelThumbnailPreparation(ModelPreviewPreparation.FromScene(IdentityScene("unknown"), 0, token), new byte[32]);
        var current = previous with { Model = ModelPreviewPreparation.FromScene(IdentityScene(sourceFormat), 0, token) };

        var oldKey = Assert.IsType<Slfx77.Multitool.Core.Caching.ThumbnailCacheKey>(ArchiveModelThumbnailIdentity.Create(request, previous, 0, 128));
        var currentKey = Assert.IsType<Slfx77.Multitool.Core.Caching.ThumbnailCacheKey>(ArchiveModelThumbnailIdentity.Create(request, current, 0, 128));
        Assert.Equal(invalidate, oldKey.Digest != currentKey.Digest);
        Assert.Equal(currentKey, ArchiveModelThumbnailIdentity.Create(request, current, 0, 128));
        Assert.Empty(source.Opened);
    }

    /// <summary>The new EOM key cannot reuse the former facing-only artwork shared by the unchanged legacy profile.</summary>
    [Fact]
    public async Task EomFrontLightInvalidatesOnlyItsQualifiedArtwork()
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("models", "unchanged.bin", [1]);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), entry.Reference);
        var token = TestContext.Current.CancellationToken;
        const string eomDigest = "a1be9efc1424332c27e4631019fed61006f6bfc058e755f5afa21d20b3cb0877";
        const string bfbbDigest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
        ModelThumbnailPreparation Prepare(string format, string digest)
        {
            var scene = new ModelDocument(format, "unchanged", [new SceneDefinition("scene", [0])],
                [new SceneNode("root", Matrix4x4.Identity)], [],
                sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, normalizedByReader: true))
            { SourceProvenance = new SceneSourceProvenance("unchanged.bin", digest) };
            return new ModelThumbnailPreparation(ModelPreviewPreparation.FromSourceScene(scene, 0,
                _ => throw new InvalidOperationException("Cache identity must not export source geometry."), token), new byte[32]);
        }
        // Keep the source fingerprint, path, dimensions and legacy facing recipe identical. Before the light
        // change these two synthetic preparations intentionally shared a key; only EOM adds direct front light.
        var eom = Prepare("Granny1", eomDigest);
        var bfbb = Prepare("Granny2", bfbbDigest);
        Assert.Equal(ModelSourceFacing.Resolve(bfbb.Model.SharedScene!), ModelSourceFacing.Resolve(eom.Model.SharedScene!));
        var eomKey = Assert.IsType<Slfx77.Multitool.Core.Caching.ThumbnailCacheKey>(ArchiveModelThumbnailIdentity.Create(request, eom, 0, 128));
        var unchangedFacingKey = Assert.IsType<Slfx77.Multitool.Core.Caching.ThumbnailCacheKey>(ArchiveModelThumbnailIdentity.Create(request, bfbb, 0, 128));
        Assert.NotEqual(unchangedFacingKey, eomKey);
        Assert.Equal(eomKey, ArchiveModelThumbnailIdentity.Create(request, eom, 0, 128));
        // An EOM-like digest under the wrong generation still has no lighting or facing authority.
        var wrongGeneration = Prepare("Granny2", eomDigest);
        var unrelated = Prepare("Granny1", new string('a', 64));
        Assert.Equal(ArchiveModelThumbnailIdentity.Create(request, unrelated, 0, 128),
            ArchiveModelThumbnailIdentity.Create(request, wrongGeneration, 0, 128));
        Assert.Empty(source.Opened);
    }

    /// <summary>Retains identical source domains with contradictory portrait metadata to trap anatomy evaluation during key creation.</summary>
    /// <param name="sourceFormat">Only this interpretation identity changes.</param>
    /// <returns>A valid retained scene with no encoded images, payload opens or anatomical authority.</returns>
    private static ModelDocument IdentityScene(string sourceFormat) => new(sourceFormat, "unchanged",
        [new SceneDefinition("scene", [0])], [new SceneNode("root", Matrix4x4.Identity)], [],
        skins: [new SceneSkin("metadata is not a key input", [0], [Matrix4x4.Identity], 0, "{\"aweJointNames\":1}")]);

    /// <summary>Invokes the real portable thumbnail operation with the caller's retained source lifetime.</summary>
    private static Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelPreviewRequest request, CancellationToken token) =>
        AweOperations.PrepareArchiveModelThumbnailAsync(request, token);

    /// <summary>Builds one fixed full-model cache identity for focused source mutation comparisons.</summary>
    private static string? Key(ArchiveModelPreviewRequest request, ModelThumbnailPreparation prepared) =>
        ArchiveModelThumbnailIdentity.Create(request, prepared, 0, 128)?.Digest;

    /// <summary>Encodes fixed-size uncompressed companion art without depending on compression lengths.</summary>
    private static byte[] Bitmap(Rgba32 color)
    {
        using var image = new Image<Rgba32>(2, 1, color);
        using var output = new MemoryStream();
        image.SaveAsBmp(output);
        return output.ToArray();
    }

    /// <summary>Checks independently authored pixels retained after the source companion buffer changes.</summary>
    private static void AssertColor(ModelThumbnailPreparation prepared, Rgba32 expected)
    {
        using var image = Image.Load<Rgba32>(Assert.Single(prepared.Model.SharedScene!.Images).CopyContent());
        Assert.Equal(expected, image[0, 0]);
    }

    /// <summary>Reads the maintained retained GLB fixture whose original output is already covered by native import tests.</summary>
    private static Task<byte[]> GlbBytesAsync(CancellationToken token) => File.ReadAllBytesAsync(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "LegacyGltf", "00cbc848f8267177b9fec0475d9817f3a86a52b10398bff4d0aa78e35f490214.glb"), token);
}

// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises selected outfit artwork through original source reads, exact content identity and retryable retirement.</summary>
public sealed class ArchiveBfbbOutfitThumbnailTests
{
    /// <summary>Artwork prepares the exact selected occurrence and never reads its malformed equal-name peer.</summary>
    /// <param name="first">Whether the first duplicate outfit contains the selected valid payload.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedOccurrenceProducesCompleteAppearanceWithoutOwningSource(bool first)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var original = bytes.ToArray();
        var body = source.Add("models", "body.gr2", bytes);
        var one = source.Add("outfits", "coat.gr2", first ? bytes : [0xff]);
        var two = source.Add("outfits", "coat.gr2", first ? [0xfe] : bytes);
        var selected = first ? one : two;
        var rejected = first ? two : one;
        var lifetime = new ModelReadLifetime();
        var options = BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", first ? "1" : "2");
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: options, readLifetime: lifetime);
        options[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./missing.gr2";

        var prepared = await PrepareAsync(request, token);

        var scene = Assert.IsType<ModelDocument>(prepared.Model.SharedScene);
        Assert.Equal("awt.bfbb.appearance", scene.SourceFormat);
        Assert.Equal(2, prepared.Model.Triangles);
        Assert.Equal(6, scene.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Vertices.Count)));
        Assert.Equal(2, scene.Skins.Count);
        Assert.Single(scene.NativeStates, static state => state.Kind == "awt.bfbb.outfit-coverage");
        Assert.NotNull(prepared.ContentHash);
        Assert.Null(prepared.Animation);
        Assert.Null(prepared.IdleBinding);
        Assert.Null(prepared.UnavailableIdlePath);
        Assert.NotEmpty(Key(request, prepared));
        Assert.Contains(selected.Reference, source.Opened);
        Assert.DoesNotContain(rejected.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.Null(lifetime.CleanupFailure);
        Assert.Equal(original, bytes);
    }

    /// <summary>Equal source bytes cannot alias different outfit occurrences, option choices or original source owners.</summary>
    [Fact]
    public async Task CacheIdentityRetainsSourceAndSelectedOccurrenceIndependentlyOfBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var firstRequest = Request(catalog, body.Reference, "1");
        var secondRequest = Request(catalog, body.Reference, "2");
        var first = await PrepareAsync(firstRequest, token);
        var second = await PrepareAsync(secondRequest, token);
        var repeatRequest = Request(catalog, body.Reference, "1");
        var repeat = await PrepareAsync(repeatRequest, token);

        Assert.NotEqual(first.ContentHash, second.ContentHash);
        Assert.NotEqual(Key(firstRequest, first), Key(secondRequest, second));
        Assert.Equal(first.ContentHash, repeat.ContentHash);
        Assert.Equal(Key(firstRequest, first), Key(repeatRequest, repeat));
        // Hold the same prepared bytes fixed to isolate the option contribution to the real key boundary.
        Assert.NotEqual(Key(firstRequest, first), Key(secondRequest, first));

        await using var other = new ArchiveModelTestSource();
        var otherBody = other.Add("models", "body.gr2", bytes);
        other.Add("outfits", "coat.gr2", bytes);
        var otherRequest = Request(AssetBrowserCatalog.FromArchive(other), otherBody.Reference, "1");
        var otherPrepared = await PrepareAsync(otherRequest, token);
        Assert.NotEqual(Key(firstRequest, first), Key(otherRequest, otherPrepared));
        Assert.NotEqual(Key(firstRequest, first), Key(otherRequest, first));
        Assert.Equal(0, source.ActiveStreams);
        Assert.Equal(0, other.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.False(other.Disposed);
    }

    /// <summary>Changes to either consumed model invalidate the same catalog key and retain the changed authored inverse.</summary>
    /// <param name="outfitChanged">Whether the original companion or primary model changes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameLengthPrimaryOrOutfitBytesInvalidateAppearance(bool outfitChanged)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bodyBytes = BfbbOutfitModelSourceTests.ModelBytes();
        var outfitBytes = bodyBytes.ToArray();
        var changedBytes = ChangedInverseBytes();
        Assert.Equal(bodyBytes.Length, changedBytes.Length);
        var body = source.Add("models", "body.gr2", bodyBytes);
        var outfit = source.Add("outfits", "coat.gr2", outfitBytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var beforeRequest = Request(catalog, body.Reference, "1");
        var before = await PrepareAsync(beforeRequest, token);
        changedBytes.CopyTo(outfitChanged ? outfitBytes : bodyBytes, 0);
        var afterRequest = Request(catalog, body.Reference, "1");

        var after = await PrepareAsync(afterRequest, token);

        Assert.Same(catalog, afterRequest.Source);
        Assert.Equal(beforeRequest.Reference, afterRequest.Reference);
        Assert.Equal(bodyBytes.Length, catalog.GetEntry(body.Reference).Length);
        Assert.Equal(outfitBytes.Length, catalog.GetEntry(outfit.Reference).Length);
        Assert.NotEqual(before.ContentHash, after.ContentHash);
        Assert.NotEqual(Key(beforeRequest, before), Key(afterRequest, after));
        var skinIndex = outfitChanged ? 1 : 0;
        Assert.NotEqual(before.Model.SharedScene!.Skins[skinIndex].InverseBindMatrices[0],
            after.Model.SharedScene!.Skins[skinIndex].InverseBindMatrices[0]);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>A real folder's unchanged path, length and timestamp cannot hide a consumed outfit byte change.</summary>
    [Fact]
    public async Task SamePathSizeAndTimestampOutfitChangeInvalidatesFolderArtwork()
    {
        var token = TestContext.Current.CancellationToken;
        var parent = Path.GetFullPath(Path.Combine("TestOutput", "bfbb-outfit-thumbnail-tests"));
        var root = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        try
        {
            var models = Directory.CreateDirectory(Path.Combine(root, "models")).FullName;
            var outfits = Directory.CreateDirectory(Path.Combine(root, "outfits")).FullName;
            var bodyPath = Path.Combine(models, "body.gr2");
            var outfitPath = Path.Combine(outfits, "coat.gr2");
            var bytes = BfbbOutfitModelSourceTests.ModelBytes();
            var changed = ChangedInverseBytes();
            Assert.Equal(bytes.Length, changed.Length);
            await File.WriteAllBytesAsync(bodyPath, bytes, token);
            await File.WriteAllBytesAsync(outfitPath, bytes, token);
            var timestamp = File.GetLastWriteTimeUtc(outfitPath);
            var length = new FileInfo(outfitPath).Length;
            await using var source = new FolderAssetSource(root);
            var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
            var body = Assert.Single(catalog.Catalog, static item => item.OriginalPath == "models/body.gr2");
            var catalogHash = catalog.CatalogFingerprint;
            var firstRequest = Request(catalog, body.Reference, null);
            var first = await PrepareAsync(firstRequest, token);

            await File.WriteAllBytesAsync(outfitPath, changed, token);
            File.SetLastWriteTimeUtc(outfitPath, timestamp);
            var secondRequest = Request(catalog, body.Reference, null);
            var second = await PrepareAsync(secondRequest, token);

            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(outfitPath));
            Assert.Equal(length, new FileInfo(outfitPath).Length);
            Assert.Equal(catalogHash, catalog.CatalogFingerprint);
            Assert.Equal(firstRequest.Reference, secondRequest.Reference);
            Assert.NotEqual(first.ContentHash, second.ContentHash);
            Assert.NotEqual(Key(firstRequest, first), Key(secondRequest, second));
            Assert.NotEqual(first.Model.SharedScene!.Skins[1].InverseBindMatrices[0],
                second.Model.SharedScene!.Skins[1].InverseBindMatrices[0]);
            await using var stillBorrowed = await source.OpenReadAsync(body.Reference, token);
            Assert.Equal(bytes.Length, stillBorrowed.Length);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Assert.Equal(parent, Path.GetDirectoryName(Path.GetFullPath(root)));
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Immutable row identities change for outfit paths and occurrences, and clearing both restores the source default.</summary>
    [Fact]
    public void ModelRequestEqualityIncludesOutfitChoicesAndExplicitReset()
    {
        var original = new ModelPreviewRequest(ModelSource.Granny2, "models/body.gr2", "body");
        var selected = original with { BfbbOutfitSource = "./outfits/coat.gr2", BfbbOutfitOccurrence = "1" };
        var same = original with { BfbbOutfitSource = "./outfits/coat.gr2", BfbbOutfitOccurrence = "1" };
        var otherPath = selected with { BfbbOutfitSource = "./outfits/hat.gr2" };
        var otherOccurrence = selected with { BfbbOutfitOccurrence = "2" };
        var requests = new HashSet<ModelPreviewRequest> { original, selected, same, otherPath, otherOccurrence };

        Assert.Equal(selected, same);
        Assert.NotEqual(original, selected);
        Assert.NotEqual(selected, otherPath);
        Assert.NotEqual(selected, otherOccurrence);
        Assert.Equal(4, requests.Count);
        Assert.Equal(original, selected with { BfbbOutfitSource = null, BfbbOutfitOccurrence = null });
        Assert.Null(original.BfbbOutfitSource);
        Assert.Null(original.BfbbOutfitOccurrence);
        var explicitBind = original with { ExplicitBindPose = true };
        Assert.NotEqual(original, explicitBind);
        Assert.Equal(original, explicitBind with { ExplicitBindPose = false });
    }

    /// <summary>The standalone physical builder cannot silently ignore selected outfit fields without a retained catalog.</summary>
    /// <param name="orphanOccurrence">Whether only an unsupported occurrence field is present.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhysicalBuilderRefusesOutfitWithoutRetainedSource(bool orphanOccurrence)
    {
        var request = new ModelPreviewRequest(ModelSource.Granny2, "missing.gr2", "body",
            BfbbOutfitSource: orphanOccurrence ? null : "./outfits/coat.gr2",
            BfbbOutfitOccurrence: orphanOccurrence ? "1" : null);
        var token = TestContext.Current.CancellationToken;

        var previewFailure = Assert.Throws<NotSupportedException>(() => ModelPreviewBuilder.Prepare(request, cancellationToken: token));
        var thumbnailFailure = Assert.Throws<NotSupportedException>(() => ModelPreviewBuilder.PrepareThumbnail(request, null, token));

        Assert.Contains("retained-source thumbnail operation", previewFailure.Message, StringComparison.Ordinal);
        Assert.Contains("retained-source thumbnail operation", thumbnailFailure.Message, StringComparison.Ordinal);
    }

    /// <summary>Invalid and ambiguous selections fail through the registered reader instead of producing base-only artwork.</summary>
    /// <param name="selection">The malformed explicit reader selection.</param>
    [Theory]
    [InlineData("empty")]
    [InlineData("orphan")]
    [InlineData("missing")]
    [InlineData("ambiguous")]
    public async Task InvalidSelectionNeverPublishesBaseOnlyArtwork(string selection)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        var options = selection switch
        {
            "empty" => BfbbOutfitModelSourceTests.Options(" ", null),
            "orphan" => new Dictionary<string, string> { [GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "1" },
            "missing" => BfbbOutfitModelSourceTests.Options("./outfits/missing.gr2", null),
            _ => BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", null)
        };
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: options, readLifetime: lifetime);

        var failure = await Record.ExceptionAsync(() => PrepareAsync(request, token));

        if (selection is "empty" or "orphan") { Assert.IsType<ArgumentException>(failure); }
        else { Assert.IsType<InvalidDataException>(failure); }
        Assert.All(source.Opened, reference => Assert.Equal(body.Reference, reference));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
    }

    /// <summary>Cancellation before work or at the actual companion open preserves its token and drains every opened cursor.</summary>
    /// <param name="beforeRead">Whether cancellation precedes all source admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationRetiresReadersAndLeavesOriginalSourceBorrowed(bool beforeRead)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", "1"), readLifetime: lifetime);
        if (beforeRead) { await cancellation.CancelAsync(); }
        else
        {
            source.OnOpened = reference =>
            {
                if (reference == outfit.Reference) { cancellation.Cancel(); }
            };
        }

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PrepareAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        if (beforeRead) { Assert.Empty(source.Opened); }
        else { Assert.Contains(outfit.Reference, source.Opened); }
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
    }

    /// <summary>The real observed thumbnail reader preserves a failed child and its source through explicit retirement retries.</summary>
    /// <param name="failRead">Whether the original child also fails before parsing.</param>
    /// <param name="preflight">Whether the failing cursor is the bounded header or the admitted outfit payload.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FailedChildRetirementRemainsAheadOfSourceUntilActualRetrySucceeds(bool failRead, bool preflight)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", "1"), readLifetime: lifetime);
        var readFailure = failRead ? new IOException("original thumbnail outfit read failed") : null;
        ArchiveBfbbPreviewStream? child = null;
        var outfitOpens = 0;
        source.WrapRead = (reference, input) =>
        {
            if (reference != outfit.Reference) { return input; }
            if (++outfitOpens != (preflight ? 1 : 2)) return input;
            child = new ArchiveBfbbPreviewStream(input, 2, readFailure);
            return child;
        };
        var owner = new ModelExportInputOwner(source);
        try
        {
            IOException failure;
            try { failure = await Assert.ThrowsAsync<IOException>(() => PrepareAsync(request, token)); }
            finally
            {
                var resources = new List<IAsyncDisposable>(2);
                if (lifetime.UnretiredInput is { } input) { resources.Add(input); }
                if (lifetime.UnretiredCache is { } cache) { resources.Add(cache); }
                owner.CaptureReturnedResources(resources);
            }
            if (readFailure is not null) { Assert.Same(readFailure, failure); }
            else { Assert.Contains("retirement failed", failure.Message, StringComparison.Ordinal); }
            Assert.Null(lifetime.UnretiredInput);
            Assert.IsType<AseModelReadCache>(lifetime.UnretiredCache);
            Assert.NotNull(child);
            Assert.Equal(1, child.DisposalAttempts);
            Assert.Equal(1, source.ActiveStreams);
            Assert.False(source.Disposed);

            await Assert.ThrowsAsync<IOException>(() => owner.DisposeAsync().AsTask());
            Assert.Equal(2, child.DisposalAttempts);
            Assert.Equal(1, source.ActiveStreams);
            Assert.False(source.Disposed);
            await owner.DisposeAsync();
            await owner.DisposeAsync();
            Assert.Equal(3, child.DisposalAttempts);
            Assert.Equal(0, source.ActiveStreams);
            Assert.True(source.Disposed);
        }
        finally
        {
            await lifetime.RetireAsync();
            await owner.DisposeAsync();
        }
    }

    /// <summary>Captures a fresh one-read lifetime while preserving the same original catalog and exact outfit occurrence.</summary>
    private static ArchiveModelPreviewRequest Request(AssetBrowserCatalog catalog, AssetReference body, string? occurrence) =>
        new(catalog, body, readerOptions: BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", occurrence),
            readLifetime: new ModelReadLifetime());

    /// <summary>Calls the production thumbnail reader with the existing deterministic admission observer.</summary>
    private static Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelPreviewRequest request, CancellationToken token) =>
        new ArchiveModelThumbnailOperation(AmpleGate()).ExecuteAsync(request, token);

    /// <summary>Requires a real persistent key, preventing null identities from making invalidation comparisons pass accidentally.</summary>
    private static string Key(ArchiveModelPreviewRequest request, ModelThumbnailPreparation prepared) =>
        Assert.IsType<ThumbnailCacheKey>(ArchiveModelThumbnailIdentity.Create(request, prepared, 0, 128)).Digest;

    /// <summary>Uses the existing synthetic original-layout writer with one independently authored source-inverse change.</summary>
    private static byte[] ChangedInverseBytes() => GrannyModelSourceFixture.Encode(
        Gr2BindShearFixture.Create(true, Matrix4x4.CreateTranslation(.5f, 0, 0), includeEmptyTextures: true));

    /// <summary>Supplies the existing gate with ample fixed capacity without observing current machine pressure.</summary>
    private static ModelMemoryGate AmpleGate() => new(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024));
}

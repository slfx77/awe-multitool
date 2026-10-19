// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises explicit outfit preview through original catalog reads, admission and retryable input ownership.</summary>
public sealed class ArchiveBfbbOutfitPreviewTests
{
    /// <summary>An outfit cannot start without a caller that can retain failed reader/cache retirement.</summary>
    [Fact]
    public async Task OutfitRequiresCallerLifetimeBeforeAnyPayloadRead()
    {
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var failure = Assert.Throws<ArgumentException>(() => new ArchiveModelPreviewRequest(
            AssetBrowserCatalog.FromArchive(source), body.Reference, readerOptions: Options("1")));
        Assert.Equal("readLifetime", failure.ParamName);
        Assert.Empty(source.Opened);
    }

    /// <summary>The explicit projected occurrence selects the authored outfit and never opens its malformed equal-name peer.</summary>
    /// <param name="first">Whether the first equal-name occurrence contains the selected valid model.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewComposesOnlyExactSelectedOutfitAndRetiresReaders(bool first)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var one = source.Add("outfits", "coat.gr2", first ? bytes : [0xff]);
        var two = source.Add("outfits", "coat.gr2", first ? [0xfe] : bytes);
        var selected = first ? one : two;
        var rejected = first ? two : one;
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options(first ? "1" : "2"), readLifetime: lifetime);

        var prepared = await ArchiveModelPreviewOperation.PrepareAsync(request, token, memoryGate: AmpleGate());

        var scene = Assert.IsType<Slfx77.Multitool.Core.Models.ModelDocument>(prepared.SharedScene);
        Assert.Equal("awt.bfbb.appearance", scene.SourceFormat);
        Assert.Equal(2, scene.Meshes.Sum(mesh => mesh.Primitives.Count));
        Assert.Equal(6, scene.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Vertices.Count)));
        Assert.Equal(2, prepared.Triangles);
        Assert.Contains(selected.Reference, source.Opened);
        Assert.DoesNotContain(rejected.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>Read failures remain primary while failed child cleanup retains the source ahead of explicit ordered retries.</summary>
    /// <param name="failRead">Whether the child read fails independently of its disposal.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedChildRetirementKeepsSourceUntilExplicitOwnerRetry(bool failRead)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var lifetime = new ModelReadLifetime();
        var owner = new ModelExportInputOwner(source);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: lifetime);
        var readFailure = failRead ? new IOException("original outfit read failure") : null;
        ArchiveBfbbPreviewStream? child = null;
        try
        {
            IOException failure;
            try
            {
                failure = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(request, token,
                    (reference, input) =>
                    {
                        if (reference != outfit.Reference) { return input; }
                        child = new ArchiveBfbbPreviewStream(input, 2, readFailure);
                        return child;
                    }, AmpleGate()));
            }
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
            Assert.False(source.Disposed);
            Assert.Equal(1, source.ActiveStreams);

            await Assert.ThrowsAsync<IOException>(() => owner.DisposeAsync().AsTask());
            Assert.False(source.Disposed);
            Assert.Equal(2, child.DisposalAttempts);
            await owner.DisposeAsync();
            Assert.True(source.Disposed);
            Assert.Equal(3, child.DisposalAttempts);
            Assert.Equal(0, source.ActiveStreams);
        }
        finally
        {
            await lifetime.RetireAsync();
            await owner.DisposeAsync();
        }
    }

    /// <summary>Admission observation failure precedes outfit decoding and preserves its original failure identity.</summary>
    [Fact]
    public async Task AdmissionFailureDoesNotOpenOutfit()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: lifetime);
        var failure = new IOException("memory observation unavailable");
        var gate = new ModelMemoryGate(() => throw failure);

        var observed = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(
            request, token, memoryGate: gate));

        Assert.Same(failure, observed);
        Assert.DoesNotContain(outfit.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation before preparation opens neither the base model nor its outfit.</summary>
    [Fact]
    public async Task PreCanceledPreviewDoesNotOpenAnyPayload()
    {
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: new ModelReadLifetime());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArchiveModelPreviewOperation.PrepareAsync(
            request, cancellation.Token, memoryGate: AmpleGate()));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Empty(source.Opened);
    }

    /// <summary>Selected artwork now composes the explicit outfit through its retained lifetime instead of dropping it or refusing all outfits.</summary>
    [Fact]
    public async Task ThumbnailUsesExplicitOutfitAndCallerRetainedLifetime()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: lifetime);

        var result = await new ArchiveModelThumbnailOperation(AmpleGate()).ExecuteAsync(request, token);

        Assert.Equal("awt.bfbb.appearance", result.Model.SharedScene!.SourceFormat);
        Assert.Equal(2, result.Model.Triangles);
        Assert.NotNull(result.ContentHash);
        Assert.Null(result.Animation);
        Assert.Null(result.IdleBinding);
        Assert.Contains(body.Reference, source.Opened);
        Assert.Contains(outfit.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>Uses the same source-relative selection and projected original occurrence as production preview.</summary>
    private static Dictionary<string, string> Options(string occurrence) =>
        BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", occurrence);

    /// <summary>Provides measured ample synthetic capacity without querying the machine or launching a tool.</summary>
    private static ModelMemoryGate AmpleGate() => new(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024));
}

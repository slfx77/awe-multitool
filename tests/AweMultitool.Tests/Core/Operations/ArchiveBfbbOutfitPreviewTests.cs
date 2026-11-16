// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Models;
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
    /// <param name="preflight">Whether the fault belongs to the bounded header cursor instead of the admitted child payload.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FailedChildRetirementKeepsSourceUntilExplicitOwnerRetry(bool failRead, bool preflight)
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
        var outfitOpens = 0;
        try
        {
            IOException failure;
            try
            {
                failure = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(request, token,
                    (reference, input) =>
                    {
                        if (reference != outfit.Reference) { return input; }
                        if (++outfitOpens != (preflight ? 1 : 2)) { return input; }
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

    /// <summary>Admission failure permits only the bounded complete header, never outfit decoding, and preserves its original identity.</summary>
    [Fact]
    public async Task AdmissionFailureReadsOnlyBoundedOutfitHeader()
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
        var outfitReads = new List<ArchiveBfbbPreviewStream>();

        var observed = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(
            request, token, (reference, input) =>
            {
                if (reference != outfit.Reference) return input;
                var tracked = new ArchiveBfbbPreviewStream(input, 0, null);
                outfitReads.Add(tracked);
                return tracked;
            }, gate));

        Assert.Same(failure, observed);
        var header = Assert.Single(outfitReads);
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x10, 4)), header.BytesRead);
        Assert.True(header.BytesRead < bytes.Length);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>Small exact original inputs compose within realistic capacity while retaining Shared's fixed reserve.</summary>
    [Fact]
    public async Task BoundedOutfitPreviewFitsEightGiBWithExistingReserve()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: lifetime);

        var result = await ArchiveModelPreviewOperation.PrepareAsync(request, token,
            memoryGate: new ModelMemoryGate(static () => new ModelMemorySample(8L * 1024 * 1024 * 1024)));

        Assert.Equal("awt.bfbb.appearance", result.SharedScene!.SourceFormat);
        Assert.Equal(2, result.Triangles);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
    }

    /// <summary>A source expansion-header change after admission is rejected before decoding or composing that outfit.</summary>
    [Fact]
    public async Task ChangedOutfitHeaderAfterAdmissionIsRejectedAndRetired()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var outfitBytes = BfbbOutfitModelSourceTests.ModelBytes();
        source.Add("outfits", "coat.gr2", outfitBytes);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference,
            readerOptions: Options("1"), readLifetime: lifetime);
        var changed = 0;
        var gate = new ModelMemoryGate(() =>
        {
            if (Interlocked.Exchange(ref changed, 1) == 0)
            {
                var sectionStart = checked(32 + (int)BinaryPrimitives.ReadUInt32LittleEndian(outfitBytes.AsSpan(0x2c, 4)));
                BinaryPrimitives.WriteUInt32LittleEndian(outfitBytes.AsSpan(sectionStart + 12, 4), 512 * 1024 * 1024);
            }
            return new ModelMemorySample(8L * 1024 * 1024 * 1024);
        });

        var failure = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(request, token,
            memoryGate: gate));

        Assert.Contains("changed after memory admission", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>The bounded path never acquires retryable header cursors without a caller able to retain them.</summary>
    [Fact]
    public async Task GatedPreviewWithoutCallerLifetimeDoesNotAcquireHeaderCursors()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), body.Reference);
        var failure = new IOException("memory observation unavailable");

        var observed = await Assert.ThrowsAsync<IOException>(() => ArchiveModelPreviewOperation.PrepareAsync(request, token,
            memoryGate: new ModelMemoryGate(() => throw failure)));

        Assert.Same(failure, observed);
        Assert.Equal(body.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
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

    /// <summary>Outfit changes and default restoration retain the independent explicit clip or bind-pose selection.</summary>
    /// <param name="clip">Whether the base uses an explicit clip instead of the explicit bind pose.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparedOutfitAndDefaultKeepAnimationAndRetireReaders(bool clip)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        source.Add("outfits", "coat.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        source.Add("clips", "idle.gr2", Gr2RootPlacementFixture.Create());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var options = Options("1");
        options[clip ? GrannyModelSourceOptions.AnimationSourceOption : GrannyModelSourceOptions.OwnAnimationOption] =
            clip ? "./clips/idle.gr2" : "false";
        var lifetime = new ModelReadLifetime();
        var chosen = await PrepareChoiceAsync(catalog, body.Reference, options, lifetime, token);
        Assert.Equal(2, chosen.Model.Triangles);
        Assert.Equal(clip ? 1 : 0, chosen.Model.SharedScene!.Animations.Count);
        Assert.Equal("1", chosen.ReaderOptions![GrannyModelSourceOptions.BfbbOutfitOccurrenceOption]);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);

        var defaults = new Dictionary<string, string>(options, StringComparer.Ordinal);
        defaults.Remove(GrannyModelSourceOptions.BfbbOutfitSourceOption);
        defaults.Remove(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption);
        var defaultLifetime = new ModelReadLifetime();
        var restored = await PrepareChoiceAsync(catalog, body.Reference, defaults, defaultLifetime, token);
        Assert.Equal(1, restored.Model.Triangles);
        Assert.Equal(clip ? 1 : 0, restored.Model.SharedScene!.Animations.Count);
        Assert.False(restored.ReaderOptions!.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption));
        Assert.Equal(clip ? "./clips/idle.gr2" : "false",
            restored.ReaderOptions[clip ? GrannyModelSourceOptions.AnimationSourceOption : GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(defaultLifetime.UnretiredInput);
        Assert.Null(defaultLifetime.UnretiredCache);
        // Successful results contain their own geometry/clip data; publication needs no second source read.
        await source.DisposeAsync();
        foreach (var result in new[] { chosen, restored })
        {
            var scene = Assert.IsType<ModelDocument>(result.Model.SharedScene);
            var evaluator = ScenePoseEvaluator.CreateSourceSpace(scene, token);
            var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
            if (clip)
            {
                evaluator.EvaluateClip(pose, 0, .5f, token);
            }
            else
            {
                evaluator.EvaluateRest(pose, token);
            }
            Assert.NotEmpty(pose.GetWorldPositions(0).ToArray());
        }
    }

    /// <summary>Actual missing, malformed and self-referential outfit reads cannot publish over an admitted appearance.</summary>
    /// <param name="failure">The real reader refusal, rather than a mock preparation exception.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("self")]
    public async Task RejectedOutfitChoicePreservesPreparedAppearance(string failure)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        source.Add("outfits", "coat.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        source.Add("outfits", "bad.gr2", [0xff]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var previous = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), new(), token);
        var presented = previous;
        var path = failure switch
        {
            "self" => "./models/body.gr2",
            "malformed" => "./outfits/bad.gr2",
            _ => "./outfits/missing.gr2"
        };
        var options = BfbbOutfitModelSourceTests.Options(path, null);
        var lifetime = new ModelReadLifetime();
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            presented = await PrepareChoiceAsync(catalog, body.Reference, options, lifetime, token);
        });
        Assert.Same(previous, presented);
        Assert.Equal("./outfits/coat.gr2", presented.ReaderOptions![GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal(2, presented.Model.Triangles);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation in an outfit or default read cannot replace the existing scene or captured export options.</summary>
    /// <param name="sourceDefault">Whether the canceled candidate restores the ordinary source-default model.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledOutfitOrDefaultChoicePreservesPreparedAppearance(bool sourceDefault)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var outfit = source.Add("outfits", "coat.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var previous = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), new(), token);
        var presented = previous;
        var lifetime = new ModelReadLifetime();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        var reached = false;
        source.OnOpened = reference =>
        {
            if (reference == (sourceDefault ? body.Reference : outfit.Reference))
            {
                reached = true;
                canceled.Cancel();
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            presented = await PrepareChoiceAsync(catalog, body.Reference, sourceDefault ? new Dictionary<string, string>() : Options("1"),
                lifetime, canceled.Token);
        });
        Assert.True(reached);
        Assert.Same(previous, presented);
        Assert.Equal(2, presented.Model.Triangles);
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
    }

    /// <summary>A failed reader/cache retirement cannot return a candidate; the caller can still retire its exact handles.</summary>
    [Fact]
    public async Task OutfitChoiceRetirementFailurePreservesPriorPreparationAndRetryOwner()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var outfit = source.Add("outfits", "coat.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var previous = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), new(), token);
        var presented = previous;
        var lifetime = new ModelReadLifetime();
        ArchiveBfbbPreviewStream? failed = null;
        var opens = 0;
        source.WrapRead = (reference, input) =>
        {
            if (reference != outfit.Reference || ++opens != 2)
            {
                return input;
            }
            failed = new ArchiveBfbbPreviewStream(input, 1, null);
            return failed;
        };
        try
        {
            await Assert.ThrowsAsync<IOException>(async () =>
            {
                presented = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), lifetime, token);
            });
            Assert.Same(previous, presented);
            Assert.NotNull(failed);
            Assert.Equal(1, failed.DisposalAttempts);
            Assert.Equal(1, source.ActiveStreams);
            Assert.NotNull(lifetime.UnretiredCache);
            Assert.False(source.Disposed);
        }
        finally
        {
            await lifetime.RetireAsync();
        }
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredCache);
        Assert.Equal(2, failed!.DisposalAttempts);
        Assert.Equal(2, presented.Model.Triangles);
    }

    /// <summary>The actual latest-only worker discards a completed late outfit before applying a newer default restoration.</summary>
    [Fact]
    public async Task SupersededPreparedOutfitCannotReplaceNewerDefault()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        source.Add("outfits", "coat.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var previous = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), new(), token);
        var presented = previous;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var worker = new LatestOnlyJob(maximumConcurrency: 1);
        var publications = 0;
        var old = worker.RunOnContextAsync(async candidateToken =>
        {
            var prepared = await PrepareChoiceAsync(catalog, body.Reference, Options("1"), new(), candidateToken);
            ready.SetResult();
            // Deliberately return a complete managed result late, even after replacement cancels its job.
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            return prepared;
        }, result => { presented = result; publications++; }, token);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.Equal(0, source.ActiveStreams);
        var current = worker.RunOnContextAsync(
            candidateToken => PrepareChoiceAsync(catalog, body.Reference, new Dictionary<string, string>(), new(), candidateToken),
            result => { presented = result; publications++; }, token);
        Assert.Same(previous, presented);
        release.SetResult();
        await Task.WhenAll(old, current).WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.Equal(1, publications);
        Assert.Equal(1, presented.Model.Triangles);
        Assert.False(presented.ReaderOptions!.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Outfit and captured reader options must identify the same exact selection before any payload can open.</summary>
    [Fact]
    public async Task MismatchedOutfitChoiceDoesNotReadSource()
    {
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var request = new ModelPreviewRequest(ModelSource.Granny2, "body.gr2", "body",
            BfbbOutfitSource: "./outfits/other.gr2");
        var retained = new ArchiveModelPreviewRequest(catalog, body.Reference, readerOptions: Options("1"), readLifetime: new());
        await Assert.ThrowsAsync<ArgumentException>(async () => await ModelAnimationPreparation.CreateOutfitAsync(
            request, null, retained, true, AmpleGate(), TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
    }

    /// <summary>Uses the same candidate factory as the UI with the real retained reader and a deterministic existing memory observation.</summary>
    /// <param name="catalog">Exact borrowed source catalog.</param><param name="body">Selected body occurrence.</param>
    /// <param name="options">Captured outfit/default and independent animation choices.</param><param name="lifetime">Caller-owned failed cleanup.</param>
    /// <param name="token">Actual candidate cancellation.</param><returns>Completed source-independent appearance.</returns>
    private static Task<ModelAnimationPreparation> PrepareChoiceAsync(AssetBrowserCatalog catalog, AssetReference body,
        IReadOnlyDictionary<string, string> options, ModelReadLifetime lifetime, CancellationToken token)
    {
        var request = new ModelPreviewRequest(ModelSource.Granny2, "models/body.gr2", "body",
            AnimationPath: options.GetValueOrDefault(GrannyModelSourceOptions.AnimationSourceOption),
            BfbbOutfitSource: options.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitSourceOption),
            BfbbOutfitOccurrence: options.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption),
            ExplicitBindPose: options.GetValueOrDefault(GrannyModelSourceOptions.OwnAnimationOption) == "false");
        return ModelAnimationPreparation.CreateOutfitAsync(request, null,
            new ArchiveModelPreviewRequest(catalog, body, readerOptions: options, readLifetime: lifetime),
            true, AmpleGate(), token);
    }

    /// <summary>Uses the same source-relative selection and projected original occurrence as production preview.</summary>
    private static Dictionary<string, string> Options(string occurrence) =>
        BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", occurrence);

    /// <summary>Provides measured ample synthetic capacity without querying the machine or launching a tool.</summary>
    private static ModelMemoryGate AmpleGate() => new(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024));
}

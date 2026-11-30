// SPDX-License-Identifier: 0BSD
using System.IO.Compression;
using System.Runtime.CompilerServices;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises source-owner retention after actual package, JSON and inspection readers repeatedly fail retirement.</summary>
public sealed class ModelSourceExportInputOwnerTests
{
    /// <summary>Package publication survives repeated reader cleanup failure while its original source stays retained.</summary>
    /// <param name="observerThrows">Whether the result observer fails after receiving publication and cleanup evidence.</param>
    /// <returns>Completion after the existing job returns its owner and one explicit retry closes the original source.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageRetainsFailedInputAndSourceBeyondObserverFailure(bool observerThrows)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures: 2);
        var input = Input(source, directory.Root);
        var path = Path.Combine(directory.Root, "actor.blender.zip");
        var package = ModelWorkflow.CreatePackageRequest(input, path, new ModelConvertOptions("blend"), .01,
            cancellationToken: token);
        var owner = new ModelExportInputOwner(source);
        ModelPackageResult? observed = null;
        var observerFailure = new InvalidOperationException("Package result observer failed.");
        var request = new ModelExportJobRequest(package, result =>
        {
            observed = result;
            Assert.False(source.Disposed);
            Assert.Same(source.Inputs[1], result.UnretiredInput);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            if (observerThrows) throw observerFailure;
        }, owner);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            owner, token);

        var packaged = Assert.IsType<ModelPackageResult>(observed);
        Assert.Equal(OperationJobOutcome.Faulted, terminal.Outcome);
        Assert.Same(observerThrows ? observerFailure : null, terminal.ExecutionFailure);
        Assert.Same(source.RetirementFailure, terminal.CleanupFailure);
        Assert.Same(owner, terminal.FailedInputOwner);
        Assert.Equal(ModelItemOutcome.Converted, packaged.Outcome);
        Assert.Equal(1, packaged.ExitCode);
        Assert.Contains(source.RetirementFailure.Message, packaged.CleanupFailure, StringComparison.Ordinal);
        Assert.Equal(new FileInfo(path).Length, packaged.BytesWritten);
        Assert.True(packaged.BytesWritten > 0);
        if (observerThrows) Assert.Empty(terminal.Results);
        else Assert.True(Assert.Single(terminal.Results).Result);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.True(source.Inputs[1].CanRead);
        Assert.False(source.Inputs[0].CanRead);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.SourceRetirements);
        await using (var archive = await ZipFile.OpenReadAsync(path, token))
            Assert.NotNull(archive.GetEntry("manifest.json"));

        await job.DisposeAsync();
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        await terminal.FailedInputOwner!.DisposeAsync();
        await owner.DisposeAsync();

        Assert.Equal(3, source.Inputs[1].RetirementAttempts);
        Assert.Equal(1, source.SourceRetirements);
        Assert.True(source.Disposed);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.Equal(ModelItemOutcome.Converted, packaged.Outcome);
        Assert.Equal(1, packaged.ExitCode);
        Assert.True(File.Exists(path));
    }

    /// <summary>Cleanup recovery never publishes JSON whose original dump reported failed reader retirement.</summary>
    /// <param name="failures">One failure recovers during job retirement; two require an explicit retained-owner retry.</param>
    /// <param name="observerThrows">Whether reporting the original dump failure also throws.</param>
    /// <returns>Completion after source recovery with no final JSON or abandoned staging file.</returns>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task JsonRefusesPublicationAndRetainsRepeatedCleanupFailure(int failures, bool observerThrows)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures);
        var path = Path.Combine(directory.Root, "actor.json");
        var dump = new ModelSourceDumpRequest(Input(source, directory.Root), path);
        var owner = new ModelExportInputOwner(source);
        Exception? reported = null;
        var observerFailure = new InvalidOperationException("JSON failure observer failed.");
        Action<Exception>? report = observerThrows ? error =>
        {
            reported = error;
            Assert.False(source.Disposed);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            throw observerFailure;
        }
        : null;
        var request = new ModelExportJobRequest(dump, report, owner);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            owner, token);

        Assert.Equal(OperationJobOutcome.Faulted, terminal.Outcome);
        Assert.Empty(terminal.Results);
        var dumpFailure = Assert.IsType<InvalidDataException>(observerThrows ? reported : terminal.ExecutionFailure);
        Assert.Contains(source.RetirementFailure.Message, dumpFailure.Message, StringComparison.Ordinal);
        if (observerThrows) Assert.Same(observerFailure, terminal.ExecutionFailure);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(directory.Root, ".multitool-export-*.tmp", SearchOption.AllDirectories));
        if (failures == 2)
        {
            Assert.Same(source.RetirementFailure, terminal.CleanupFailure);
            Assert.Same(owner, terminal.FailedInputOwner);
            Assert.False(source.Disposed);
            Assert.Equal(0, source.SourceRetirements);
            Assert.True(source.Inputs[1].CanRead);
            await job.DisposeAsync();
            Assert.Equal(2, source.Inputs[1].RetirementAttempts);
            await terminal.FailedInputOwner!.DisposeAsync();
        }
        else
        {
            Assert.Null(terminal.CleanupFailure);
            Assert.Null(terminal.FailedInputOwner);
        }
        await owner.DisposeAsync();

        Assert.True(source.Disposed);
        Assert.Equal(1, source.SourceRetirements);
        Assert.Equal(failures + 1, source.Inputs[1].RetirementAttempts);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(directory.Root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Real inspection metadata or its cancellation cannot release the original source after reader cleanup fails.</summary>
    /// <param name="cancelPresentation">Whether selection cancellation stops the actual metadata presentation constructor.</param>
    /// <returns>Completion after a retained cleanup retry closes the same input and source without another read.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InspectionRetainsOriginalSourceThroughPresentationCancellation(bool cancelPresentation)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures: 2);
        using var selection = CancellationTokenSource.CreateLinkedTokenSource(token);
        var request = ModelWorkflow.CreateInspectionRequest(Input(source, directory.Root), .01,
            cancellationToken: token);
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(), Memory());
        var owner = new ModelExportInputOwner(source);
        var cleanup = new RetainedAsyncDisposal();
        ModelInfoResult? observed = null;
        ModelInfoPresentation? presentation = null;

        var running = cleanup.RunOwnedAsync(async () =>
        {
            observed = await operation.ExecuteAsync(request, token);
            owner.Capture(observed);
            Assert.False(source.Disposed);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            if (cancelPresentation) await selection.CancelAsync();
            var domain = new InspectionDomain(source, 7, source.Entry, typeof(ModelInfoResult), typeof(AssetEntry), 0);
            presentation = new ModelInfoPresentation(observed, domain, selection.Token);
        }, owner);

        if (cancelPresentation)
        {
            var aggregate = await Assert.ThrowsAsync<AggregateException>(() => running);
            Assert.Equal(2, aggregate.InnerExceptions.Count);
            var canceled = Assert.IsAssignableFrom<OperationCanceledException>(aggregate.InnerExceptions[0]);
            Assert.Equal(selection.Token, canceled.CancellationToken);
            Assert.Same(source.RetirementFailure, aggregate.InnerExceptions[1]);
            Assert.Null(presentation);
        }
        else
        {
            Assert.Same(source.RetirementFailure, await Assert.ThrowsAsync<IOException>(() => running));
            Assert.NotNull(presentation);
        }
        var result = Assert.IsType<ModelInfoResult>(observed);
        Assert.Equal(ModelInfoStatus.Completed, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(source.Entry.Reference, result.Reference);
        Assert.NotNull(result.Document);
        var diagnostic = result.CleanupFailure;
        Assert.Contains(source.RetirementFailure.Message, diagnostic, StringComparison.Ordinal);
        Assert.Same(source.Inputs[1], result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Equal(2, source.Inputs.Count);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.True(cleanup.HasPending);
        Assert.True(source.Inputs[1].CanRead);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.SourceRetirements);

        await cleanup.RetryFailedAsync();
        await cleanup.RetryFailedAsync();

        Assert.False(cleanup.HasPending);
        Assert.True(source.Disposed);
        Assert.Equal(1, source.SourceRetirements);
        Assert.Equal(2, source.Inputs.Count);
        Assert.Equal(3, source.Inputs[1].RetirementAttempts);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.Equal(diagnostic, result.CleanupFailure);
        Assert.Equal(ModelInfoStatus.Completed, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>An actual failed inspection returns both handles and keeps its primary failure while cleanup advances in order.</summary>
    /// <returns>Completion after separate explicit reader and cache recovery without inspecting the source again.</returns>
    [Fact]
    public async Task FailedInspectionRetainsReaderThenCacheBeforeOriginalSource()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures: 2);
        var cacheFailure = new IOException("Controlled inspection cache retirement failure.");
        var cache = new RetirementCache(failures: 2, cacheFailure);
        var captured = ModelWorkflow.CreateValidationRequest(Input(source, directory.Root), cancellationToken: token);
        // A real ASE read rejects this cache type, retaining that primary error independently of both cleanup errors.
        var request = new ModelInfoRequest(captured.Input, _ => cache, captured.EstimateMemory, captured.Writers,
            captured.NativeDetail, captured.AppOptions, captured.CompanionResolver, captured.ResolveFidelity);
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(), Memory());
        var owner = new ModelExportInputOwner(source);
        var cleanup = new RetainedAsyncDisposal();
        ModelInfoResult? observed = null;

        var failure = await Assert.ThrowsAsync<IOException>(() => cleanup.RunOwnedAsync(async () =>
        {
            observed = await operation.ExecuteAsync(request, token);
            owner.Capture(observed);
        }, owner));

        Assert.Same(source.RetirementFailure, failure);
        var result = Assert.IsType<ModelInfoResult>(observed);
        Assert.Equal(ModelInfoStatus.Failed, result.Status);
        Assert.Equal(1, result.ExitCode);
        var reason = result.Reason;
        Assert.Contains("AseModelReadCache", reason, StringComparison.Ordinal);
        var diagnostic = result.CleanupFailure;
        Assert.Contains(source.RetirementFailure.Message, diagnostic, StringComparison.Ordinal);
        Assert.Contains(cacheFailure.Message, diagnostic, StringComparison.Ordinal);
        Assert.Same(source.Inputs[1], result.UnretiredInput);
        Assert.Same(cache, result.UnretiredCache);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.Equal(1, cache.RetirementAttempts);
        Assert.True(cleanup.HasPending);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.SourceRetirements);

        Assert.Same(cacheFailure, await Assert.ThrowsAsync<IOException>(() => cleanup.RetryFailedAsync()));

        Assert.False(source.Inputs[1].CanRead);
        Assert.Equal(3, source.Inputs[1].RetirementAttempts);
        Assert.Equal(2, cache.RetirementAttempts);
        Assert.True(cleanup.HasPending);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.SourceRetirements);

        await cleanup.RetryFailedAsync();
        await cleanup.RetryFailedAsync();

        Assert.False(cleanup.HasPending);
        Assert.True(source.Disposed);
        Assert.Equal(1, source.SourceRetirements);
        Assert.Equal(2, source.Inputs.Count);
        Assert.Equal(3, source.Inputs[1].RetirementAttempts);
        Assert.Equal(3, cache.RetirementAttempts);
        Assert.Equal(reason, result.Reason);
        Assert.Equal(diagnostic, result.CleanupFailure);
        Assert.Equal(ModelInfoStatus.Failed, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Uses registered readers and real serializers with only physical-memory observations controlled.</summary>
    private static ModelExportJobOperation Operation() => new(new ModelSourceDumpOperation(Memory()),
        new ModelPackageOperation(ModelWorkflow.CreateReaders(), Memory()));

    /// <summary>Admits the tiny fixture without depending on unrelated applications' current memory consumption.</summary>
    private static ModelMemoryGate Memory() => new(() => new ModelMemorySample(64L * 1024 * 1024 * 1024));

    /// <summary>Maps the exact virtual occurrence to its physical source identity without creating a physical model.</summary>
    private static ModelInputItem Input(RetirementSource source, string root) =>
        ModelInputItem.File(new ModelSourceItem(source, source.Entry), Path.Combine(root, "source", "actor.ase"));

    /// <summary>Reads the existing small ASE fixture used by the package operation's integration tests.</summary>
    private static Task<byte[]> FixtureBytesAsync(CancellationToken token) => File.ReadAllBytesAsync(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase"), token);

    /// <summary>Owns one exact fixture occurrence and refuses premature asynchronous source retirement.</summary>
    private sealed class RetirementSource : IAssetSource, IDisposable
    {
        private readonly byte[] _bytes;
        private readonly int _failures;

        /// <summary>Copies the tiny fixture payload and reserves controlled failures for its full-read stream.</summary>
        internal RetirementSource(byte[] bytes, int failures)
        {
            _bytes = bytes.ToArray();
            _failures = failures;
            Entry = new(new AssetReference(Id, "models/actor.ase", "source-entry-7"), _bytes.Length);
        }

        /// <inheritdoc />
        public string Id => "source-export-retirement";
        /// <inheritdoc />
        public string DisplayName => "Source export retirement fixture";
        /// <inheritdoc />
        public StringComparer PathComparer => StringComparer.Ordinal;
        /// <summary>The single original model occurrence.</summary>
        internal AssetEntry Entry { get; }
        /// <summary>Separately owned probe and full-read cursors.</summary>
        internal List<RetirementInput> Inputs { get; } = [];
        /// <summary>The exact failure retained independently from serialized cleanup diagnostics.</summary>
        internal IOException RetirementFailure { get; } = new("Controlled source input retirement failure.");
        /// <summary>Whether the exported source has retired through the actual owner.</summary>
        internal bool Disposed { get; private set; }
        /// <summary>Counts only real asynchronous owner retirement, excluding test teardown.</summary>
        internal int SourceRetirements { get; private set; }

        /// <inheritdoc />
        public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix is null || AssetPath.IsWithin(Entry.Reference.Path, prefix, PathComparer)) yield return Entry;
        }

        /// <inheritdoc />
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (reference != Entry.Reference) throw new FileNotFoundException("The original fixture occurrence is absent.");
            var stream = new RetirementInput(_bytes, Inputs.Count == 1 ? _failures : 0, RetirementFailure);
            Inputs.Add(stream);
            return ValueTask.FromResult<Stream>(stream);
        }

        /// <summary>Records source retirement only after every admitted reader has closed successfully.</summary>
        public ValueTask DisposeAsync()
        {
            SourceRetirements++;
            if (Inputs.Any(stream => stream.CanRead))
                return ValueTask.FromException(new InvalidOperationException("Source released before its input retired."));
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        /// <summary>Closes fixture buffers during test teardown without simulating successful owner retirement.</summary>
        public void Dispose()
        {
            foreach (var stream in Inputs) stream.Dispose();
        }
    }

    /// <summary>Preserves the original open input across a specified number of asynchronous cleanup failures.</summary>
    private sealed class RetirementInput(byte[] bytes, int failures, IOException failure) : MemoryStream(bytes, writable: false)
    {
        /// <summary>The number of cleanup calls on this exact stream.</summary>
        internal int RetirementAttempts { get; private set; }

        /// <summary>Returns the controlled failure before closing, then permits the explicit owner retry.</summary>
        public override ValueTask DisposeAsync()
        {
            RetirementAttempts++;
            return RetirementAttempts <= failures ? ValueTask.FromException(failure) : base.DisposeAsync();
        }
    }

    /// <summary>Returns an actual operation's failed cache handle without replacing its reader or disposal coordinator.</summary>
    private sealed class RetirementCache(int failures, IOException failure) : IModelReadCacheScope
    {
        /// <summary>The number of cleanup attempts on this exact cache scope.</summary>
        internal int RetirementAttempts { get; private set; }

        /// <summary>Keeps the original cache failure until the explicit owner retry succeeds.</summary>
        public ValueTask DisposeAsync()
        {
            RetirementAttempts++;
            return RetirementAttempts <= failures ? ValueTask.FromException(failure) : ValueTask.CompletedTask;
        }
    }
}

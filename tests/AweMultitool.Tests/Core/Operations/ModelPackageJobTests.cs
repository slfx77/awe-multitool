// SPDX-License-Identifier: 0BSD
using System.IO.Compression;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises real package publication and cleanup through the pane's shared job adapter.</summary>
public sealed class ModelPackageJobTests
{
    /// <summary>A completed ZIP counts once, reports the original occurrence and leaves the source owner borrowed.</summary>
    /// <returns>Completion after real ASE preparation, package writing and job retirement.</returns>
    [Fact]
    public async Task ConfirmedPackageCountsAsWriteAndRetiresInputs()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await using var source = new ModelPackageJobSource(await FixtureBytesAsync(token));
        var package = Request(source, fixture.Root);
        var observed = new List<ModelPackageResult>();
        var request = new ModelExportJobRequest(package, observed.Add);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, terminal.Outcome);
        Assert.True(Assert.Single(terminal.Results).Result);
        Assert.Null(terminal.ExecutionFailure);
        var result = Assert.Single(observed);
        Assert.Same(package, request.Package);
        Assert.Same(package.Input, result.Input);
        Assert.Equal(ModelItemOutcome.Converted, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(new FileInfo(package.OutputPath).Length, result.BytesWritten);
        Assert.True(result.BytesWritten > 0);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.False(source.Disposed);
        Assert.Equal(2, source.Inputs.Count);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        await using var archive = await ZipFile.OpenReadAsync(package.OutputPath, token);
        Assert.NotNull(archive.GetEntry("manifest.json"));
        Assert.Equal(package.OutputPath, Assert.Single(Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>An existing package is reported as skipped without a source read or an inflated successful-write count.</summary>
    /// <returns>Completion after the skip observer runs and the prior bytes are checked.</returns>
    [Fact]
    public async Task ExistingPackageSkipReportsZeroWritesWithoutOpeningInput()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await using var source = new ModelPackageJobSource(await FixtureBytesAsync(token));
        var package = Request(source, fixture.Root);
        Directory.CreateDirectory(fixture.Root);
        await File.WriteAllTextAsync(package.OutputPath, "previous package", token);
        var observed = new List<ModelPackageResult>();

        Assert.False(await Operation().ExecuteAsync(new ModelExportJobRequest(package, observed.Add), token));

        var result = Assert.Single(observed);
        Assert.Equal(ModelItemOutcome.Skipped, result.Outcome);
        Assert.Equal(0, result.BytesWritten);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("previous package", await File.ReadAllTextAsync(package.OutputPath, token));
        Assert.Empty(source.Inputs);
        Assert.False(source.Disposed);
    }

    /// <summary>An admitted preparation failure reports its reason without replacing an existing destination.</summary>
    /// <returns>Completion after failure accounting and probe retirement.</returns>
    [Fact]
    public async Task FailedPreparationReportsNoWriteAndPreservesDestination()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await using var source = new ModelPackageJobSource(await FixtureBytesAsync(token));
        var package = Request(source, fixture.Root,
            _ => throw new InvalidOperationException("Synthetic cache preparation failure."), overwrite: true);
        Directory.CreateDirectory(fixture.Root);
        await File.WriteAllTextAsync(package.OutputPath, "previous package", token);
        var observed = new List<ModelPackageResult>();

        Assert.False(await Operation().ExecuteAsync(new ModelExportJobRequest(package, observed.Add), token));

        var result = Assert.Single(observed);
        Assert.Equal(ModelItemOutcome.Failed, result.Outcome);
        Assert.Contains("Synthetic cache preparation failure.", result.Reason, StringComparison.Ordinal);
        Assert.Equal(0, result.BytesWritten);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("previous package", await File.ReadAllTextAsync(package.OutputPath, token));
        Assert.False(Assert.Single(source.Inputs).CanRead);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation before execution performs no work; cancellation after admission reports and drains the same job.</summary>
    /// <returns>Completion after both early cancellation and admitted cache retirement settle.</returns>
    [Fact]
    public async Task CancellationDoesNotPublishAndStopsTheSharedQueue()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        var fullReadReached = false;
        await using var source = new ModelPackageJobSource(await FixtureBytesAsync(token), beforeFullRead: async readToken =>
        {
            fullReadReached = true;
            await cancel.CancelAsync().WaitAsync(TimeSpan.FromSeconds(10), token);
            // The queue and memory gate forward cancellation asynchronously; wait for this actual read token.
            await Task.Delay(Timeout.InfiniteTimeSpan, readToken).WaitAsync(TimeSpan.FromSeconds(10), token);
        });
        var observed = new List<ModelPackageResult>();
        using var retired = CancellationTokenSource.CreateLinkedTokenSource(token);
        await retired.CancelAsync();
        var untouched = new ModelExportJobRequest(Request(source, fixture.Root), observed.Add);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Operation().ExecuteAsync(untouched, retired.Token));
        Assert.Empty(observed);
        Assert.Empty(source.Inputs);

        var package = Request(source, fixture.Root);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());
        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(
            [new ModelExportJobRequest(package, observed.Add), untouched]), cancellationToken: cancel.Token);

        Assert.True(fullReadReached);
        Assert.Equal(OperationJobOutcome.Canceled, terminal.Outcome);
        Assert.True(terminal.CancellationRequested);
        Assert.Null(terminal.ExecutionFailure);
        Assert.False(Assert.Single(terminal.Results).Result);
        var result = Assert.Single(observed);
        Assert.Equal(ModelItemOutcome.Canceled, result.Outcome);
        Assert.Equal(0, result.BytesWritten);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.False(Directory.Exists(fixture.Root));
        Assert.False(Assert.Single(source.Inputs).CanRead);
        Assert.False(source.Disposed);
    }

    /// <summary>Failed input disposal is retried after reporting, including when the completion observer throws.</summary>
    /// <param name="observerThrows">Whether the observer fails after retaining publication and cleanup evidence.</param>
    /// <returns>Completion after retrying the returned input without losing the already published ZIP.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnedInputRetiresEvenWhenObserverFails(bool observerThrows)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await using var source = new ModelPackageJobSource(await FixtureBytesAsync(token), failReadRetirement: true);
        var package = Request(source, fixture.Root);
        var observed = new List<ModelPackageResult>();
        var observerFailure = new InvalidOperationException("Synthetic observer failure.");
        var request = new ModelExportJobRequest(package, result =>
        {
            observed.Add(result);
            Assert.True(result.UnretiredInput!.CanRead);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            if (observerThrows) throw observerFailure;
        });
        var operation = Operation();

        if (observerThrows)
            Assert.Same(observerFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => operation.ExecuteAsync(request, token)));
        else Assert.True(await operation.ExecuteAsync(request, token));

        var result = Assert.Single(observed);
        Assert.Equal(ModelItemOutcome.Converted, result.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Synthetic first input retirement failure.", result.CleanupFailure, StringComparison.Ordinal);
        Assert.Same(source.Inputs[1], result.UnretiredInput);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.False(source.Disposed);
        Assert.Equal(new FileInfo(package.OutputPath).Length, result.BytesWritten);
        await using var archive = await ZipFile.OpenReadAsync(package.OutputPath, token);
        Assert.NotNull(archive.GetEntry("manifest.json"));
    }

    /// <summary>Builds the ordinary request while permitting deterministic admission-stage fault injection.</summary>
    /// <param name="source">The already-retained exact fixture source.</param>
    /// <param name="root">The independent output directory.</param>
    /// <param name="createCache">An optional cache factory that fails or cancels after real source recognition.</param>
    /// <param name="overwrite">Whether a prior output may be replaced.</param>
    /// <returns>The same immutable package contract used by the production GUI and CLI.</returns>
    private static ModelPackageRequest Request(ModelPackageJobSource source, string root,
        Func<ModelInputItem, IModelReadCacheScope>? createCache = null, bool overwrite = false)
    {
        var input = ModelInputItem.File(new ModelSourceItem(source, source.Entry), Path.Combine(root, "source", "actor.ase"));
        var original = ModelWorkflow.CreatePackageRequest(input, Path.Combine(root, "actor.zip"),
            new ModelConvertOptions("blend", overwrite: overwrite), .01, cancellationToken: TestContext.Current.CancellationToken);
        return createCache is null ? original : new ModelPackageRequest(input, original.OutputPath, createCache,
            original.EstimateMemory, original.Options, original.NativeDetail, original.AppOptions, original.CompanionResolver);
    }

    /// <summary>Uses actual Shared packaging and application readers with deterministic memory observations for the tiny fixture.</summary>
    /// <returns>The production job adapter borrowing a real package operation.</returns>
    private static ModelExportJobOperation Operation() => new(package: new ModelPackageOperation(ModelWorkflow.CreateReaders(),
        new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024))));

    /// <summary>Reads the checked-in two-placement ASE fixture without requiring private game data or Blender.</summary>
    /// <param name="cancellationToken">Cancels the bounded fixture read.</param>
    /// <returns>The authored fixture bytes consumed by the actual registered ASE reader.</returns>
    private static Task<byte[]> FixtureBytesAsync(CancellationToken cancellationToken) => File.ReadAllBytesAsync(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase"), cancellationToken);
}

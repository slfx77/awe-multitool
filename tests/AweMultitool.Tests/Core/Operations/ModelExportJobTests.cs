using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks model-specific failure policy through the actual shared sequential job and registered writer.</summary>
public sealed class ModelExportJobTests
{
    /// <summary>An unreadable middle source retains its relative identity while valid neighbors commit to distinct paths.</summary>
    /// <returns>Completion after all real source preparations, writes and failure observations finish.</returns>
    [Fact]
    public async Task BatchFailureKeepsSuccessfulOutputsAndRelativeDestinations()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var outputRoot = Path.Combine(fixture.Root, "export");
        var bytes = ModelBytes();
        string[] directories = ["first", "broken", "last"];
        var sources = directories
            .Select(directory => Path.Combine(sourceRoot, directory, "model.glb")).ToArray();
        for (var index = 0; index < sources.Length; index++)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sources[index])!);
            await File.WriteAllBytesAsync(sources[index], index == 1 ? new byte[] { 1, 2, 3 } : bytes, token);
        }
        var relativePaths = GrannyExportLayout.PlanSources(sources, sourceRoot)
            .ToDictionary(plan => plan.SourcePath, plan => plan.RelativeSourcePath, StringComparer.Ordinal);
        var failures = new List<(string RelativePath, Exception Error)>();
        var requests = sources.Select(sourcePath =>
        {
            var relative = relativePaths[sourcePath];
            var destination = GrannyExportLayout.ModelPath(outputRoot, relative);
            var source = new ModelPreviewRequest(ModelSource.Glb, sourcePath, "model", PrepareNativeGlb: false);
            return new ModelExportJobRequest(new ModelExportRequest(source, sourceRoot,
                    Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination)),
                error => failures.Add((relative, error)));
        }).ToArray();
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(new ModelExportJobOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal<bool>([true, false, true], result.Results.Select(item => item.Result));
        Assert.Equal(sources, result.Results.Select(item => item.Input.Export!.Source!.Path));
        var failure = Assert.Single(failures);
        Assert.Equal(Path.Combine("broken", "model.glb"), failure.RelativePath);
        Assert.IsType<InvalidDataException>(failure.Error);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(outputRoot, "first", "model.glb"), token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(outputRoot, "last", "model.glb"), token));
        Assert.False(File.Exists(Path.Combine(outputRoot, "broken", "model.glb")));
        Assert.Equal(2, Directory.GetFiles(outputRoot, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Cancellation propagates from the item adapter and stops later jobs without classifying it as a failed asset.</summary>
    /// <returns>Completion after pre-cancellation and cancellation following a confirmed write settle.</returns>
    [Fact]
    public async Task CancellationRetainsConfirmedWriteWithoutReportingAnItemFailure()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes();
        var failures = new List<Exception>();
        var preparation = new ModelPreviewPreparation(null, 1, bytes);
        var first = new ModelExportJobRequest(new ModelExportRequest(preparation, fixture.Root, "first"), failures.Add);
        var second = new ModelExportJobRequest(new ModelExportRequest(preparation, fixture.Root, "second"), failures.Add);
        var operation = new ModelExportJobOperation();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(first, canceled.Token));
        Assert.Empty(failures);
        Assert.False(Directory.Exists(fixture.Root));
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);
        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(
            [first, second], completed: _ => job.Cancel()), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(result.CancellationRequested);
        Assert.Null(result.ExecutionFailure);
        Assert.Null(result.CancellationFailure);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Empty(failures);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(fixture.Root, "first.glb"), token));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "second.glb")));
        Assert.Single(Directory.GetFiles(fixture.Root));
    }

    /// <summary>A selected export has no failure observer, so its original exception stops the job and preserves existing output.</summary>
    /// <returns>Completion after both the direct adapter and shared job retain the same original failure.</returns>
    [Fact]
    public async Task SelectedFailurePropagatesWithoutReplacingExistingOutput()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(fixture.Root);
        var bytes = ModelBytes();
        var destination = Path.Combine(fixture.Root, "selected.glb");
        await File.WriteAllBytesAsync(destination, bytes, token);
        var expected = new InvalidDataException("The selected model cannot be encoded.");
        var preparation = new ModelPreviewPreparation(Model(), 1, export: _ => throw expected);
        var selected = new ModelExportJobRequest(new ModelExportRequest(preparation, fixture.Root, "selected"));
        var following = new ModelExportJobRequest(new ModelExportRequest(new ModelPreviewPreparation(null, 1, bytes),
            fixture.Root, "following"));
        var operation = new ModelExportJobOperation();

        Assert.Same(expected, await Assert.ThrowsAsync<InvalidDataException>(() => operation.ExecuteAsync(selected, token)));
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);
        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([selected, following]),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Faulted, result.Outcome);
        Assert.Same(expected, result.ExecutionFailure);
        Assert.Empty(result.Results);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination, token));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "following.glb")));
        Assert.Single(Directory.GetFiles(fixture.Root));
    }

    /// <summary>Builds the existing committed synthetic source through the production ASE parser.</summary>
    /// <returns>The same small model used by the export operation parity tests.</returns>
    private static LegacyModelDocument Model() => AseSceneBuilder.Build(AseParser.ParseFile(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase")));

    /// <summary>Creates valid GLB bytes using the maintained writer rather than a header-only imitation.</summary>
    /// <returns>The owned encoded triangle fixture used by raw-copy and destination checks.</returns>
    private static byte[] ModelBytes() => GltfModelExporter.BuildGlbBytes(Model()).GlbBytes!;
}

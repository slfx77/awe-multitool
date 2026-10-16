using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks model-specific failure policy through the actual shared sequential job and registered writer.</summary>
public sealed class ModelExportJobTests
{
    /// <summary>Shared images use the registered PNG operation with exact bytes, relative model folders and one-based duplicate-name slots.</summary>
    [Fact]
    public async Task SharedImagesExportExactOwnedBytesToRelativeOrdinalPaths()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = ImageWriter.WritePngToMemory(2, 1, [11, 23, 37, 255, 41, 53, 67, 128]);
        var expected = input.ToArray();
        var image = new SceneImage(@"Z:\Artists\Benny\body?.tga", input);
        input[0] = 0;
        var relative = Path.Combine("actors", "benny", "bennystop.ASE");
        var first = new ModelTextureExportRequest(image, 3, fixture.Root, relative);
        var second = new ModelTextureExportRequest(image, 4, fixture.Root, relative);
        Assert.Same(image, first.Image);
        Assert.Null(first.Item);
        Assert.Equal(relative, first.RelativeSource);
        Assert.Equal(image.Name, first.SourceName);

        var firstPath = await AweOperations.ExportModelTextureAsync(first, token);
        var secondPath = await AweOperations.ExportModelTextureAsync(second, token);

        Assert.Equal(Path.Combine(fixture.Root, "actors", "benny", "bennystop", "3-body_.png"), firstPath);
        Assert.Equal(Path.Combine(fixture.Root, "actors", "benny", "bennystop", "4-body_.png"), secondPath);
        Assert.Equal(expected, await File.ReadAllBytesAsync(firstPath, token));
        Assert.Equal(expected, await File.ReadAllBytesAsync(secondPath, token));
        Assert.Equal(expected, image.CopyContent());
        Assert.Equal(2, Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>An unprepared source-image failure keeps its existing destination and allows neighboring prepared images to commit.</summary>
    [Fact]
    public async Task SharedImageFailureKeepsSuccessfulItemsAndExistingDestination()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = ImageWriter.WritePngToMemory(1, 1, [11, 22, 33, 255]);
        var previous = ImageWriter.WritePngToMemory(1, 1, [44, 55, 66, 255]);
        var relative = Path.Combine("characters", "pose.ASE");
        var previousPath = Path.Combine(fixture.Root, "characters", "pose", "2-source.png");
        Directory.CreateDirectory(Path.GetDirectoryName(previousPath)!);
        await File.WriteAllBytesAsync(previousPath, previous, token);
        SceneImage[] images = [new("skin.tga", bytes),
            new("source.dds", new SceneImageSource("dds", new SceneTextureDescriptor(), null,
                missingReason: "Synthetic unresolved source image; no prepared PNG exists.")),
            new("skin.tga", bytes)];
        var failures = new List<(string RelativeSource, int Ordinal, Exception Error)>();
        var requests = images.Select((image, index) =>
        {
            var export = new ModelTextureExportRequest(image, index + 1, fixture.Root, relative);
            return new ModelExportJobRequest(export,
                error => failures.Add((export.RelativeSource, export.Ordinal, error)));
        }).ToArray();
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(new ModelExportJobOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal<bool>([true, false, true], result.Results.Select(item => item.Result));
        Assert.Equal([1, 2, 3], result.Results.Select(item => item.Input.Texture!.Ordinal));
        var failure = Assert.Single(failures);
        Assert.Equal(relative, failure.RelativeSource);
        Assert.Equal(2, failure.Ordinal);
        Assert.IsType<InvalidOperationException>(failure.Error);
        Assert.Equal(previous, await File.ReadAllBytesAsync(previousPath, token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(fixture.Root, "characters", "pose", "1-skin.png"), token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(fixture.Root, "characters", "pose", "3-skin.png"), token));
        Assert.Equal(3, Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Shared-image cancellation stops the queue after a confirmed PNG without recording cancellation as an item failure.</summary>
    [Fact]
    public async Task SharedImageCancellationRetainsConfirmedOutputAndSkipsLaterItems()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = ImageWriter.WritePngToMemory(1, 1, [77, 88, 99, 255]);
        var image = new SceneImage("skin.tga", bytes);
        var relative = Path.Combine("characters", "pose.ASE");
        var failures = new List<Exception>();
        var first = new ModelExportJobRequest(new ModelTextureExportRequest(image, 1, fixture.Root, relative), failures.Add);
        var second = new ModelExportJobRequest(new ModelTextureExportRequest(image, 2, fixture.Root, relative), failures.Add);
        var operation = new ModelExportJobOperation();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(first, canceled.Token));
        Assert.False(Directory.Exists(fixture.Root));
        Assert.Empty(failures);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);

        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(
            [first, second], completed: _ => job.Cancel()), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(result.CancellationRequested);
        Assert.Null(result.ExecutionFailure);
        Assert.Null(result.CancellationFailure);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Empty(failures);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(fixture.Root, "characters", "pose", "1-skin.png"), token));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "characters", "pose", "2-skin.png")));
        Assert.Single(Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories));
    }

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

    /// <summary>Real batch outputs and item failures survive final source cleanup failure without replaying conversion during retry.</summary>
    /// <returns>Completion after the actual shared job returns its failed owner and explicit source-only cleanup succeeds.</returns>
    [Fact]
    public async Task BatchSourceCleanupFailureRetainsResultsAndRetriesWithoutReplayingExports()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var outputRoot = Path.Combine(fixture.Root, "export");
        var bytes = ModelBytes();
        string[] directories = ["first", "broken", "last"];
        var sources = directories.Select(directory => Path.Combine(sourceRoot, directory, "model.glb")).ToArray();
        for (var index = 0; index < sources.Length; index++)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sources[index])!);
            await File.WriteAllBytesAsync(sources[index], index == 1 ? new byte[] { 1, 2, 3 } : bytes, token);
        }
        var completedItems = 0;
        var sourceCleanupAttempts = 0;
        var cleanupFailure = new IOException("Original batch source cleanup failed.");
        var inputOwner = new ModelExportInputOwner(new ArchiveImagePreviewTestOwner(() =>
        {
            Assert.Equal(3, completedItems);
            if (++sourceCleanupAttempts == 1)
            {
                throw cleanupFailure;
            }
        }));
        var failures = new List<(string RelativePath, Exception Error)>();
        var requests = sources.Select(sourcePath =>
        {
            var relative = Path.GetRelativePath(sourceRoot, sourcePath);
            var destination = GrannyExportLayout.ModelPath(outputRoot, relative);
            var source = new ModelPreviewRequest(ModelSource.Glb, sourcePath, "model", PrepareNativeGlb: false);
            return new ModelExportJobRequest(new ModelExportRequest(source, sourceRoot,
                    Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination)),
                error => failures.Add((relative, error)));
        }).ToArray();
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(new ModelExportJobOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(requests,
            completed: _ => completedItems++), inputOwner, token);

        Assert.Equal(OperationJobOutcome.Faulted, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Null(result.CancellationFailure);
        Assert.Same(cleanupFailure, result.CleanupFailure);
        Assert.Same(inputOwner, result.FailedInputOwner);
        Assert.Equal<bool>([true, false, true], result.Results.Select(item => item.Result));
        Assert.Equal(sources, result.Results.Select(item => item.Input.Export!.Source!.Path));
        Assert.Equal(3, completedItems);
        Assert.Equal(1, sourceCleanupAttempts);
        var itemFailure = Assert.Single(failures);
        Assert.Equal(Path.Combine("broken", "model.glb"), itemFailure.RelativePath);
        Assert.IsType<InvalidDataException>(itemFailure.Error);
        var firstOutput = Path.Combine(outputRoot, "first", "model.glb");
        var lastOutput = Path.Combine(outputRoot, "last", "model.glb");
        Assert.Equal(bytes, await File.ReadAllBytesAsync(firstOutput, token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(lastOutput, token));
        Assert.False(File.Exists(Path.Combine(outputRoot, "broken", "model.glb")));
        Assert.Equal(2, Directory.GetFiles(outputRoot, "*", SearchOption.AllDirectories).Length);
        await job.DisposeAsync();
        Assert.Equal(1, sourceCleanupAttempts);

        // Removing only this fixture's known files makes any conversion replay observable.
        foreach (var source in sources)
        {
            File.Delete(source);
        }
        File.Delete(firstOutput);
        File.Delete(lastOutput);
        var retained = Assert.IsType<ModelExportInputOwner>(result.FailedInputOwner);

        await retained.DisposeAsync();
        await retained.DisposeAsync();

        Assert.Equal(2, sourceCleanupAttempts);
        Assert.Equal(3, completedItems);
        Assert.Single(failures);
        Assert.Same(itemFailure.Error, failures[0].Error);
        Assert.Empty(Directory.GetFiles(outputRoot, "*", SearchOption.AllDirectories));
        Assert.All(sources, static source => Assert.False(File.Exists(source)));
        Assert.Same(cleanupFailure, result.CleanupFailure);
        Assert.Equal<bool>([true, false, true], result.Results.Select(item => item.Result));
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

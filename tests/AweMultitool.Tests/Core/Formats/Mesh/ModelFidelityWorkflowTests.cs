// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks fidelity capture and source ownership through the existing inspection operation.</summary>
public sealed class ModelFidelityWorkflowTests
{
    /// <summary>Fidelity selects one immutable writer and the exact animation occurrence using conversion's memory policy.</summary>
    /// <returns>Completion after checking captured settings without reading a payload.</returns>
    [Fact]
    public async Task CaptureKeepsExactOptionsOwnershipAndInspectionDefaults()
    {
        using var directory = new ModelExportTestDirectory();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.grn", [], "model-entry-3"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "body.grn"));
        var readerOptions = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/Idle.grn",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "clip-entry-7"
        };
        var writerOptions = new Dictionary<string, string> { ["fixture-option"] = "captured" };
        var options = new ModelConvertOptions("blend", 2.5, writerOptions: writerOptions);
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateFidelityRequest(input, options, .01, readerOptions: readerOptions,
            cancellationToken: token);
        var conversion = ModelWorkflow.CreateConversionRequest([input], Path.Combine(directory.Root, "unused"),
            options, .01, null, readerOptions, token);
        var inspection = ModelWorkflow.CreateInspectionRequest(input, null, cancellationToken: token);
        readerOptions.Clear();
        writerOptions.Clear();

        Assert.True(request.ResolveFidelity);
        Assert.Same(input, request.Input);
        Assert.Equal("model-entry-3", request.Input.Source.Reference.OccurrenceId);
        var writer = Assert.Single(request.Writers!);
        Assert.Same(options, writer);
        Assert.Equal("blend", writer.Format);
        Assert.Equal(2.5, writer.Scale);
        Assert.Equal("captured", writer.WriterOptions["fixture-option"]);
        Assert.Equal("false", request.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/Idle.grn", request.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("clip-entry-7", request.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal("0.01", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal(conversion.EstimateMemory(input).RequiredAvailableBytes, request.EstimateMemory(input).RequiredAvailableBytes);
        Assert.False(inspection.ResolveFidelity);
        Assert.Null(inspection.Writers);
        Assert.Empty(inspection.AppOptions);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>OMT ordinals stay independently owned, and canceled or invalid capture never opens a source.</summary>
    /// <returns>Completion after validating source-option ownership and cancellation.</returns>
    [Fact]
    public async Task CaptureRetainsShapeAndRejectsInvalidOptionOwnership()
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("container.omt", [], "entry-2"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "fidelity-container.omt"));
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateFidelityRequest(input, new ModelConvertOptions(), 1, 17,
            cancellationToken: token);

        Assert.Equal("17", request.AppOptions[OmtModelSelection.OptionName]);
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateFidelityRequest(input, new ModelConvertOptions(), 1,
            readerOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "3" }, cancellationToken: token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ModelWorkflow.CreateFidelityRequest(input,
            new ModelConvertOptions(), 1, cancellationToken: canceled.Token));
        Assert.Empty(source.Opened);
    }

    /// <summary>The original two-triangle ASE fixture reaches the real GLB admission without publishing model output.</summary>
    /// <returns>Completion after source reading, writer resolution and input/cache retirement.</returns>
    [Fact]
    public async Task OriginalAseResolvesRegisteredGlbFidelityWithoutOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            "native-unlit-placements.ase"), token);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/native-unlit-placements.ase", bytes, "ase-entry-9"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "native-unlit-placements.ase"));
        var request = ModelWorkflow.CreateFidelityRequest(input, new ModelConvertOptions("glb"), .01,
            cancellationToken: token);
        // The observer is deterministic for this checked-in two-triangle fixture; production admission estimates and limits remain intact.
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, token);

        Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
        Assert.NotNull(result.Document);
        Assert.Equal("awt.ase", result.Document.Format);
        Assert.Equal(item.Reference.ToString(), result.Document.SourceIdentity);
        Assert.Equal(item.Reference, result.Reference);
        Assert.Equal(item.Reference, result.Coverage!.Source);
        Assert.Equal(6, result.Document.Vertices);
        Assert.Equal(2, result.Document.Faces);
        Assert.Equal(.01, result.Document.Units!.MetersPerUnit);
        var writer = Assert.Single(result.Writers);
        Assert.Equal("glb", writer.Format);
        Assert.Null(writer.Failure);
        Assert.NotNull(writer.Fidelity);
        Assert.NotEmpty(writer.Fidelity.Rows);
        Assert.Equal(0, writer.Fidelity.PendingCount);
        Assert.Equal(0, result.ExitCode);
        Assert.NotNull(result.Memory);
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, reference => Assert.Equal(item.Reference, reference));
        Assert.False(source.Disposed);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>The production loose-file route keeps source-root identity and creates no output for a bounded content rejection.</summary>
    /// <returns>Completion after the operation and its input-folder owner have retired.</returns>
    [Fact]
    public async Task NonModelFidelityRetainsRootIdentityWithoutOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var root = Path.Combine(directory.Root, "game");
        var input = Path.Combine(root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(input, "This is not a model.", token);

        var result = await ModelWorkflow.FidelityAsync(input, "glb", 1, .01, sourceRoot: root,
            cancellationToken: token);

        Assert.Equal(ModelInfoStatus.NotAModel, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("models/ordinary.txt", result.Reference.Path);
        Assert.Null(result.Memory);
        Assert.Empty(result.Writers);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
    }
}

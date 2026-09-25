// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks validation request policy and actual original ASE reads through the Shared structural-validation lifetime.</summary>
public sealed class ModelValidationWorkflowTests
{
    /// <summary>Validation snapshots exact companion choices with inspection memory policy and no writer selection.</summary>
    /// <returns>Completion after capture-only ownership and option checks.</returns>
    [Fact]
    public async Task CaptureKeepsReaderOptionsAndOmitsAllWriterWork()
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.grn", [], "model-entry-3"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "validation-body.grn"));
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/Idle.grn",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "clip-entry-7"
        };
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateValidationRequest(input, .01, readerOptions: options, cancellationToken: token);
        var inspection = ModelWorkflow.CreateInspectionRequest(input, .01, readerOptions: options, cancellationToken: token);
        var defaults = ModelWorkflow.CreateValidationRequest(input, cancellationToken: token);
        options.Clear();

        Assert.Same(input, request.Input);
        Assert.Equal("model-entry-3", request.Input.Source.Reference.OccurrenceId);
        Assert.False(request.ResolveFidelity);
        Assert.NotNull(request.Writers);
        Assert.Empty(request.Writers);
        Assert.Null(inspection.Writers);
        Assert.Equal("false", request.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/Idle.grn", request.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("clip-entry-7", request.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal("0.01", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal(inspection.EstimateMemory(input).RequiredAvailableBytes, request.EstimateMemory(input).RequiredAvailableBytes);
        Assert.Empty(defaults.AppOptions);
        Assert.Empty(defaults.Writers!);
        Assert.False(defaults.ResolveFidelity);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Shape ordinals remain distinct from units and reader overrides, and capture cancellation opens nothing.</summary>
    /// <returns>Completion after explicit option and cancellation validation.</returns>
    [Fact]
    public async Task CaptureRetainsShapeAndRejectsCanceledOrSeparatelyOwnedOptions()
    {
        await using var source = new GrannyModelSourceTestSource();
        var input = ModelInputItem.File(new ModelSourceItem(source, source.Add("container.omt", [], "entry-2")),
            Path.Combine(Path.GetTempPath(), "validation-container.omt"));
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateValidationRequest(input, omtShapeOrdinal: 17, cancellationToken: token);

        Assert.Equal("17", request.AppOptions[OmtModelSelection.OptionName]);
        Assert.False(request.AppOptions.ContainsKey(AseModelUnits.OptionName));
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateValidationRequest(input,
            readerOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "3" }, cancellationToken: token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ModelWorkflow.CreateValidationRequest(input,
            cancellationToken: canceled.Token));
        Assert.Empty(source.Opened);
    }

    /// <summary>The actual original ASE reader validates a complete document and rejects malformed declared vertex domains.</summary>
    /// <param name="malformed">Whether to declare a missing fourth vertex in the existing two-triangle fixture.</param>
    /// <returns>Completion after the real inspection-purpose read and resource retirement.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalAseValidationKeepsStructuralFailuresAndNoWriterReports(bool malformed)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            "native-unlit-placements.ase"), token);
        if (malformed) text = text.Replace("*MESH_NUMVERTEX 3", "*MESH_NUMVERTEX 4", StringComparison.Ordinal);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/original.ase", Encoding.UTF8.GetBytes(text), "ase-entry-9"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "original.ase"));
        var request = ModelWorkflow.CreateValidationRequest(input, cancellationToken: token);
        // The deterministic observer covers only this checked-in two-triangle fixture; admission estimates and limits are unchanged.
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, token);

        Assert.Equal(item.Reference, result.Reference);
        Assert.Empty(result.Writers);
        Assert.NotNull(result.Memory);
        if (malformed)
        {
            Assert.Equal(ModelInfoStatus.Failed, result.Status);
            Assert.Equal(1, result.ExitCode);
            Assert.NotNull(result.Reason);
            Assert.Null(result.Document);
        }
        else
        {
            Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
            Assert.Equal(0, result.ExitCode);
            Assert.NotNull(result.Document);
            Assert.Equal("awt.ase", result.Document.Format);
            Assert.Equal(item.Reference.ToString(), result.Document.SourceIdentity);
            Assert.Equal(item.Reference, result.Coverage!.Source);
            Assert.Equal(6, result.Document.Vertices);
            Assert.Equal(2, result.Document.Faces);
            Assert.Equal(SceneValueProvenance.Unknown, result.Document.Units!.Provenance);
        }
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, reference => Assert.Equal(item.Reference, reference));
        Assert.False(source.Disposed);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Inspection retirement remains available after selection cancellation without disposing the borrowed source.</summary>
    /// <returns>Completion after retrying an actual failed input disposal while preserving the original cleanup diagnostic.</returns>
    [Fact]
    public async Task ReturnedInspectionInputRetiresAfterSelectionCancellation()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            "native-unlit-placements.ase"), token);
        await using var source = new ModelPackageJobSource(bytes, failReadRetirement: true);
        var input = ModelInputItem.File(new ModelSourceItem(source, source.Entry), Path.Combine(directory.Root, "actor.ase"));
        var request = ModelWorkflow.CreateValidationRequest(input, cancellationToken: token);
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));
        using var selection = CancellationTokenSource.CreateLinkedTokenSource(token);
        var result = await operation.ExecuteAsync(request, selection.Token);

        Assert.Equal(ModelInfoStatus.Completed, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(source.Entry.Reference, result.Reference);
        Assert.NotNull(result.Document);
        Assert.True(result.UnretiredInput!.CanRead);
        var diagnostic = result.CleanupFailure;
        Assert.NotNull(diagnostic);
        await selection.CancelAsync();

        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.False(result.UnretiredInput.CanRead);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.Equal(diagnostic, result.CleanupFailure);
        Assert.Equal(1, result.ExitCode);
        Assert.False(source.Disposed);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>The production convenience route retains a distinct companion root and produces no output for non-model content.</summary>
    /// <returns>Completion after the exact loose-file source owner has retired.</returns>
    [Fact]
    public async Task LooseValidationPreservesSourceRootIdentity()
    {
        using var directory = new ModelExportTestDirectory();
        var root = Path.Combine(directory.Root, "game");
        var input = Path.Combine(root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(input, "This is not a model.", token);

        var result = await ModelWorkflow.ValidateAsync(input, sourceRoot: root, cancellationToken: token);

        Assert.Equal(ModelInfoStatus.NotAModel, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("models/ordinary.txt", result.Reference.Path);
        Assert.Empty(result.Writers);
        Assert.Null(result.Memory);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
    }
}

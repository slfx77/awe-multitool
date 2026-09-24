// SPDX-License-Identifier: 0BSD
using System.IO.Compression;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks application selection and ownership while Shared prepares packages from AWE's real source adapters.</summary>
public sealed class ModelPackageWorkflowTests
{
    /// <summary>Captured packages retain exact source identity, units and clip selection with conversion's memory allowance.</summary>
    /// <returns>Completion after checking request ownership without opening source payloads.</returns>
    [Fact]
    public async Task CaptureRetainsOriginalSelectionAndConversionPolicy()
    {
        using var directory = new ModelExportTestDirectory();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.gr2", [], "model-entry-3"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "body.gr2"));
        var readerOptions = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/Idle.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "clip-entry-7"
        };
        var options = new ModelConvertOptions("blend", 2.5, overwrite: true);
        var output = Path.Combine(directory.Root, "chosen.zip");
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreatePackageRequest(input, output, options, .01, readerOptions: readerOptions,
            cancellationToken: token);
        var conversion = ModelWorkflow.CreateConversionRequest([input], Path.Combine(directory.Root, "unused.blend"),
            options, .01, null, readerOptions, token);
        readerOptions.Clear();

        Assert.Same(input, request.Input);
        Assert.Equal("model-entry-3", request.Input.Source.Reference.OccurrenceId);
        Assert.Equal(output, request.OutputPath);
        Assert.Same(options, request.Options);
        Assert.Equal("blend", request.Options.Format);
        Assert.Equal(2.5, request.Options.Scale);
        Assert.True(request.Options.Overwrite);
        Assert.Equal("0.01", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal("false", request.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/Idle.gr2", request.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("clip-entry-7", request.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal(conversion.EstimateMemory(input).RequiredAvailableBytes, request.EstimateMemory(input).RequiredAvailableBytes);
        await using var cache = request.CreateCache(input);
        Assert.IsType<AseModelReadCache>(cache);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>A relative output is resolved from the invocation directory, independently of the input's physical directory.</summary>
    /// <returns>Completion after capture without source reads or destination creation.</returns>
    [Fact]
    public async Task RelativeOutputUsesCurrentDirectoryAndRequiresZipExtension()
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.ase", [], "entry-2"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "source-models", "body.ase"));
        var options = new ModelConvertOptions("blend");
        var token = TestContext.Current.CancellationToken;

        var request = ModelWorkflow.CreatePackageRequest(input, "exports/chosen.zip", options, 1,
            cancellationToken: token);

        Assert.Equal(Path.GetFullPath("exports/chosen.zip"), request.OutputPath);
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreatePackageRequest(input, "exports/chosen.blend", options,
            1, cancellationToken: token));
        Assert.Empty(source.Opened);
    }

    /// <summary>OMT ordinals stay distinct from reader choices, and invalid or canceled capture cannot open source bytes.</summary>
    /// <returns>Completion after checking required units, separately owned options and cancellation.</returns>
    [Fact]
    public async Task CaptureKeepsShapeAndRejectsMissingUnitsOrReaderOverrides()
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("container.omt", [], "entry-2"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "package-container.omt"));
        var output = Path.Combine(Path.GetTempPath(), "package-selected.zip");
        var options = new ModelConvertOptions("blend");
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreatePackageRequest(input, output, options, 1, 17, cancellationToken: token);

        Assert.Equal("17", request.AppOptions[OmtModelSelection.OptionName]);
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreatePackageRequest(input, output, options, null, cancellationToken: token));
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreatePackageRequest(input, output, options, 1,
            readerOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "3" }, cancellationToken: token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ModelWorkflow.CreatePackageRequest(input, output, options, 1,
            cancellationToken: canceled.Token));
        Assert.Empty(source.Opened);
    }

    /// <summary>The checked-in ASE fixture packages both placements with source identity and scale while leaving its source caller-owned.</summary>
    /// <returns>Completion after real source parsing, package publication and input/cache retirement.</returns>
    [Fact]
    public async Task OriginalAseProducesPackageWithExactSourceAndMeterTransform()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            "native-unlit-placements.ase"), token);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/native-unlit-placements.ase", bytes, "ase-entry-9"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "native-unlit-placements.ase"));
        var output = Path.Combine(directory.Root, "exports", "chosen.zip");
        var request = ModelWorkflow.CreatePackageRequest(input, output, new ModelConvertOptions("blend", 2), .01,
            cancellationToken: token);
        // This fixed two-triangle input uses a deterministic observer; production estimates and admission remain unchanged.
        var operation = new ModelPackageOperation(ModelWorkflow.CreateReaders(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(result.Outcome == ModelItemOutcome.Converted, result.Reason);
        Assert.Equal(0, result.ExitCode);
        Assert.Same(input, result.Input);
        Assert.Equal(output, result.OutputPath);
        Assert.Equal(new FileInfo(output).Length, result.BytesWritten);
        Assert.True(result.BytesWritten > 0);
        Assert.Equal(item.Reference, result.Coverage!.Source);
        Assert.NotNull(result.PlannedFidelity);
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, reference => Assert.Equal(item.Reference, reference));
        Assert.False(source.Disposed);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.Equal(output, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
        await using var archive = await ZipFile.OpenReadAsync(output, token);
        var manifestEntry = archive.GetEntry("manifest.json");
        Assert.NotNull(manifestEntry);
        await using var manifestStream = await manifestEntry.OpenAsync(token);
        using var manifest = await JsonDocument.ParseAsync(manifestStream, cancellationToken: token);
        var root = manifest.RootElement;
        Assert.Equal("awt.ase", root.GetProperty("sourceFormat").GetString());
        Assert.Equal(item.Reference.ToString(), root.GetProperty("sourceIdentity").GetString());
        Assert.Equal(.01, root.GetProperty("units").GetProperty("metersPerUnit").GetDouble());
        Assert.True(root.GetProperty("units").GetProperty("declared").GetBoolean());
        Assert.Equal(.02, root.GetProperty("root").GetProperty("scale").GetDouble());
        Assert.Equal(2, root.GetProperty("nodes").GetArrayLength());
        Assert.Equal(2, root.GetProperty("meshes").GetArrayLength());
        Assert.Equal(0, root.GetProperty("animationCount").GetInt32());
    }
}

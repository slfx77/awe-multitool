// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Inspection.Dump;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks AWE document-dump selection, source lifetime and real ASE serialization through the shared operation.</summary>
public sealed class ModelDumpWorkflowTests
{
    /// <summary>Dump capture owns reader choices while borrowing output and preserving the inspection memory policy.</summary>
    /// <returns>Completion after capture without source reads, output writes or cache allocation.</returns>
    [Fact]
    public async Task CaptureRetainsSelectionOutputOwnershipAndNativeDefaults()
    {
        await using var source = new GrannyModelSourceTestSource();
        var input = ModelInputItem.File(new ModelSourceItem(source, source.Add("models/body.gr2", [], "model-entry-3")),
            Path.Combine(Path.GetTempPath(), "dump-body.gr2"));
        using var output = new MemoryStream();
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/Idle.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "clip-entry-7"
        };
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateDumpRequest(input, output, true, .01, readerOptions: options,
            cancellationToken: token);
        var inspection = ModelWorkflow.CreateInspectionRequest(input, .01, readerOptions: options, cancellationToken: token);
        var defaults = ModelWorkflow.CreateDumpRequest(input, output, cancellationToken: token);
        options.Clear();

        Assert.Same(input, request.Input);
        Assert.Same(output, request.Output);
        Assert.Equal("model-entry-3", request.Input.Source.Reference.OccurrenceId);
        Assert.True(request.IncludeNative);
        Assert.Equal(ModelNativeDetail.Full, request.NativeDetail);
        Assert.False(defaults.IncludeNative);
        Assert.Equal(ModelNativeDetail.Metadata, defaults.NativeDetail);
        Assert.Empty(defaults.AppOptions);
        Assert.Equal("0.01", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal("false", request.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/Idle.gr2", request.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("clip-entry-7", request.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal(inspection.EstimateMemory(input).RequiredAvailableBytes, request.EstimateMemory(input).RequiredAvailableBytes);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
        Assert.Equal(0, output.Length);
        Assert.True(output.CanWrite);
    }

    /// <summary>Shape selection remains independently owned and capture cancellation cannot touch source or output.</summary>
    /// <returns>Completion after checking option ownership and cancellation.</returns>
    [Fact]
    public async Task CaptureRetainsShapeAndRejectsOverridesOrCancellation()
    {
        await using var source = new GrannyModelSourceTestSource();
        var input = ModelInputItem.File(new ModelSourceItem(source, source.Add("container.omt", [], "entry-2")),
            Path.Combine(Path.GetTempPath(), "dump-container.omt"));
        using var output = new MemoryStream();
        var token = TestContext.Current.CancellationToken;
        var request = ModelWorkflow.CreateDumpRequest(input, output, omtShapeOrdinal: 17, cancellationToken: token);

        Assert.Equal("17", request.AppOptions[OmtModelSelection.OptionName]);
        Assert.False(request.AppOptions.ContainsKey(AseModelUnits.OptionName));
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateDumpRequest(input, output,
            readerOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "3" }, cancellationToken: token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ModelWorkflow.CreateDumpRequest(input, output,
            cancellationToken: canceled.Token));
        Assert.Empty(source.Opened);
        Assert.Equal(0, output.Length);
    }

    /// <summary>The actual ASE reader retains duplicate placements, source geometry and optional original native bytes in JSON.</summary>
    /// <param name="includeNative">Whether full native source bytes should accompany the reader's retained metadata.</param>
    /// <returns>Completion after inspection-purpose reading, streaming serialization and input/cache retirement.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalAseWritesExactGeometryAndRequestedNativeSource(bool includeNative)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures",
            "native-unlit-placements.ase"), token);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/original.ase", bytes, "ase-entry-9"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "original.ase"));
        using var output = new MemoryStream();
        var request = ModelWorkflow.CreateDumpRequest(input, output, includeNative, .01, cancellationToken: token);
        // Only this checked-in two-triangle fixture uses the deterministic observer; production admission is unchanged.
        var operation = new ModelDumpOperation(ModelWorkflow.CreateReaders(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
        Assert.True(result.OutputComplete);
        Assert.Equal(0, result.ExitCode);
        Assert.Same(input, result.Input);
        Assert.Equal(item.Reference, result.Coverage!.Source);
        Assert.NotNull(result.MemoryUsage);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, reference => Assert.Equal(item.Reference, reference));
        Assert.False(source.Disposed);
        Assert.True(output.CanWrite);
        Assert.False(Directory.Exists(directory.Root));
        using var json = JsonDocument.Parse(output.ToArray());
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
        var document = json.RootElement.GetProperty("document");
        Assert.Equal("awt.ase", document.GetProperty("sourceFormat").GetString());
        Assert.Equal(item.Reference.ToString(), document.GetProperty("sourceIdentity").GetString());
        Assert.Equal(.01, document.GetProperty("units").GetProperty("metersPerUnit").GetDouble());
        var nodes = document.GetProperty("nodes");
        Assert.Equal(2, nodes.GetArrayLength());
        Assert.Equal("duplicate", nodes[0].GetProperty("name").GetString());
        Assert.Equal("duplicate", nodes[1].GetProperty("name").GetString());
        var meshes = document.GetProperty("meshes");
        Assert.Equal(2, meshes.GetArrayLength());
        var first = meshes[0].GetProperty("primitives")[0];
        Assert.Equal(3, first.GetProperty("vertices").GetArrayLength());
        Assert.Equal(new[] { -3f, 0f, -1f }, first.GetProperty("vertices")[0].GetProperty("position")
            .EnumerateArray().Select(value => value.GetSingle()));
        int[] expectedIndices = [0, 1, 2];
        Assert.Equal(expectedIndices, first.GetProperty("indices").EnumerateArray().Select(value => value.GetInt32()));
        var native = document.GetProperty("nativeStates").EnumerateArray().ToArray();
        Assert.Contains(native, state => state.GetProperty("kind").GetString() == "awt.ase.scene");
        var originals = native.Where(state => state.GetProperty("kind").GetString() == "awt.ase.raw").ToArray();
        if (includeNative)
        {
            var original = Assert.Single(originals);
            Assert.True(original.GetProperty("hasRawContent").GetBoolean());
            Assert.Equal(bytes, original.GetProperty("rawContent").GetBytesFromBase64());
        }
        else Assert.Empty(originals);
    }

    /// <summary>The convenience route preserves an explicit relative source root without taking ownership of stdout.</summary>
    /// <returns>Completion after a bounded source rejection and folder-source retirement.</returns>
    [Fact]
    public async Task LooseDumpResolvesRelativeRootWithoutChangingInputIdentity()
    {
        using var directory = new ModelExportTestDirectory();
        var root = Path.Combine(directory.Root, "game");
        var input = Path.Combine(root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(input, "This is not a model.", token);
        using var output = new MemoryStream();

        var result = await ModelWorkflow.DumpAsync(Path.GetRelativePath(Environment.CurrentDirectory, input), output,
            sourceRoot: Path.GetRelativePath(Environment.CurrentDirectory, root), cancellationToken: token);

        Assert.Equal(ModelInfoStatus.NotAModel, result.Status);
        Assert.False(result.OutputComplete);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("models/ordinary.txt", result.Input.Source.Reference.Path);
        Assert.Equal(input, result.Input.PhysicalInputPath);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        Assert.Equal(0, output.Length);
        Assert.True(output.CanWrite);
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
    }
}

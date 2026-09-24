// SPDX-License-Identifier: 0BSD
using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks real source JSON serialization, immutable selection and staged GUI job publication.</summary>
public sealed class ModelSourceDumpJobTests
{
    /// <summary>Actual ASE reading and Shared JSON writing commit exact source coordinates with optional native bytes.</summary>
    /// <param name="includeNative">Whether original ASE bytes must be retained in the JSON.</param>
    /// <param name="replaceExternal">Whether to replace an output in a sibling folder sharing the source-root prefix.</param>
    /// <returns>Completion after the job retires and both final JSON and borrowed source are checked.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task RealAseDumpCommitsJsonAndRetainsSource(bool includeNative, bool replaceExternal)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteAsync(sourceRoot, "model.bin", Triangle, token);
        var outputRoot = replaceExternal ? sourceRoot + "-exports" : sourceRoot;
        var output = Path.Combine(outputRoot, "model.bin.json");
        if (replaceExternal) await WriteAsync(outputRoot, "model.bin.json", "previous output", token);
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var dump = new ModelSourceDumpRequest(input, output, includeNative, replaceExternal, .0254);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(
            [new ModelExportJobRequest(dump)]), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, terminal.Outcome);
        Assert.True(Assert.Single(terminal.Results).Result);
        Assert.Null(terminal.ExecutionFailure);
        await using var jsonInput = File.OpenRead(output);
        using var json = await JsonDocument.ParseAsync(jsonInput, cancellationToken: token);
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
        var document = json.RootElement.GetProperty("document");
        Assert.Equal("awt.ase", document.GetProperty("sourceFormat").GetString());
        Assert.Equal(input.Source.Reference.ToString(), document.GetProperty("sourceIdentity").GetString());
        Assert.Equal(.0254, document.GetProperty("units").GetProperty("metersPerUnit").GetDouble());
        var vertex = document.GetProperty("meshes")[0].GetProperty("primitives")[0].GetProperty("vertices")[0];
        float[] expectedPosition = [2, 3, 4];
        Assert.Equal(expectedPosition, vertex.GetProperty("position").EnumerateArray().Select(value => value.GetSingle()));
        var raw = document.GetProperty("nativeStates").EnumerateArray()
            .Where(row => row.GetProperty("kind").GetString() == "awt.ase.raw").ToArray();
        if (includeNative)
            Assert.Equal(Encoding.UTF8.GetBytes(Triangle), Assert.Single(raw).GetProperty("rawContent").GetBytesFromBase64());
        else Assert.Empty(raw);
        Assert.Empty(Directory.EnumerateFiles(outputRoot, ".multitool-export-*.tmp"));
        await using var original = await source.OpenReadAsync(input.Source.Reference, token);
        using var reader = new StreamReader(original);
        Assert.Equal(Triangle, await reader.ReadToEndAsync(token));
    }

    /// <summary>Unsupported recognition and a failed admitted read cannot replace a destination or count as a write.</summary>
    /// <param name="unsupported">Whether recognition rejects the revision before admission.</param>
    /// <returns>Completion after failure observation and staging cleanup.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedGenerationPreservesExistingDestination(bool unsupported)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var contents = unsupported ? "*3DSMAX_ASCIIEXPORT 201" :
            Triangle.Replace("*MESH_NUMFACES 1", "*MESH_NUMFACES 2", StringComparison.Ordinal);
        var path = await WriteAsync(sourceRoot, "model.ase", contents, token);
        var outputRoot = Path.Combine(fixture.Root, "exports");
        var output = await WriteAsync(outputRoot, "model.json", "previous output", token);
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var failures = new List<Exception>();
        var request = new ModelExportJobRequest(new ModelSourceDumpRequest(input, output, overwrite: true), failures.Add);

        Assert.False(await Operation().ExecuteAsync(request, token));

        var failure = Assert.IsType<InvalidDataException>(Assert.Single(failures));
        Assert.Contains(unsupported ? "Unsupported" : "Failed", failure.Message, StringComparison.Ordinal);
        Assert.Equal("previous output", await File.ReadAllTextAsync(output, token));
        Assert.Equal(output, Assert.Single(Directory.EnumerateFiles(outputRoot)));
        await using var original = await source.OpenReadAsync(input.Source.Reference, token);
        Assert.True(original.CanRead);
    }

    /// <summary>Existing source and companion files remain protected even when their suffix is JSON and overwrite is selected.</summary>
    /// <param name="relativeOutput">An original input or selected companion beneath the retained source root.</param>
    /// <returns>Completion after refusal without input mutation or staging residue.</returns>
    [Theory]
    [InlineData("model.json")]
    [InlineData("clips/animation.json")]
    [InlineData("textures/paint.json")]
    public async Task SourceAndCompanionCollisionsAreRefused(string relativeOutput)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteAsync(sourceRoot, "model.json", Triangle, token);
        var output = relativeOutput == "model.json" ? path :
            await WriteAsync(sourceRoot, relativeOutput, "original companion", token);
        var before = await File.ReadAllBytesAsync(output, token);
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var options = GrannyConversionSelection.CapturePhysicalSelection(sourceRoot, false,
            relativeOutput == "clips/animation.json" ? output : null);
        var request = new ModelExportJobRequest(new ModelSourceDumpRequest(input, output,
            overwrite: true, readerOptions: options));

        var failure = await Assert.ThrowsAsync<IOException>(() => Operation().ExecuteAsync(request, token));

        Assert.Contains(relativeOutput == "model.json" ? "original model" : "retained source folder",
            failure.Message, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(output, token));
        Assert.Empty(Directory.EnumerateFiles(sourceRoot, ".multitool-export-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>Cancellation propagates past the failure observer and a canceled job records no committed output.</summary>
    /// <returns>Completion after direct and job cancellation settle with the existing destination intact.</returns>
    [Fact]
    public async Task CanceledDumpDoesNotPublishOrReportAnIndividualFailure()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteAsync(sourceRoot, "model.ase", Triangle, token);
        var outputRoot = Path.Combine(fixture.Root, "exports");
        var output = await WriteAsync(outputRoot, "model.json", "previous output", token);
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var failures = new List<Exception>();
        var request = new ModelExportJobRequest(new ModelSourceDumpRequest(input, output, overwrite: true), failures.Add);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        var operation = Operation();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(request, canceled.Token));
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);
        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            cancellationToken: canceled.Token);

        Assert.Equal(OperationJobOutcome.Canceled, terminal.Outcome);
        Assert.Empty(terminal.Results);
        Assert.Null(terminal.ExecutionFailure);
        Assert.Empty(failures);
        Assert.Equal("previous output", await File.ReadAllTextAsync(output, token));
        Assert.Equal(output, Assert.Single(Directory.EnumerateFiles(outputRoot)));
        await using var original = await source.OpenReadAsync(input.Source.Reference, token);
        Assert.True(original.CanRead);
    }

    /// <summary>Source units, OMT occurrence, native detail and Granny animation choices are copied before later selection changes.</summary>
    /// <returns>Completion after request capture without reading any model or creating an output directory.</returns>
    [Fact]
    public async Task CapturedShapeAndAnimationChoicesAreImmutable()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteAsync(sourceRoot, "model.bin", "capture only", token);
        var output = Path.Combine(fixture.Root, "exports", "model.json");
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var shape = new ModelSourceDumpRequest(input, output, includeNative: true, overwrite: true,
            sourceMetersPerUnit: .01, omtShapeOrdinal: 7);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/original.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "entry-19"
        };
        var animation = new ModelSourceDumpRequest(input, output, readerOptions: options);
        options.Clear();
        options[GrannyModelSourceOptions.OwnAnimationOption] = "true";
        options[GrannyModelSourceOptions.AnimationSourceOption] = "replacement.gr2";

        var shapeDump = shape.CreateDumpRequest(Stream.Null, token);
        var animationDump = animation.CreateDumpRequest(Stream.Null, token);

        Assert.Same(input, shapeDump.Input);
        Assert.True(shapeDump.IncludeNative);
        Assert.True(shape.Overwrite);
        Assert.Equal(Path.GetFullPath(output), shape.OutputPath);
        Assert.Equal("0.01", shapeDump.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal("7", shapeDump.AppOptions[OmtModelSelection.OptionName]);
        Assert.False(animationDump.IncludeNative);
        Assert.False(animation.Overwrite);
        Assert.False(animationDump.AppOptions.ContainsKey(AseModelUnits.OptionName));
        Assert.False(animationDump.AppOptions.ContainsKey(OmtModelSelection.OptionName));
        Assert.Equal("false", animationDump.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/original.gr2", animationDump.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("entry-19", animationDump.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        var mutableView = Assert.IsAssignableFrom<IDictionary<string, string>>(animation.ReaderOptions);
        Assert.Throws<NotSupportedException>(() => mutableView.Clear());
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
    }

    /// <summary>Capture applies the existing workflow's units, shape and separately owned option validation.</summary>
    /// <returns>Completion without source decoding or output creation.</returns>
    [Fact]
    public async Task InvalidCapturedOptionsAreRejectedBeforeOutput()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteAsync(sourceRoot, "model.bin", "capture only", token);
        var output = Path.Combine(fixture.Root, "exports", "model.json");
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelSourceDumpRequest(input, output, sourceMetersPerUnit: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelSourceDumpRequest(input, output, sourceMetersPerUnit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelSourceDumpRequest(input, output, omtShapeOrdinal: -1));
        var forbidden = new Dictionary<string, string> { [AseModelUnits.OptionName] = "1" };
        Assert.Throws<ArgumentException>(() => new ModelSourceDumpRequest(input, output, readerOptions: forbidden));
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
    }

    /// <summary>Uses the real Shared dump with ample deterministic memory observations, never a substituted serializer.</summary>
    /// <returns>The same job adapter as the GUI with only admission observations controlled by this fixture.</returns>
    private static ModelExportJobOperation Operation() => new(new ModelSourceDumpOperation(
        new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024))));

    /// <summary>Writes one small original input or prior output inside the fixture's owned root.</summary>
    /// <param name="root">The fixture-owned folder.</param>
    /// <param name="relative">The literal relative fixture filename.</param>
    /// <param name="contents">The original UTF-8 content.</param>
    /// <param name="cancellationToken">Cancels fixture writes.</param>
    /// <returns>The physical filename used by input mapping and publication.</returns>
    private static async Task<string> WriteAsync(string root, string relative, string contents, CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, contents, cancellationToken);
        return path;
    }

    private const string Triangle = """
        *3DSMAX_ASCIIEXPORT 200
        *SCENE {
            *SCENE_FIRSTFRAME 0
            *SCENE_LASTFRAME 30
            *SCENE_FRAMESPEED 30
            *SCENE_TICKSPERFRAME 160
        }
        *MATERIAL_LIST {
            *MATERIAL_COUNT 1
            *MATERIAL 0 {
                *MATERIAL_NAME "plain"
                *MATERIAL_DIFFUSE 1 1 1
            }
        }
        *GEOMOBJECT {
            *NODE_NAME "original triangle"
            *MATERIAL_REF 0
            *MESH {
                *TIMEVALUE 0
                *MESH_NUMVERTEX 3
                *MESH_NUMFACES 1
                *MESH_VERTEX_LIST {
                    *MESH_VERTEX 0 2 3 4
                    *MESH_VERTEX 1 3 3 4
                    *MESH_VERTEX 2 2 4 4
                }
                *MESH_FACE_LIST {
                    *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0
                }
                *MESH_NUMTVERTEX 3
                *MESH_NUMTVFACES 1
                *MESH_TVERTLIST {
                    *MESH_TVERT 0 0 0 0
                    *MESH_TVERT 1 1 0 0
                    *MESH_TVERT 2 0 1 0
                }
                *MESH_TFACELIST { *MESH_TFACE 0 0 1 2 }
                *MESH_NORMALS {
                    *MESH_FACENORMAL 0 0 0 1
                    *MESH_VERTEXNORMAL 0 0 0 1
                    *MESH_VERTEXNORMAL 1 0 0 1
                    *MESH_VERTEXNORMAL 2 0 0 1
                }
            }
        }
        """;
}

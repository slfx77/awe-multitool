using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks certified retained-native publication and its separation from compatibility previews and reporting.</summary>
public sealed class NativeModelExportOperationTests
{
    /// <summary>Both native deformation modes publish through the certified writer without invoking a browser projection.</summary>
    /// <param name="skinned">Whether source vertices carry ordered Granny weight bytes instead of a rigid palette attachment.</param>
    /// <returns>Completion after the real output, complete writer result and unchanged source are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeArithmeticUsesCertifiedWriterWithoutBrowserProjection(bool skinned)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var scene = NativeScene(skinned);
        var transforms = scene.Nodes.Select(node => node.LocalTransform).ToArray();
        var raw = scene.NativeStates.Select(state => state.CopyRawContent()).ToArray();
        var prepared = ModelPreviewPreparation.FromScene(scene, 1,
            _ => throw new InvalidOperationException("File output must not invoke browser compatibility encoding."), token);

        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, directory.Root, "native"), token);

        var written = Assert.IsType<ModelWriteResult>(result.WriteResult);
        Assert.Equal(ModelItemOutcome.Converted, written.Outcome);
        Assert.Equal(written.OutputPath, result.OutputPath);
        Assert.Equal(1, result.Triangles);
        Assert.Equal(0, written.Fidelity.PendingCount);
        Assert.NotEmpty(written.Fidelity.Rows);
        var bytes = await File.ReadAllBytesAsync(written.OutputPath, token);
        Assert.Equal(bytes.LongLength, written.BytesWritten);
        Assert.NotNull(ModelRoot.ParseGLB(bytes).Extras?["multitoolFidelity"]);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Equal(transforms, scene.Nodes.Select(node => node.LocalTransform));
        for (var index = 0; index < raw.Length; index++) Assert.Equal(raw[index], scene.NativeStates[index].CopyRawContent());
    }

    /// <summary>Writer skips preserve an existing file and are not returned as another successful publication.</summary>
    /// <returns>Completion after the original destination bytes and explicit skip result are checked.</returns>
    [Fact]
    public async Task NativeSkipPreservesExistingOutputAndFidelity()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "native.glb");
        byte[] original = [4, 9, 2];
        await File.WriteAllBytesAsync(path, original, token);
        var prepared = ModelPreviewPreparation.FromScene(NativeScene(true), 1, token);

        var result = await AweOperations.ExportModelAsync(
            new ModelExportRequest(prepared, directory.Root, "native") { Overwrite = false }, token);

        Assert.Null(result.OutputPath);
        var written = Assert.IsType<ModelWriteResult>(result.WriteResult);
        Assert.Equal(ModelItemOutcome.Skipped, written.Outcome);
        Assert.Equal(path, written.OutputPath);
        Assert.Equal(0, written.BytesWritten);
        Assert.NotEmpty(written.Fidelity.Rows);
        Assert.Equal(original, await File.ReadAllBytesAsync(path, token));
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>An original GLB imported for native viewing remains byte-authoritative when exported again.</summary>
    /// <returns>Completion after byte identity and absence of a newly generated writer report are checked.</returns>
    [Fact]
    public async Task ImportedNativeOutputKeepsOriginalBytes()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var first = await AweOperations.ExportModelAsync(new ModelExportRequest(
            ModelPreviewPreparation.FromScene(NativeScene(true), 1, token), directory.Root, "original"), token);
        var original = await File.ReadAllBytesAsync(first.OutputPath!, token);
        var imported = ModelPreviewPreparation.FromGlb(original, "imported", "fixture:original.glb", token);
        Assert.NotNull(imported.SharedScene);
        Assert.False(imported.SourceGlbSha256.IsEmpty);

        var copied = await AweOperations.ExportModelAsync(new ModelExportRequest(imported, directory.Root, "copy"), token);

        Assert.Null(copied.WriteResult);
        Assert.Equal(original, await File.ReadAllBytesAsync(copied.OutputPath!, token));
    }

    /// <summary>An explicit empty native timeline survives certified publication and reimport without inventing clips.</summary>
    /// <returns>Completion after the committed policy, retained source identity and imported rest selection are checked.</returns>
    [Fact]
    public async Task NativeTimelineIsNotSilentlyRemoved()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "native.glb");
        byte[] original = [8, 3, 6];
        await File.WriteAllBytesAsync(path, original, token);
        var timeline = new SceneAnimationTimeline(NativeScene(true), [], token);
        var prepared = ModelPreviewPreparation.FromTimeline(timeline, 1, token);

        var result = await AweOperations.ExportModelAsync(
            new ModelExportRequest(prepared, directory.Root, "native"), token);

        Assert.Equal(path, result.OutputPath);
        Assert.Equal(ModelItemOutcome.Converted, Assert.IsType<ModelWriteResult>(result.WriteResult).Outcome);
        Assert.Same(timeline, prepared.AnimationTimeline);
        var bytes = await File.ReadAllBytesAsync(path, token);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.Empty(graph.LogicalAnimations);
        Assert.NotNull(graph.Extras?["multitoolAnimationTimeline"]);
        var imported = ModelPreviewPreparation.FromGlb(bytes, "native", "fixture:native.glb", token);
        var restored = Assert.IsType<SceneAnimationTimeline>(imported.AnimationTimeline);
        Assert.Same(imported.SharedScene, restored.Document);
        Assert.Empty(restored.Clips);
        Assert.Empty(restored.Document.Animations);
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>Ordinary timeline export keeps its established metadata-aware bytes outside the native migration branch.</summary>
    /// <returns>Completion after exact existing output bytes and timeline metadata are checked.</returns>
    [Fact]
    public async Task OrdinaryTimelineKeepsCompatibilityMetadata()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase");
        var legacy = AseSceneBuilder.Build(AseParser.ParseFile(path), cancellationToken: token);
        var encoded = GltfModelExporter.BuildGlbBytes(legacy).GlbBytes!;
        var scene = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(encoded, "ordinary", "fixture:ordinary", token).SharedScene);
        var prepared = ModelPreviewPreparation.FromTimeline(new SceneAnimationTimeline(scene, [], token), 1, token);
        var expected = prepared.GetExportGlb(token).Glb;

        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, directory.Root, "ordinary"), token);

        var actual = await File.ReadAllBytesAsync(result.OutputPath!, token);
        Assert.Equal(expected, actual);
        Assert.Null(result.WriteResult);
        Assert.NotNull(ModelRoot.ParseGLB(actual).Extras?["aweAnimationTimeline"]);
    }

    /// <summary>A reporting exception remains separate from the confirmed write and resets before a later invocation.</summary>
    /// <returns>Completion after the actual write count, result observation and independent failure are checked.</returns>
    [Fact]
    public async Task ReportFailureDoesNotTurnPublicationIntoWriteFailure()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromScene(NativeScene(false), 1, token);
        var failure = new InvalidOperationException("Synthetic report failure after commit.");
        var failReport = true;
        var writeFailures = new List<Exception>();
        ModelExportResult? observed = null;
        var request = new ModelExportJobRequest(new ModelExportRequest(prepared, directory.Root, "native"),
            writeFailures.Add, result =>
            {
                observed = result;
                if (failReport) throw failure;
            });
        var operation = new ModelExportJobOperation();

        Assert.True(await operation.ExecuteAsync(request, token));
        Assert.Same(failure, request.ExportObserverFailure);
        Assert.Empty(writeFailures);
        var confirmed = Assert.IsType<ModelExportResult>(observed);
        Assert.NotNull(confirmed.WriteResult);
        Assert.True(File.Exists(confirmed.OutputPath));
        failReport = false;
        Assert.True(await operation.ExecuteAsync(request, token));
        Assert.Null(request.ExportObserverFailure);
    }

    /// <summary>An empty retained native rig creates no directory, regardless of its certified arithmetic marker.</summary>
    /// <returns>Completion after the unchanged no-geometry result and absence of output are checked.</returns>
    [Fact]
    public async Task EmptyNativeGeometryCreatesNoOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var frame = Assert.IsType<SceneGranny2Frame>(NativeScene(false).Nodes.First(node => node.Granny2Transform is not null).Granny2Transform);
        var scene = new ModelDocument("fixture", "empty", [new SceneDefinition("empty", [0])],
            [new SceneNode("bone", frame)], [], [], [], []);
        var prepared = ModelPreviewPreparation.FromScene(scene, 1, token);

        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, directory.Root, "empty"), token);

        Assert.Equal(new ModelExportResult(null, 0), result);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Builds a tiny retained rig from literal synthetic Granny fixture bytes through the production preparation.</summary>
    /// <param name="skinned">Whether to retain raw weight bytes or a rigid palette attachment.</param>
    /// <returns>An owned native scene requiring certified export lowering.</returns>
    private static ModelDocument NativeScene(bool skinned) => Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(
        Gr2BindShearFixture.Create(skinned, Matrix4x4.Identity, shearedPlacement: true), "native",
        sourceIdentity: "fixture:native.gr2", cancellationToken: TestContext.Current.CancellationToken));
}

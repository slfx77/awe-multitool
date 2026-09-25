using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks partial prepared exports without weakening original-source fidelity admission.</summary>
public sealed class SharedGltfLimitedExportTests
{
    private static readonly string[] Limitations =
        ["An unsupported source curve remains absent.", "Original diagnostic\r\nwith Unicode: λ", "An unsupported source curve remains absent."];
    private static readonly float[] SampleTimes = [0, .25f, .75f, 1.5f, 2];

    /// <summary>The existing partial-output policy retains all prepared matrix/standard channels through the shared writer.</summary>
    /// <param name="kind">The explicit Granny producer.</param>
    /// <param name="disk">Whether to exercise ordinary disk output or retained browser bytes.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1, false)]
    [InlineData(ModelSourceKind.Granny1, true)]
    [InlineData(ModelSourceKind.Granny2, false)]
    [InlineData(ModelSourceKind.Granny2, true)]
    public void PartialPreparedOutputMatchesLegacyDeformation(ModelSourceKind kind, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Limited(kind);
        var before = source.ExtrasJson;
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(source, out _, out _, token));
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
        var legacyBytes = Export(Limited(ModelSourceKind.Generic), disk);
        var bytes = Export(source, disk);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Null(ModelRoot.ParseGLB(legacyBytes).Extras?["multitoolSceneSource"]);
        Assert.Equal(27, graph.Extras!["sourceMarker"]!.GetValue<int>());
        AssertDisclosure(graph, Limitations);
        var expected = Reopen(legacyBytes);
        var actual = Reopen(bytes);
        Assert.Equal(expected.Animations.Select(static clip => clip.Name), actual.Animations.Select(static clip => clip.Name));
        Assert.Equal(expected.Animations.Select(static clip => clip.DurationSeconds),
            actual.Animations.Select(static clip => clip.DurationSeconds));
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        AssertSameDeformation(expected, actual);
        Assert.Equal(before, source.ExtrasJson);
        Assert.Equal(Limitations, source.NativePreviewLimitations);
        Assert.Equal(2, source.SkeletalAnimations.Count);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Partial-channel disclosure does not require generated files to discard complete prepared skin influences.</summary>
    /// <param name="matrix">Whether the supported deformation uses the exact matrix protocol.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedFilesRetainCompleteInfluences(bool matrix)
    {
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, matrix);
        source.NativePreviewLimitations.AddRange(Limitations);
        var output = GltfModelExporter.BuildExportGlbBytes(source, token);
        Assert.Equal(1, output.Triangles);
        var bytes = Assert.IsType<byte[]>(output.GlbBytes);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertDisclosure(graph, Limitations);
        var primitive = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.Equal(new Vector4(4, 0, 0, 0), primitive.GetVertexAccessor("JOINTS_1").AsVector4Array()[0]);
        Assert.Equal(new Vector4(.5f, 0, 0, 0), primitive.GetVertexAccessor("WEIGHTS_1").AsVector4Array()[0]);
        var reference = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, matrix);
        var expected = Reopen(Assert.IsType<byte[]>(GltfModelExporter.BuildExportGlbBytes(reference, token).GlbBytes));
        AssertSameDeformation(expected, Reopen(bytes));
        Assert.Equal(Limitations, source.NativePreviewLimitations);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Generated provenance cannot overwrite a source claim or leave output after canceled preparation.</summary>
    [Fact]
    public void ConflictingDisclosureAndCancellationCreateNoFiles()
    {
        using var output = new ModelExportTestDirectory();
        var source = Limited(ModelSourceKind.Granny2);
        const string metadata = "{\"aweExportLimitations\":{\"nativeFidelity\":true}}";
        source.ExtrasJson = metadata;
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, output.Root, "collision",
            TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled",
            new CancellationToken(true)));
        Assert.Equal(metadata, source.ExtrasJson);
        Assert.Equal(Limitations, source.NativePreviewLimitations);
        if (Directory.Exists(output.Root)) Assert.Empty(Directory.EnumerateFiles(output.Root));
    }

    /// <summary>The metadata helper publishes only a complete record and leaves unrestricted exports untouched.</summary>
    [Fact]
    public void MetadataIsAtomicAndAbsentForCompleteSources()
    {
        var token = TestContext.Current.CancellationToken;
        var extras = new JsonObject { ["retained"] = 1 };
        Assert.Throws<OperationCanceledException>(() => AweExportLimitations.Record(extras, Limitations, new CancellationToken(true)));
        Assert.Single(extras);
        AweExportLimitations.Record(extras, [], token);
        Assert.Single(extras);
        var source = NativeLegacyGlbFixture.MatrixAnimation();
        var bytes = Assert.IsType<byte[]>(GltfModelExporter.BuildBrowserGlbBytes(source, token).GlbBytes);
        Assert.Null(ModelRoot.ParseGLB(bytes).Extras?["aweExportLimitations"]);
    }

    /// <summary>Preserves exact duplicate messages, ordering and partial-fidelity classification in serialized output.</summary>
    /// <param name="graph">The actual GLB read back through its public reader.</param>
    /// <param name="expected">Original unmodified producer diagnostics.</param>
    private static void AssertDisclosure(ModelRoot graph, IReadOnlyList<string> expected)
    {
        var disclosure = Assert.IsType<JsonObject>(graph.Extras?["aweExportLimitations"]);
        Assert.Equal(1, disclosure["version"]!.GetValue<int>());
        Assert.Equal("legacy-prepared-channels", disclosure["policy"]!.GetValue<string>());
        Assert.False(disclosure["nativeFidelity"]!.GetValue<bool>());
        Assert.Equal(expected, disclosure["limitations"]!.AsArray().Select(static row => row!.GetValue<string>()));
    }

    /// <summary>Creates the same prepared channels for current exports and the frozen legacy baseline.</summary>
    /// <param name="kind">The source family, with Generic identifying the frozen legacy fixture.</param>
    /// <returns>A privately owned model with exact limitation text and unrelated source metadata.</returns>
    private static LegacyModelDocument Limited(ModelSourceKind kind)
    {
        var source = NativeLegacyGlbFixture.MatrixAnimation(kind);
        source.NativePreviewLimitations.AddRange(Limitations);
        source.ExtrasJson = "{\"sourceMarker\":27}";
        return source;
    }

    /// <summary>Reads the frozen Generic baseline or exercises the current production output route.</summary>
    /// <param name="source">The prepared model identifying the baseline or current export.</param>
    /// <param name="disk">Whether to use the CLI-compatible disk route.</param>
    /// <returns>Frozen legacy or current encoded GLB bytes.</returns>
    private static byte[] Export(LegacyModelDocument source, bool disk) => source.SourceKind == ModelSourceKind.Generic
        ? LegacyGltfBaseline.Read(source, disk, () => ExportActual(source, disk))
        : ExportActual(source, disk);

    /// <summary>Exercises the real staged disk publisher or browser encoder, including explicit baseline capture.</summary>
    /// <param name="source">The prepared model.</param>
    /// <param name="disk">Whether to use the CLI-compatible disk route.</param>
    /// <returns>Actual encoded GLB bytes.</returns>
    private static byte[] ExportActual(LegacyModelDocument source, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        if (!disk) return Assert.IsType<byte[]>(GltfModelExporter.BuildBrowserGlbBytes(source, token).GlbBytes);
        using var output = new ModelExportTestDirectory();
        var saved = GltfModelExporter.Save(source, output.Root, "partial", token);
        Assert.Equal(1, saved.Triangles);
        return File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
    }

    /// <summary>Reads an actual file representation while keeping its admitted prepared channels distinct from source fidelity.</summary>
    /// <param name="bytes">Owned serialized output.</param>
    /// <returns>The decoded shared scene.</returns>
    private static ModelDocument Reopen(byte[] bytes)
    {
        var reopened = ModelPreviewPreparation.FromGlb(bytes, "partial", "fixture:partial",
            TestContext.Current.CancellationToken);
        Assert.Null(reopened.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(reopened.SharedScene);
    }

    /// <summary>Compares every vertex across all emitted clips and between-key sample positions.</summary>
    /// <param name="expected">The decoded frozen legacy compatibility reference.</param>
    /// <param name="actual">The new shared-writer output.</param>
    private static void AssertSameDeformation(ModelDocument expected, ModelDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        var left = new ScenePoseEvaluator(expected, token);
        var right = new ScenePoseEvaluator(actual, token);
        var leftPose = left.CreateWorkspace(expected.DefaultSceneIndex, token);
        var rightPose = right.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        for (var clip = 0; clip < expected.Animations.Count; clip++)
            foreach (var time in SampleTimes)
            {
                left.EvaluateClip(leftPose, clip, time, token);
                right.EvaluateClip(rightPose, clip, time, token);
                Assert.Equal(leftPose.Instances.Count, rightPose.Instances.Count);
                for (var instance = 0; instance < leftPose.Instances.Count; instance++)
                {
                    var positions = leftPose.GetWorldPositions(instance).Span;
                    var result = rightPose.GetWorldPositions(instance).Span;
                    Assert.Equal(positions.Length, result.Length);
                    for (var vertex = 0; vertex < positions.Length; vertex++)
                        Assert.True(Vector3.Distance(positions[vertex], result[vertex]) < .0001f);
                }
            }
    }
}

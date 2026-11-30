using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks export key normalization against authored values, independent skin poses and strict native source admission.</summary>
public sealed class SharedGltfTransformExportTests
{
    private static readonly float[] UnsortedTimes = [1, 0, .5f, 0];
    private static readonly float[] OrderedTimes = [0, .5f, 1];
    private static readonly float[] EndpointTimes = [0, 1];
    private static readonly float[] SingleTime = [2];
    private static readonly float[] RepeatedTime = [2, 2, 2];
    private static readonly float[] MatrixTimes = [-1, 0, 0, 2];
    private static readonly float[] SampleTimes = [0, .25f, .5f, 1, 0];
    private static readonly Quaternion QuarterTurn = new(0, 0, MathF.Sqrt(.5f), MathF.Sqrt(.5f));
    private static readonly Quaternion HalfTurn = new(0, 0, 1, 0);
    private static readonly Vector3[] SourceTranslations = [new(0, 12, 0), new(0, 100, 0), new(0, 10, 0), new(0, 8, 0)];
    private static readonly Quaternion[] SourceRotations = [HalfTurn, QuarterTurn, QuarterTurn, Quaternion.Identity];
    private static readonly Vector3[] SourceScales = [new(3), new(100), new(2), Vector3.One];
    private static readonly Vector3[] OrderedTranslations = [new(0, 8, 0), new(0, 10, 0), new(0, 12, 0)];
    private static readonly Quaternion[] OrderedRotations = [Quaternion.Identity, QuarterTurn, HalfTurn];
    private static readonly Vector3[] OrderedScales = [Vector3.One, new(2), new(3)];

    /// <summary>All three components sort whole keys and keep the last duplicate without changing complete skin deformation.</summary>
    /// <param name="route">Browser-compatible ordinary skin, CLI file, or registered prepared GUI file.</param>
    /// <param name="influenceCount">Five or ten source influences before the browser-compatible fixture projection.</param>
    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    public async Task TrsKeysRetainLastValuesAndIndependentNativePoses(int route, int influenceCount)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Skin(influenceCount, browserCompatible: route == 0);
        var track = new ModelBoneTrack(influenceCount, UnsortedTimes.ToArray(), SourceTranslations.ToArray(),
            SourceRotations.ToArray(), SourceScales.ToArray());
        source.SkeletalAnimations[0].Tracks.Clear();
        source.SkeletalAnimations[0].Tracks.Add(track);
        var snapshot = Snapshot(track);
        Assert.Throws<InvalidDataException>(() => ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
        byte[] bytes;
        if (route == 0)
            bytes = Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes);
        else if (route == 1)
        {
            var saved = GltfModelExporter.Save(source, output.Root, "ordered", token);
            Assert.Equal(1, saved.Triangles);
            bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
        }
        else
        {
            var prepared = new ModelPreviewPreparation(source, 1);
            var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "ordered"), token);
            Assert.Equal(1, saved.Triangles);
            bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
            Assert.Equal(prepared.GetExportGlb(token).Glb, bytes);
        }
        var graph = SharedGraph(bytes);
        var node = graph.LogicalNodes[influenceCount];
        var animation = Assert.Single(graph.LogicalAnimations);
        var translations = animation.FindTranslationChannel(node).GetTranslationSampler().GetLinearKeys().ToArray();
        var rotations = animation.FindRotationChannel(node).GetRotationSampler().GetLinearKeys().ToArray();
        var scales = animation.FindScaleChannel(node).GetScaleSampler().GetLinearKeys().ToArray();
        Assert.Equal(OrderedTimes, translations.Select(static key => key.Key));
        Assert.Equal(OrderedTimes, rotations.Select(static key => key.Key));
        Assert.Equal(OrderedTimes, scales.Select(static key => key.Key));
        Assert.Equal(OrderedTranslations, translations.Select(static key => key.Value));
        Assert.Equal(OrderedRotations, rotations.Select(static key => key.Value));
        Assert.Equal(OrderedScales, scales.Select(static key => key.Value));
        var weight = influenceCount == 5 ? .5f : .25f;
        if (route == 0) weight = 1;
        if (route != 0)
        {
            var primitive = graph.LogicalMeshes[0].Primitives[0];
            Assert.Equal(weight, primitive.GetVertexAccessor("WEIGHTS_" + ((influenceCount - 1) / 4))
                .AsVector4Array()[0][(influenceCount - 1) % 4]);
        }
        var scene = Reopen(source, bytes);
        foreach (var time in SampleTimes)
        {
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * time);
            AssertPose(scene, time, point => (1 - weight) * point + weight *
                (Vector3.Transform((point - new Vector3(0, 2, 0)) * (1 + 2 * time), rotation) + new Vector3(0, 8 + 4 * time, 0)));
        }
        AssertUnchanged(snapshot, Assert.Single(source.SkeletalAnimations[0].Tracks));
        Assert.Throws<InvalidDataException>(() => ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Repeated source tracks share each exact node/component curve and later tracks replace only their authored keys.</summary>
    [Fact]
    public void RepeatedComponentTracksMergeInSourceOrder()
    {
        var source = Skin(5, browserCompatible: true);
        var tracks = source.SkeletalAnimations[0].Tracks;
        tracks.Clear();
        tracks.Add(new ModelBoneTrack(5, [0, 1], [new(0, 8, 0), new(0, 10, 0)],
            null, [Vector3.One, new(3)]));
        tracks.Add(new ModelBoneTrack(5, [0, .5f], [new(0, 100, 0), new(0, 9, 0)],
            [Quaternion.Identity, QuarterTurn], [new(2), new(2)]));
        tracks.Add(new ModelBoneTrack(5, [0], [new(0, 8, 0)], null, null));
        var snapshots = tracks.Select(Snapshot).ToArray();
        var bytes = GltfModelExporter.BuildGlbBytes(source).GlbBytes!;
        var graph = SharedGraph(bytes);
        var animation = Assert.Single(graph.LogicalAnimations);
        Assert.Equal(3, animation.Channels.Count);
        var translation = animation.FindTranslationChannel(graph.LogicalNodes[5]).GetTranslationSampler();
        Assert.Equal(OrderedTimes, translation.GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(new Vector3(0, 8, 0), translation.CreateCurveSampler().GetPoint(0));
        Assert.Equal(new Vector3(0, 9, 0), translation.CreateCurveSampler().GetPoint(.5f));
        Assert.Equal(new Vector3(0, 10, 0), translation.CreateCurveSampler().GetPoint(1));
        AssertPose(Reopen(source, bytes), .5f, point =>
            Vector3.Transform((point - new Vector3(0, 2, 0)) * 2, QuarterTurn) + new Vector3(0, 9, 0));
        Assert.Equal(3, tracks.Count);
        for (var index = 0; index < tracks.Count; index++) AssertUnchanged(snapshots[index], tracks[index]);
    }

    /// <summary>Each component consumes its own paired prefix before sorting, including ignoring excess values without key times.</summary>
    [Fact]
    public void UnequalChannelLengthsRetainLegacyPairedPrefixes()
    {
        var source = Skin(5, browserCompatible: true);
        var track = new ModelBoneTrack(5, UnsortedTimes.ToArray(), SourceTranslations.Take(3).ToArray(),
            [.. SourceRotations, new Quaternion(0, 0, -1, 0)], [new(3), Vector3.One]);
        source.SkeletalAnimations[0].Tracks.Clear();
        source.SkeletalAnimations[0].Tracks.Add(track);
        var snapshot = Snapshot(track);
        var bytes = GltfModelExporter.BuildGlbBytes(source).GlbBytes!;
        var graph = SharedGraph(bytes);
        var animation = Assert.Single(graph.LogicalAnimations);
        var target = graph.LogicalNodes[5];
        var translation = animation.FindTranslationChannel(target).GetTranslationSampler();
        Assert.Equal(OrderedTimes, translation.GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(new Vector3(0, 100, 0), translation.CreateCurveSampler().GetPoint(0));
        Assert.Equal(OrderedTimes, animation.FindRotationChannel(target).GetRotationSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(EndpointTimes, animation.FindScaleChannel(target).GetScaleSampler().GetLinearKeys().Select(static key => key.Key));
        AssertPose(Reopen(source, bytes), .5f, point =>
            Vector3.Transform((point - new Vector3(0, 2, 0)) * 2, QuarterTurn) + new Vector3(0, 10, 0));
        AssertUnchanged(snapshot, track);
    }

    /// <summary>One surviving key stays constant on both sides of its timestamp without changing authored clip duration.</summary>
    /// <param name="duplicates">Whether the constant comes from repeated times or one original key.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SingleSurvivingKeyRetainsConstantPoseAndDuration(bool duplicates)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Skin(5);
        var track = new ModelBoneTrack(5, duplicates ? RepeatedTime.ToArray() : SingleTime.ToArray(),
            duplicates ? [new(0, 100, 0), new(0, 50, 0), new(0, 10, 0)] : [new(0, 10, 0)], null, null);
        source.SkeletalAnimations[0].Tracks.Clear();
        source.SkeletalAnimations[0].Tracks.Add(track);
        source.SkeletalAnimations[0].Duration = 3;
        var snapshot = Snapshot(track);
        var saved = GltfModelExporter.Save(source, output.Root, "constant", token);
        var bytes = File.ReadAllBytes(saved.OutputPath!);
        var graph = SharedGraph(bytes);
        var sampler = graph.LogicalAnimations[0].FindTranslationChannel(graph.LogicalNodes[5]).GetTranslationSampler();
        Assert.Equal(SingleTime, sampler.GetLinearKeys().Select(static key => key.Key));
        var reopened = Reopen(source, bytes);
        Assert.Equal(3, Assert.Single(reopened.Animations).DurationSeconds);
        AssertPose(reopened, 0, static point => point + new Vector3(0, 4, 0));
        AssertPose(reopened, 2, static point => point + new Vector3(0, 4, 0));
        AssertPose(reopened, 3, static point => point + new Vector3(0, 4, 0));
        AssertUnchanged(snapshot, track);
    }

    /// <summary>Export sorting affects ordinary TRS only; signed repeated matrix knots retain native next-key semantics.</summary>
    [Fact]
    public void MixedMatrixKnotsRemainExactBesideNormalizedTrs()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 10, matrixAnimation: true);
        var clip = source.SkeletalAnimations[0];
        clip.Tracks.Add(new ModelBoneTrack(1, [1, 0, 0], [new(0, 3, 0), new(0, 100, 0), Vector3.UnitY], null, null));
        Matrix4x4[] matrices = [Matrix4x4.CreateTranslation(0, 6, 0), Matrix4x4.CreateTranslation(0, 7, 0),
            Matrix4x4.CreateTranslation(0, 8, 0), Matrix4x4.CreateTranslation(0, 12, 0)];
        clip.MatrixTracks[0] = new ModelMatrixTrack(10, MatrixTimes.ToArray(), matrices.ToArray(), ModelKeyframeInterpolation.StepNext);
        var saved = GltfModelExporter.Save(source, output.Root, "mixed", token);
        var bytes = File.ReadAllBytes(saved.OutputPath!);
        var graph = SharedGraph(bytes);
        Assert.NotNull(graph.Extras?["aweMatrixAnimations"]);
        var scene = Reopen(source, bytes);
        var matrix = Assert.Single(Assert.Single(scene.Animations).MatrixTracks);
        Assert.Equal(MatrixTimes, matrix.Times);
        Assert.Equal(matrices, matrix.Matrices);
        Assert.Equal(SceneMatrixInterpolation.NextKey, matrix.Interpolation);
        AssertPose(scene, 0, static point => point + new Vector3(0, 2.5f, 0));
        AssertPose(scene, 1, static point => point + new Vector3(0, 2.625f, 0));
        Assert.Equal(MatrixTimes, clip.MatrixTracks[0].Times);
        Assert.Equal(matrices, clip.MatrixTracks[0].Matrices);
    }

    /// <summary>Invalid times remain behind the explicit full-influence file refusal instead of being dropped during ordering.</summary>
    /// <param name="invalidTime">A negative or nonfinite source key outside standard glTF time semantics.</param>
    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidTrsTimesCannotPublishTruncatedSkin(float invalidTime)
    {
        using var output = new ModelExportTestDirectory();
        var source = Skin(5);
        var original = source.SkeletalAnimations[0].Tracks[0];
        source.SkeletalAnimations[0].Tracks[0] = original with { Times = [invalidTime, 1] };
        var token = TestContext.Current.CancellationToken;
        Assert.Throws<NotSupportedException>(() => GltfModelExporter.Save(source, output.Root, "invalid-time", token));
        Assert.Throws<NotSupportedException>(() => new ModelPreviewPreparation(source, 1).GetExportGlb(token));
        Assert.False(Directory.Exists(output.Root));
        Assert.Equal(invalidTime, source.SkeletalAnimations[0].Tracks[0].Times[0]);
    }

    /// <summary>Reuses complete skin data, optionally making the final joint the single browser-supported binding.</summary>
    /// <param name="count">Five or ten source palette entries.</param>
    /// <param name="browserCompatible">Whether to use one influence so ordinary browser export reaches Shared.</param>
    /// <returns>The source fixture with one animated final joint.</returns>
    private static LegacyModelDocument Skin(int count, bool browserCompatible = false)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(count == 5 ? ModelSourceKind.Granny1 : ModelSourceKind.Granny2,
            count, matrixAnimation: false);
        if (!browserCompatible) return source;
        var primitive = source.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(new Vector4(count - 1, 0, 0, 0), new Vector4(1, 0, 0, 0));
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [binding, binding, binding]
        };
        return source;
    }

    /// <summary>Parses real GLB bytes and requires the shared graph writer's source identity.</summary>
    /// <param name="bytes">Encoded output from the requested production route.</param>
    /// <returns>The parsed graph.</returns>
    private static ModelRoot SharedGraph(byte[] bytes)
    {
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        return graph;
    }

    /// <summary>Imports the exact exported GLB through the application's native preparation boundary.</summary>
    /// <param name="source">The source identity used when reopening.</param>
    /// <param name="bytes">The actual browser or file output.</param>
    /// <returns>The complete native shared scene.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Compares every source vertex with an independent weighted point calculation.</summary>
    /// <param name="scene">The reopened native scene.</param>
    /// <param name="time">The absolute clip time to sample.</param>
    /// <param name="expected">Independent expected world point for each original mesh-space vertex.</param>
    private static void AssertPose(ModelDocument scene, float time, Func<Vector3, Vector3> expected)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, 0, time, token);
        Assert.Single(pose.Instances);
        var actual = pose.GetWorldPositions(0).Span;
        var vertices = scene.Meshes[0].Primitives[0].Vertices;
        for (var vertex = 0; vertex < actual.Length; vertex++)
            Assert.True(Vector3.Distance(expected(vertices[vertex].Position), actual[vertex]) < .0001f);
    }

    /// <summary>Copies all source domains before export so in-place sorting or replacement cannot hide behind shared references.</summary>
    /// <param name="track">The authored track before normalization.</param>
    /// <returns>An independent snapshot of every provided channel.</returns>
    private static ModelBoneTrack Snapshot(ModelBoneTrack track) => track with
    {
        Times = track.Times.ToArray(),
        Translations = track.Translations?.ToArray(),
        Rotations = track.Rotations?.ToArray(),
        Scales = track.Scales?.ToArray()
    };

    /// <summary>Requires export to leave source key order, values and channel presence unchanged.</summary>
    /// <param name="expected">The independent pre-export snapshot.</param>
    /// <param name="actual">The original source after export.</param>
    private static void AssertUnchanged(ModelBoneTrack expected, ModelBoneTrack actual)
    {
        Assert.Equal(expected.NodeIndex, actual.NodeIndex);
        Assert.Equal(expected.Times, actual.Times);
        Assert.Equal(expected.Translations, actual.Translations);
        Assert.Equal(expected.Rotations, actual.Rotations);
        Assert.Equal(expected.Scales, actual.Scales);
    }
}

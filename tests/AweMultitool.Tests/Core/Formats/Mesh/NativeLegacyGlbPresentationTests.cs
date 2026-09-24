using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks legacy-only metadata on real exported geometry through AWE's native preparation boundary.</summary>
public sealed class NativeLegacyGlbPresentationTests
{
    /// <summary>Legacy effects become typed presentation while original viewer/export bytes and duplicate placement identities survive.</summary>
    /// <param name="throughFileBuilder">Whether preparation enters through the production file reader or its direct GLB seam.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnEffectExportsPreservePresentationAcrossIndependentClockSamples(bool throughFileBuilder)
    {
        var token = TestContext.Current.CancellationToken;
        var source = NativeLegacyGlbFixture.Effects();
        var expected = Adapt(source);
        var bytes = Export(source);
        var path = Path.Combine(Path.GetTempPath(), "awe-legacy-glb-" + Guid.NewGuid().ToString("N") + ".glb");
        try
        {
            ModelPreviewPreparation preparation;
            if (throughFileBuilder)
            {
                File.WriteAllBytes(path, bytes);
                preparation = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, source.Name),
                    cancellationToken: token);
            }
            else preparation = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
            Assert.Null(preparation.NativeUnsupportedReason);
            var actual = Assert.IsType<ModelDocument>(preparation.SharedScene);
            Assert.Equal(bytes, preparation.GetGlb(token).Glb);
            if (!throughFileBuilder) Assert.Same(bytes, preparation.GetGlb(token).Glb);
            Assert.Equal(throughFileBuilder ? path : source.SourceIdentity, actual.SourceIdentity);
            Assert.Equal(1f, Assert.Single(actual.Animations).DurationSeconds);
            Assert.Equal(7, actual.Nodes.Count(static node => node.MeshIndex.HasValue));
            Assert.All(actual.Nodes.Where(static node => node.MeshIndex.HasValue), static node => Assert.Equal("same", node.Name));
            var nodes = MatchPlacements(expected, actual);
            Assert.Equal(nodes.Length, nodes.Distinct().Count());
            Assert.NotEqual(nodes[0], nodes[6]);
            Assert.Equal(SceneAlphaMode.Additive, MaterialAt(actual, nodes[3]).AlphaMode);
            Assert.Equal(SceneAlphaMode.Additive, MaterialAt(actual, nodes[4]).AlphaMode);
            Assert.Equal(SceneAlphaMode.Opaque, MaterialAt(actual, nodes[0]).AlphaMode);
            Assert.Equal("7", actual.Nodes[nodes[3]].Presentation!.Flipbook!.GroupIdentity);
            Assert.Equal(0, actual.Nodes[nodes[3]].Presentation!.Flipbook!.FrameIndex);
            Assert.Equal(1, actual.Nodes[nodes[4]].Presentation!.Flipbook!.FrameIndex);
            Assert.All(actual.Meshes.SelectMany(static mesh => mesh.Primitives).SelectMany(static primitive => primitive.Vertices),
                static vertex => Assert.True(Vector3.Distance(vertex.Normal, Vector3.UnitZ) < .0001f));
            ComparePresentationSamples(expected, actual, nodes);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Full shear controls, combined standard channels, matrix-only clips and native endpoint rules survive actual exported accessors.</summary>
    [Fact]
    public void OwnMatrixExportsPreservePoseAndOriginalBytes()
    {
        var source = NativeLegacyGlbFixture.MatrixAnimation();
        var expected = Adapt(source);
        var bytes = Export(source);
        var token = TestContext.Current.CancellationToken;
        var preparation = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
        Assert.Null(preparation.NativeUnsupportedReason);
        var actual = Assert.IsType<ModelDocument>(preparation.SharedScene);
        Assert.Same(bytes, preparation.GetGlb(token).Glb);
        Assert.Equal(2, actual.Animations.Count);
        Assert.Single(actual.Skins);
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Single(expectedPose.Instances); Assert.Single(actualPose.Instances);
        for (var clip = 0; clip < expected.Animations.Count; clip++)
        {
            var referenceClip = expected.Animations[clip];
            var actualIndex = Enumerable.Range(0, actual.Animations.Count).Single(index => actual.Animations[index].Name == referenceClip.Name);
            var restoredClip = actual.Animations[actualIndex];
            Assert.Equal(referenceClip.DurationSeconds, restoredClip.DurationSeconds);
            var expectedTrack = Assert.Single(referenceClip.MatrixTracks);
            var actualTrack = Assert.Single(restoredClip.MatrixTracks);
            Assert.Equal(expectedTrack.Interpolation, actualTrack.Interpolation);
            Assert.Equal(expectedTrack.Times, actualTrack.Times);
            Assert.Equal(expectedTrack.Matrices, actualTrack.Matrices);
            Assert.Equal(referenceClip.TransformTracks.Count, restoredClip.TransformTracks.Count);
            Assert.Null(actual.Nodes[actualTrack.NodeIndex].LocalTrs);
            float[] times = [0, .25f, .5f, 1, 1.5f, 2, .25f];
            foreach (var time in times)
            {
                expectedEvaluator.EvaluateClip(expectedPose, clip, time, token);
                actualEvaluator.EvaluateClip(actualPose, actualIndex, time, token);
                AssertPositions(expectedPose.GetWorldPositions(0).ToArray(), actualPose.GetWorldPositions(0).ToArray());
            }
        }
    }

    /// <summary>Known metadata is never silently ignored when its source revision or semantic code is unsupported.</summary>
    /// <param name="kind">The legacy metadata requiring an explicit capability response.</param>
    [Theory]
    [InlineData("billboard")]
    [InlineData("blend")]
    [InlineData("revision")]
    public void UnsupportedLegacySemanticsRetainExplicitFallback(string kind)
    {
        var bytes = Export(kind == "revision" ? NativeLegacyGlbFixture.MatrixAnimation() : NativeLegacyGlbFixture.Effects());
        bytes = Rewrite(bytes, root =>
        {
            if (kind == "revision") root["extras"]!["aweMatrixAnimations"]!["version"] = 99;
            else if (kind == "billboard") FindExtra(root, "nodes", "billboard")["billboard"] = "screen-aligned-unknown";
            else FindExtra(root, "materials", "blend")["blend"] = "multiply-unknown";
        });
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "unsupported", null, TestContext.Current.CancellationToken);
        Assert.Null(prepared.SharedScene);
        Assert.False(string.IsNullOrWhiteSpace(prepared.NativeUnsupportedReason));
        Assert.Same(bytes, prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>Malformed metadata remains a source failure rather than an apparently successful but simplified scene.</summary>
    /// <param name="kind">The malformed scalar, frame tuple or matrix-accessor reference.</param>
    [Theory]
    [InlineData("sky")]
    [InlineData("flipbook")]
    [InlineData("matrix")]
    public void MalformedLegacyMetadataFailsPreparation(string kind)
    {
        var bytes = Export(kind == "matrix" ? NativeLegacyGlbFixture.MatrixAnimation() : NativeLegacyGlbFixture.Effects());
        bytes = Rewrite(bytes, root =>
        {
            if (kind == "matrix") root["extras"]!["aweMatrixAnimations"]!["clips"]![0]!["tracks"]![0]!["output"] = int.MaxValue;
            else if (kind == "sky") FindExtra(root, "nodes", "sky")["sky"] = "true";
            else FindExtra(root, "nodes", "flipbook")["flipbook"] = "7:0:2:not-a-period";
        });
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "malformed", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation before metadata adaptation propagates without changing the original GLB payload.</summary>
    [Fact]
    public async Task CancellationDoesNotBecomeCapabilityFallbackOrMutateBytes()
    {
        var bytes = Export(NativeLegacyGlbFixture.Effects());
        var snapshot = (byte[])bytes.Clone();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var failure = Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewPreparation.FromGlb(bytes, "canceled", null, canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(snapshot, bytes);
    }

    /// <summary>Compares visibility and corrected geometry against direct native adaptation at forward, wrapped and backward times.</summary>
    private static void ComparePresentationSamples(ModelDocument expected, ModelDocument actual, int[] nodes)
    {
        var token = TestContext.Current.CancellationToken;
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        var expectedPresentation = new ScenePresentationWorkspace(expected, expected.DefaultSceneIndex, token);
        var actualPresentation = new ScenePresentationWorkspace(actual, actual.DefaultSceneIndex, token);
        var camera = NativeModelPreviewAdmission.Frame(NativeModelPreviewAdmission.Measure(expected, token), 1).CreateFrame(1, 1);
        double[] samples = [0, .25, .5, .75, 1.25, 1.75, .25];
        foreach (var absolute in samples)
        {
            expectedEvaluator.EvaluateClip(expectedPose, 0, (float)(absolute % 1), absolute, token);
            actualEvaluator.EvaluateClip(actualPose, 0, (float)(absolute % 1), absolute, token);
            expectedPresentation.Update(expectedPose, camera, token);
            actualPresentation.Update(actualPose, camera, token);
            for (var index = 0; index < expectedPose.Instances.Count; index++)
            {
                var expectedNode = expectedPose.Instances[index].NodeIndex;
                var actualNode = nodes[expectedNode];
                var actualInstance = Enumerable.Range(0, actualPose.Instances.Count)
                    .Single(candidate => actualPose.Instances[candidate].NodeIndex == actualNode);
                Assert.Equal(expectedPresentation.IsVisible(expectedNode), actualPresentation.IsVisible(actualNode));
                Assert.Equal(expectedPresentation.IsSky(expectedNode), actualPresentation.IsSky(actualNode));
                Assert.Equal(expectedPresentation.IsBillboard(expectedNode), actualPresentation.IsBillboard(actualNode));
                var referenceCorrection = expectedPresentation.GetWorldCorrection(expectedNode);
                var actualCorrection = actualPresentation.GetWorldCorrection(actualNode);
                AssertPositions(expectedPose.GetWorldPositions(index).ToArray().Select(point => Vector3.Transform(point, referenceCorrection)).ToArray(),
                    actualPose.GetWorldPositions(actualInstance).ToArray().Select(point => Vector3.Transform(point, actualCorrection)).ToArray());
            }
        }
    }

    /// <summary>Matches authored placement geometry and effect membership without using repeated display names as identities.</summary>
    private static int[] MatchPlacements(ModelDocument expected, ModelDocument actual) => expected.Nodes.Select(reference =>
        Enumerable.Range(0, actual.Nodes.Count).Single(index =>
        {
            var candidate = actual.Nodes[index];
            return candidate.MeshIndex.HasValue &&
                Vector3.Distance(reference.LocalTransform.Translation, candidate.LocalTransform.Translation) < .0001f &&
                (reference.Presentation?.IsSky ?? false) == (candidate.Presentation?.IsSky ?? false) &&
                (reference.Presentation?.Billboard ?? SceneBillboardMode.None) == (candidate.Presentation?.Billboard ?? SceneBillboardMode.None) &&
                reference.Presentation?.Flipbook?.FrameIndex == candidate.Presentation?.Flipbook?.FrameIndex;
        })).ToArray();

    /// <summary>Resolves a material through its exact node placement, mesh and primitive indices.</summary>
    private static SceneMaterial MaterialAt(ModelDocument scene, int node) =>
        scene.Materials[scene.Meshes[scene.Nodes[node].MeshIndex!.Value].Primitives[0].MaterialIndex!.Value];

    /// <summary>Checks equivalent triangle geometry without assuming the writer retains vertex-buffer order.</summary>
    private static void AssertPositions(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var remaining = actual.ToList();
        foreach (var point in expected)
        {
            var index = remaining.FindIndex(candidate => Vector3.Distance(point, candidate) < .0002f);
            Assert.True(index >= 0, $"Expected posed vertex {point} was not retained.");
            remaining.RemoveAt(index);
        }
    }

    /// <summary>Uses the existing source adapter as the behavior reference rather than reconstructing expected scene metadata.</summary>
    private static ModelDocument Adapt(LegacyModelDocument document)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return Assert.IsType<ModelDocument>(scene);
    }

    /// <summary>Exports real geometry and removes optional shared presentation and matrix metadata to retain coverage of older AWE files.</summary>
    /// <param name="document">The game model passed through the current production exporter.</param>
    /// <returns>A legacy-only presentation fixture with unchanged binary geometry and matrix accessors.</returns>
    private static byte[] Export(LegacyModelDocument document)
    {
        var result = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(result.GlbBytes);
        Assert.True(result.Triangles > 0);
        return Rewrite(result.GlbBytes, static root =>
        {
            if (root["extras"] is JsonObject extras)
            {
                extras.Remove("multitoolSceneSource");
                extras.Remove("multitoolPresentationAnimations");
                extras.Remove("multitoolMatrixAnimations");
                extras.Remove("multitoolNodeMatrices");
            }
            if (root["nodes"] is JsonArray nodes)
            {
                foreach (var node in nodes) (node?["extras"] as JsonObject)?.Remove("multitoolNodePresentation");
            }
            if (root["materials"] is JsonArray materials)
            {
                foreach (var material in materials) (material?["extras"] as JsonObject)?.Remove("multitoolMaterialPresentation");
            }
        });
    }

    /// <summary>Finds one emitted metadata object by its known field, not an assumed serialized node index.</summary>
    private static JsonNode FindExtra(JsonObject root, string collection, string key) =>
        root[collection]!.AsArray().Select(static item => item!["extras"]).First(extras => extras?[key] is not null)!;

    /// <summary>Changes only JSON metadata while retaining every real binary accessor and its original offsets.</summary>
    private static byte[] Rewrite(byte[] source, Action<JsonObject> mutate)
    {
        var oldLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)));
        var root = JsonNode.Parse(source.AsSpan(20, oldLength))!.AsObject();
        mutate(root);
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var paddedLength = checked((json.Length + 3) & ~3);
        var result = new byte[checked(source.Length - oldLength + paddedLength)];
        source.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)paddedLength);
        result.AsSpan(20, paddedLength).Fill(32);
        json.CopyTo(result, 20);
        source.AsSpan(20 + oldLength).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }
}

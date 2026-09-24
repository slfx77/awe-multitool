// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks independent direct-scene file and compatibility caches against complete encoded skin and matrix data.</summary>
public sealed class SharedGltfDirectPreparedExportTests
{
    /// <summary>Either request order keeps full file data independent of deliberately incompatible browser bytes and triangle counts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileAndBrowserCachesRemainIndependentInEitherOrder(bool fileFirst)
    {
        var token = TestContext.Current.CancellationToken;
        var scene = Scene();
        byte[] sentinel = [11, 22, 33];
        var browserCalls = 0;
        var prepared = ModelPreviewPreparation.FromScene(scene, 9, supplied =>
        {
            Assert.Equal(token, supplied);
            browserCalls++;
            return (sentinel, 37);
        }, token);
        Assert.Null(prepared.Document);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Equal(9, prepared.Frames);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(0, browserCalls);
        byte[] file;
        if (fileFirst)
        {
            var output = prepared.GetExportGlb(token);
            file = Assert.IsType<byte[]>(output.Glb);
            Assert.Equal(1, output.Triangles);
            Assert.Equal(0, browserCalls);
            Assert.Equal(1, prepared.Triangles);
            Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        }
        else
        {
            Assert.Same(sentinel, prepared.GetGlb(token).Glb);
            var output = prepared.GetExportGlb(token);
            file = Assert.IsType<byte[]>(output.Glb);
            Assert.Equal(1, output.Triangles);
        }
        Assert.Equal(1, browserCalls);
        Assert.NotSame(sentinel, file);
        Assert.Same(file, prepared.GetExportGlb(token).Glb);
        Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        Assert.Equal(37, prepared.Triangles);
        Assert.Equal(37, prepared.GetGlb(token).Triangles);
        Assert.Equal(1, prepared.GetExportGlb(token).Triangles);
        Assert.Equal(1, browserCalls);
        Assert.Same(scene, prepared.SharedScene);
        AssertCompleteFile(scene, file);
    }

    /// <summary>A browser-producer failure leaves full native export available and permits a later independent browser retry.</summary>
    [Fact]
    public void BrowserFailureDoesNotPoisonFullFileOrRetry()
    {
        var token = TestContext.Current.CancellationToken;
        var scene = Scene();
        var expected = new InvalidDataException("Synthetic compatibility failure.");
        byte[] sentinel = [44, 55];
        var browserCalls = 0;
        var prepared = ModelPreviewPreparation.FromScene(scene, 1, _ =>
        {
            if (++browserCalls == 1) throw expected;
            return (sentinel, 17);
        }, token);
        Assert.Same(expected, Assert.Throws<InvalidDataException>(() => prepared.GetGlb(token)));
        Assert.Equal(1, browserCalls);
        Assert.Equal(1, prepared.Triangles);
        var file = Assert.IsType<byte[]>(prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, browserCalls);
        AssertCompleteFile(scene, file);
        Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        Assert.Equal(2, browserCalls);
        Assert.Same(file, prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, prepared.GetExportGlb(token).Triangles);
        Assert.Equal(17, prepared.Triangles);
        Assert.Same(scene, prepared.SharedScene);
    }

    /// <summary>Output returned after browser cancellation is discarded while full file output and an uncanceled retry remain independent.</summary>
    [Fact]
    public void CanceledBrowserCanRetryWithoutReplacingFullFile()
    {
        var token = TestContext.Current.CancellationToken;
        var scene = Scene();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        byte[] discarded = [66];
        byte[] sentinel = [77, 88];
        var browserCalls = 0;
        var prepared = ModelPreviewPreparation.FromScene(scene, 1, supplied =>
        {
            if (++browserCalls == 1)
            {
                Assert.Equal(cancellation.Token, supplied);
                cancellation.Cancel();
                return (discarded, 91);
            }
            Assert.Equal(token, supplied);
            return (sentinel, 23);
        }, token);
        var failure = Assert.Throws<OperationCanceledException>(() => prepared.GetGlb(cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(1, browserCalls);
        var file = Assert.IsType<byte[]>(prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, browserCalls);
        AssertCompleteFile(scene, file);
        Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        Assert.Same(sentinel, prepared.GetGlb(token).Glb);
        Assert.Equal(2, browserCalls);
        Assert.Equal(23, prepared.Triangles);
        Assert.Same(file, prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, prepared.GetExportGlb(token).Triangles);
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => prepared.GetGlb(cancellation.Token));
        Assert.Equal(2, browserCalls);
        Assert.Same(scene, prepared.SharedScene);
    }

    /// <summary>Inspects actual GLB accessors, reopens through the production import route and samples exact matrix-driven skin deformation.</summary>
    private static void AssertCompleteFile(ModelDocument source, byte[] bytes)
    {
        var token = TestContext.Current.CancellationToken;
        var graph = ModelRoot.ParseGLB(bytes);
        var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.Equal(new Vector4(0, 1, 2, 3), encoded.GetVertexAccessor("JOINTS_0").AsVector4Array()[0]);
        Assert.Equal(new Vector4(4, 0, 0, 0), encoded.GetVertexAccessor("JOINTS_1").AsVector4Array()[0]);
        Assert.Equal(new Vector4(.2f, .2f, .2f, .2f), encoded.GetVertexAccessor("WEIGHTS_0").AsVector4Array()[0]);
        Assert.Equal(new Vector4(.2f, 0, 0, 0), encoded.GetVertexAccessor("WEIGHTS_1").AsVector4Array()[0]);
        Assert.Equal(source.Meshes[0].Primitives[0].Vertices.Select(vertex => vertex.Normal),
            encoded.GetVertexAccessor("NORMAL").AsVector3Array());
        var rawNode = Assert.Single(graph.Extras!["multitoolNodeMatrices"]!["nodes"]!.AsArray())!;
        Assert.Equal(6, rawNode["node"]!.GetValue<int>());
        Assert.Equal(Matrix4x4.Identity, graph.LogicalNodes[6].LocalMatrix);
        var canonical = Assert.Single(graph.Extras["multitoolMatrixAnimations"]!["clips"]!.AsArray())!;
        var alias = Assert.Single(graph.Extras["aweMatrixAnimations"]!["clips"]!.AsArray())!;
        var canonicalTrack = Assert.Single(canonical["tracks"]!.AsArray())!;
        var aliasTrack = Assert.Single(alias["tracks"]!.AsArray())!;
        Assert.Equal(6, canonicalTrack["node"]!.GetValue<int>());
        Assert.Equal(canonicalTrack["input"]!.GetValue<int>(), aliasTrack["input"]!.GetValue<int>());
        Assert.Equal(canonicalTrack["output"]!.GetValue<int>(), aliasTrack["output"]!.GetValue<int>());
        Assert.Equal("LINEAR_EXTRAPOLATED_END", canonicalTrack["interpolation"]!.GetValue<string>());
        Assert.Equal("LINEAR", aliasTrack["interpolation"]!.GetValue<string>());
        var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
        Assert.Null(reopened.NativeUnsupportedReason);
        var actual = Assert.IsType<ModelDocument>(reopened.SharedScene);
        Assert.Equal(source.Nodes[6].LocalTransform, actual.Nodes[6].LocalTransform);
        Assert.Equal(source.Skins[0].InverseBindMatrices, actual.Skins[0].InverseBindMatrices);
        var actualTrack = Assert.Single(Assert.Single(actual.Animations).MatrixTracks);
        var sourceTrack = source.Animations[0].MatrixTracks[0];
        Assert.Equal(sourceTrack.Times, actualTrack.Times);
        Assert.Equal(sourceTrack.Matrices, actualTrack.Matrices);
        Assert.Equal(SceneMatrixInterpolation.LinearExtrapolatedEnd, actualTrack.Interpolation);
        var restoredInfluences = actual.Meshes[0].Primitives[0].SkinInfluences!;
        Assert.True(restoredInfluences.InfluencesPerVertex >= 5);
        Assert.Equal(4, restoredInfluences.JointIndices[4]);
        Assert.Equal(.2f, restoredInfluences.Weights[4]);
        var evaluator = new ScenePoseEvaluator(actual, token);
        var pose = evaluator.CreateWorkspace(0, token);
        evaluator.EvaluateRest(pose, token);
        Assert.InRange(Vector3.Distance(new(1, .9f, 0), pose.GetWorldPositions(0).Span[0]), 0, .000002f);
        float[] times = [0, .5f, 1, .5f, 0];
        foreach (var time in times)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            Assert.InRange(Vector3.Distance(new(1, .9f + time, 0), pose.GetWorldPositions(0).Span[0]), 0, .000002f);
        }
    }

    /// <summary>Creates complete five-slot bindings and an exact sheared joint whose final influence visibly changes every sampled pose.</summary>
    private static ModelDocument Scene()
    {
        var rest = Matrix4x4.Identity;
        rest.M12 = .5f;
        rest.M42 = 4;
        var end = rest;
        end.M12 = 1.5f;
        end.M42 = 8;
        SceneNode[] nodes =
        [
            new("root", Matrix4x4.Identity, [1, 2, 3, 4, 5, 6]),
            new("mesh", Matrix4x4.Identity, meshIndex: 0, skinIndex: 0),
            new("joint0", Matrix4x4.Identity), new("joint1", Matrix4x4.Identity),
            new("joint2", Matrix4x4.Identity), new("joint3", Matrix4x4.Identity), new("raw joint4", rest)
        ];
        var primitive = new ScenePrimitive("triangle",
            [new(Vector3.UnitX, Vector3.UnitX, Vector4.One, Vector2.Zero),
                new(Vector3.UnitY, Vector3.UnitY, Vector4.One, Vector2.UnitX),
                new(Vector3.UnitZ, Vector3.UnitZ, Vector4.One, Vector2.UnitY)], [0, 1, 2], 0,
            skinInfluences: new SceneSkinInfluences(5, [0, 1, 2, 3, 4, 0, 1, 2, 3, 4, 0, 1, 2, 3, 4],
                Enumerable.Repeat(.2f, 15)));
        return new ModelDocument("Granny1", "direct rig", [new("scene", [0])], nodes,
            [new("mesh", [primitive])], [new("unlit", Vector4.One)],
            animations: [new SceneAnimation("matrix", [], matrixTracks:
                [new SceneMatrixTrack(6, [0, 1], [rest, end], SceneMatrixInterpolation.LinearExtrapolatedEnd)], durationSeconds: 1)],
            sourceIdentity: "synthetic/direct-rig/occurrence-4",
            skins: [new SceneSkin("skin", [2, 3, 4, 5, 6], Enumerable.Repeat(Matrix4x4.Identity, 5), 0)]);
    }
}

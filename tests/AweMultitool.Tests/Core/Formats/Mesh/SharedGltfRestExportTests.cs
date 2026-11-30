using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks exact native file rest matrices separately from the retained browser and strict interchange paths.</summary>
public sealed class SharedGltfRestExportTests
{
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];
    private static readonly int[] ChildOne = [1];

    /// <summary>The registered generated-file operation preserves a raw parent's matrix and its translated child's geometry.</summary>
    /// <param name="singular">Whether the raw rest transform additionally collapses the X axis.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparedRigidFileRetainsRawParentAndChildTransforms(bool singular)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(singular);
        var nodes = source.Nodes.ToArray();
        var transforms = nodes.Select(static node => node.Transform).ToArray();
        var vertices = source.Meshes[0].Primitives[0].Vertices.ToArray();
        var prepared = new ModelPreviewPreparation(source, 1);
        var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "raw-rest"), token);
        Assert.Equal(1, saved.Triangles);
        var bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
        Assert.Equal(prepared.GetExportGlb(token).Glb, bytes);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var entry = Assert.Single(graph.Extras!["multitoolNodeMatrices"]!["nodes"]!.AsArray())!;
        Assert.Equal(0, entry["node"]!.GetValue<int>());
        Assert.Equal(Matrix4x4.Identity, graph.LogicalNodes[0].LocalMatrix);
        Assert.Equal(source.Nodes[1].Transform, graph.LogicalNodes[1].LocalMatrix);
        var scene = Reopen(source, bytes);
        Assert.Equal(transforms, scene.Nodes.Select(static node => node.LocalTransform));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        Assert.Single(pose.Instances);
        var expected = vertices.Select(vertex =>
        {
            var local = vertex.Position + new Vector3(2, 3, 0);
            return new Vector3(singular ? 5 : local.X + 5, local.Y + .5f * local.X + 7, local.Z);
        }).ToArray();
        AssertPositions(expected, pose.GetWorldPositions(0).ToArray());
        Assert.Same(source, prepared.Document);
        Assert.Equal(nodes, source.Nodes);
        Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
        Assert.Equal(ChildOne, source.Nodes[0].ChildNodeIndices);
        Assert.Equal(vertices, source.Meshes[0].Primitives[0].Vertices);
        Assert.Single(Directory.GetFiles(output.Root));
    }

    /// <summary>Raw rest metadata and matrix animation both deform the final full influence after actual file reopening.</summary>
    /// <param name="singular">Whether the final joint's rest and animated matrices have a collapsed axis.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullInfluenceMatrixFileRetainsRawRestAndPlayback(bool singular)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(
            singular ? ModelSourceKind.Granny2 : ModelSourceKind.Granny1, 10, matrixAnimation: true);
        var rest = RawMatrix(singular);
        rest.Translation = new Vector3(0, 8, 0);
        var end = rest;
        end.M12 = 1.5f;
        end.M42 = 12;
        source.Nodes[10] = new ModelNode { Name = "raw final joint", Transform = rest };
        var clip = source.SkeletalAnimations[0];
        var track = new ModelMatrixTrack(10, [0, 1], [rest, end], ModelKeyframeInterpolation.Linear);
        clip.MatrixTracks[0] = track;
        var primitive = source.Meshes[0].Primitives[0];
        var influences = primitive.VertexSkin![0].AllInfluences!.ToArray();
        var binds = source.Skins[0].InverseBindMatrices.ToArray();
        var prepared = new ModelPreviewPreparation(source, 1);
        var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "raw-skin"), token);
        var bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
        var graph = ModelRoot.ParseGLB(bytes);
        var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.Equal(new Vector4(8, 9, 0, 0), encoded.GetVertexAccessor("JOINTS_2").AsVector4Array()[0]);
        Assert.Equal(new Vector4(.25f, .25f, 0, 0), encoded.GetVertexAccessor("WEIGHTS_2").AsVector4Array()[0]);
        Assert.NotNull(graph.Extras?["multitoolNodeMatrices"]);
        Assert.NotNull(graph.Extras?["multitoolMatrixAnimations"]);
        Assert.NotNull(graph.Extras?["aweMatrixAnimations"]);
        var scene = Reopen(source, bytes);
        Assert.Equal(rest, scene.Nodes[10].LocalTransform);
        var restored = Assert.Single(Assert.Single(scene.Animations).MatrixTracks);
        Assert.Equal(track.Times, restored.Times);
        Assert.Equal(track.Matrices, restored.Matrices);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        evaluator.EvaluateRest(pose, token);
        AssertPositions(SkinPoints(primitive, singular, 0), pose.GetWorldPositions(0).ToArray());
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            AssertPositions(SkinPoints(primitive, singular, time), pose.GetWorldPositions(0).ToArray());
        }
        AssertLegacyRejection(() => prepared.GetGlb(token), singular);
        Assert.Throws<NotSupportedException>(() => GltfModelExporter.Save(source, output.Root, "raw-skin", token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.OutputPath!, token));
        Assert.Same(source, prepared.Document);
        Assert.Equal(rest, source.Nodes[10].Transform);
        Assert.Same(track, clip.MatrixTracks[0]);
        Assert.Equal(rest, track.Matrices[0]);
        Assert.Equal(end, track.Matrices[1]);
        Assert.Equal(binds, source.Skins[0].InverseBindMatrices);
        Assert.All(primitive.VertexSkin!, binding => Assert.Equal(influences, binding.AllInfluences));
    }

    /// <summary>A raw matrix alone selects an independently cached file result even when the browser writer fails.</summary>
    [Fact]
    public void RawRestFileCacheSurvivesBrowserFailureAndObservesCancellation()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(singular: false);
        var canceled = new CancellationToken(canceled: true);
        var browserCalls = 0;
        var fileCalls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: document =>
        {
            browserCalls++;
            return GltfModelExporter.BuildGlbBytes(document);
        }, exportForFile: (document, currentToken) =>
        {
            Assert.Same(source, document);
            fileCalls++;
            return GltfModelExporter.BuildExportGlbBytes(document, currentToken);
        });
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(canceled));
        Assert.Equal(0, fileCalls);
        var file = prepared.GetExportGlb(token);
        Assert.NotNull(file.Glb);
        Assert.Equal(1, file.Triangles);
        AssertLegacyRejection(() => prepared.GetGlb(token), singular: false);
        Assert.Same(file.Glb, prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, browserCalls);
        Assert.Equal(1, fileCalls);
        Assert.Same(source, prepared.Document);
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(canceled));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.BuildExportGlbBytes(source, canceled));
        Assert.Equal(1, fileCalls);
    }

    /// <summary>The retained rigid writer neither bakes nor approximates an emitted nonportable world matrix.</summary>
    /// <param name="singular">Whether construction fails for singularity rather than encoding failing for shear.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyBrowserAndStrictDiskRejectEmittedNonportableRest(bool singular)
    {
        using var output = new ModelExportTestDirectory();
        var source = Rigid(singular);
        Assert.False(Matrix4x4Factory.IsValid(source.Nodes[0].Transform, Matrix4x4Factory.MatrixCheck.LocalTransform));
        AssertLegacyRejection(() => GltfModelExporter.BuildGlbBytes(source), singular);
        AssertLegacyRejection(() => GltfModelExporter.Save(source, output.Root, "unsupported",
            TestContext.Current.CancellationToken), singular);
        if (Directory.Exists(output.Root)) Assert.Empty(Directory.GetFiles(output.Root));
    }

    /// <summary>Shared export retains valid composed rigid placement when two individually invalid local shears cancel.</summary>
    [Fact]
    public void RigidCancelingShearsUseSharedExport()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = CancelingShears();
        Assert.All(source.Nodes, node => Assert.False(Matrix4x4Factory.IsValid(node.Transform,
            Matrix4x4Factory.MatrixCheck.LocalTransform)));
        var browser = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, browser.Triangles);
        var saved = GltfModelExporter.Save(source, output.Root, "canceling", token);
        Assert.Equal(1, saved.Triangles);
        var disk = File.ReadAllBytes(saved.OutputPath!);
        foreach (var bytes in new[] { browser.GlbBytes!, disk })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
            Assert.NotNull(graph.Extras?["aweRigidExportProjection"]);
            Assert.Equal(Matrix4x4.Identity, Assert.Single(graph.DefaultScene.VisualChildren).LocalMatrix);
            var scene = Reopen(source, bytes);
            var evaluator = new ScenePoseEvaluator(scene, token);
            var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
            evaluator.EvaluateRest(pose, token);
            AssertPositions(source.Meshes[0].Primitives[0].Vertices.Select(static vertex => vertex.Position).ToArray(),
                pose.GetWorldPositions(0).ToArray());
        }
    }

    /// <summary>Reuses the existing skin fixture's triangle and material for a two-node rigid hierarchy.</summary>
    /// <param name="singular">Whether the raw parent additionally collapses the X axis.</param>
    /// <returns>An owned model with no bindings or animations that could independently select the file writer.</returns>
    private static LegacyModelDocument Rigid(bool singular)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, matrixAnimation: false);
        source.Skins.Clear();
        source.SkeletalAnimations.Clear();
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = original.MaterialIndex,
            Vertices = original.Vertices,
            Indices = original.Indices
        };
        source.Nodes.Clear();
        source.Nodes.Add(new ModelNode { Name = "raw parent", Transform = RawMatrix(singular), ChildNodeIndices = { 1 } });
        source.Nodes.Add(new ModelNode { Name = "translated mesh", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(2, 3, 0) });
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Creates a finite affine shear with visible translation and optional singularity.</summary>
    /// <param name="singular">Whether to collapse the X axis in addition to applying shear.</param>
    /// <returns>A matrix that cannot be emitted as an ordinary local glTF transform.</returns>
    private static Matrix4x4 RawMatrix(bool singular)
    {
        var matrix = Matrix4x4.CreateTranslation(5, 7, 0);
        matrix.M11 = singular ? 0 : 1;
        matrix.M12 = .5f;
        return matrix;
    }

    /// <summary>Builds the existing successful rigid fallback case without introducing a different geometry fixture.</summary>
    /// <returns>Two nonportable local matrices whose emitted mesh world transform is identity.</returns>
    private static LegacyModelDocument CancelingShears()
    {
        var source = Rigid(singular: false);
        Assert.True(Matrix4x4.Invert(source.Nodes[0].Transform, out var inverse));
        source.Nodes[1] = new ModelNode { Name = "canceling mesh", MeshIndex = 0, Transform = inverse };
        return source;
    }

    /// <summary>Calculates the final joint's quarter-weight contribution independently of either scene adapter or evaluator.</summary>
    /// <param name="primitive">The existing full-influence triangle.</param>
    /// <param name="singular">Whether the final joint collapses X.</param>
    /// <param name="time">The interpolated matrix-key sample in seconds.</param>
    /// <returns>Expected world points with the authored inverse bind's two-unit Y subtraction.</returns>
    private static Vector3[] SkinPoints(ModelPrimitive primitive, bool singular, float time) =>
        primitive.Vertices.Select(vertex => new Vector3(vertex.Position.X * (singular ? .75f : 1),
            vertex.Position.Y + .25f * ((.5f + time) * vertex.Position.X + 6 + 4 * time), vertex.Position.Z)).ToArray();

    /// <summary>Reopens the exact generated bytes through the production native import route.</summary>
    /// <param name="source">The source labels and identity accompanying the file.</param>
    /// <param name="bytes">The actual encoded or committed output.</param>
    /// <returns>The restored scene, requiring native admission to succeed.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Characterizes the pinned writer's distinct matrix-construction and final-schema failure boundaries.</summary>
    /// <param name="action">The retained browser or strict disk operation.</param>
    /// <param name="singular">Whether the matrix cannot satisfy the constructor's invertibility requirement.</param>
    private static void AssertLegacyRejection(Action action, bool singular)
    {
        if (singular) Assert.Throws<ArgumentException>(action);
        else Assert.Throws<SharpGLTF.Validation.DataException>(action);
    }

    /// <summary>Matches all independently calculated points while permitting valid legacy vertex reordering.</summary>
    /// <param name="expected">The complete expected triangle positions.</param>
    /// <param name="actual">The reopened native world's triangle positions.</param>
    private static void AssertPositions(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var remaining = actual.ToList();
        foreach (var point in expected)
        {
            var match = remaining.FindIndex(candidate => Vector3.Distance(point, candidate) < .0001f);
            Assert.True(match >= 0, $"Export lost rest or animated point {point}.");
            remaining.RemoveAt(match);
        }
    }
}

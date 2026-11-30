using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks production OMT and Granny export routing, deformation and retained compatibility behavior.</summary>
public sealed class SharedGltfExportTests
{
    private static readonly float[] PoseTimes = [0, .5f, 1];

    /// <summary>The shared writer preserves nested instances and their world geometry instead of flattening source identities.</summary>
    /// <param name="kind">The explicit game reader family.</param>
    [Theory]
    [InlineData(ModelSourceKind.Omt)]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void OrdinarySourcesUseSharedWriterAndPreserveInstances(ModelSourceKind kind)
    {
        var document = Rigid(kind);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.Equal(2, triangles);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Equal(3, graph.LogicalNodes.Count);
        Assert.Equal(2, graph.LogicalNodes[0].VisualChildren.Count());
        Assert.Same(graph.LogicalNodes[1].Mesh, graph.LogicalNodes[2].Mesh);
        Assert.Equal(graph.LogicalNodes[1].Name, graph.LogicalNodes[2].Name);
        AssertPoses(document, bytes!, animated: false);
    }

    /// <summary>Ordinary Granny joint palettes, inverse binds and interpolated translation survive production export and native reopening.</summary>
    /// <param name="kind">The Granny producer whose output is admitted.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void GrannySkinAndAnimationUseSharedWriter(ModelSourceKind kind)
    {
        var document = Skinned(kind);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.Equal(1, triangles);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Single(graph.LogicalSkins);
        Assert.Single(graph.LogicalAnimations);
        AssertPoses(document, bytes!, animated: true);
    }

    /// <summary>Disk export uses the same shared graph, retains geometry and honors cancellation before creating a destination.</summary>
    [Fact]
    public void DiskExportUsesSharedGraphAndCanceledSaveCreatesNoDirectory()
    {
        using var output = new ModelExportTestDirectory();
        var document = Rigid(ModelSourceKind.Omt);
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(document, output.Root, "canceled",
            new CancellationToken(canceled: true)));
        Assert.False(Directory.Exists(output.Root));
        var (path, triangles) = GltfModelExporter.Save(document, output.Root, "scene",
            TestContext.Current.CancellationToken);
        Assert.Equal(2, triangles);
        var bytes = File.ReadAllBytes(Assert.IsType<string>(path));
        Assert.NotNull(ModelRoot.ParseGLB(bytes).Extras?["multitoolSceneSource"]);
        AssertPoses(document, bytes, animated: false);
    }

    /// <summary>Unreachable mesh data preserves the established no-output result without creating a destination.</summary>
    [Fact]
    public void NoReachableGeometryReturnsNoOutput()
    {
        using var output = new ModelExportTestDirectory();
        var document = Rigid(ModelSourceKind.Omt);
        document.Nodes.Clear();
        document.Scenes.Clear();
        var encoded = GltfModelExporter.BuildGlbBytes(document);
        Assert.Null(encoded.GlbBytes);
        Assert.Equal(0, encoded.Triangles);
        var saved = GltfModelExporter.Save(document, output.Root, "empty", TestContext.Current.CancellationToken);
        Assert.Null(saved.OutputPath);
        Assert.Equal(0, saved.Triangles);
        Assert.False(Directory.Exists(output.Root));
    }

    /// <summary>Distinct source scenes still appear together in the retained browser's single default scene.</summary>
    [Fact]
    public void MultipleScenesKeepTheirLegacyUnion()
    {
        var document = Rigid(ModelSourceKind.Omt);
        document.Nodes[0].ChildNodeIndices.Remove(2);
        var second = new ModelScene { Name = "second" };
        second.RootNodeIndices.Add(2);
        document.Scenes.Add(second);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.Equal(2, triangles);
        Assert.Single(graph.LogicalScenes);
        Assert.Equal(2, graph.LogicalNodes.Count(static node => node.Mesh is not null));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
    }

    /// <summary>Recoverable stale indices continue to skip the damaged triangle while exporting valid placements.</summary>
    [Fact]
    public void InvalidTriangleKeepsLegacyRecoveryTolerance()
    {
        var document = Rigid(ModelSourceKind.Omt);
        var original = document.Meshes[0].Primitives[0];
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = [0, 1, 2, 0, 1, 99]
        };
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.Equal(2, triangles);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.NotNull(graph.Extras?["aweGeometryRecovery"]);
        Assert.Equal(3, graph.LogicalMeshes[0].Primitives[0].IndexAccessor.Count);
    }

    /// <summary>Coincident source keys retain the legacy curve builder's last-key behavior.</summary>
    [Fact]
    public void RepeatedAnimationKeysKeepLegacyCurveBehavior()
    {
        var document = Skinned(ModelSourceKind.Granny1);
        var clip = document.SkeletalAnimations[0];
        clip.Tracks.Clear();
        clip.Tracks.Add(new ModelBoneTrack(1, [0, 0, 1],
            [Vector3.UnitY, new Vector3(0, 2, 0), new Vector3(0, 3, 0)], null, null));
        var (bytes, _) = GltfModelExporter.BuildGlbBytes(document);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var joint = Assert.Single(graph.LogicalNodes, static node => node.Name == "joint");
        var sample = graph.LogicalAnimations[0].FindTranslationChannel(joint).GetTranslationSampler();
        Assert.Equal(new Vector3(0, 2, 0), sample.CreateCurveSampler().GetPoint(0));
    }

    /// <summary>The retained browser still receives its supported four-slot projection while native data retains five influences.</summary>
    [Fact]
    public void ExtraInfluencesRetainLegacyBrowserProjection()
    {
        var document = Skinned(ModelSourceKind.Granny1);
        for (var joint = 3; joint < 6; joint++)
        {
            document.Nodes.Add(new ModelNode { Name = "joint-" + joint });
            document.Nodes[0].ChildNodeIndices.Add(joint);
        }
        document.Skins[0] = new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0, 1, 3, 4, 5],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0),
                Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity],
            SkeletonRootNodeIndex = 0
        };
        var original = document.Meshes[0].Primitives[0];
        var binding = original.VertexSkin![0] with
        {
            AllInfluences = [new(0, .2f), new(1, .2f), new(2, .2f), new(3, .2f), new(4, .2f)]
        };
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = original.Indices,
            VertexSkin = [binding, binding, binding]
        };
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(document, out var native, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal(5, native!.Meshes[0].Primitives[0].SkinInfluences!.InfluencesPerVertex);
        var (bytes, _) = GltfModelExporter.BuildGlbBytes(document);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(bytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var primitive = graph.LogicalMeshes[0].Primitives[0];
        Assert.Null(primitive.GetVertexAccessor("JOINTS_1"));
        var joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array();
        var weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
        for (var vertex = 0; vertex < joints.Count; vertex++)
        {
            // The legacy library orders slots by weight; each weight must stay bound to its palette index.
            var contributions = new Dictionary<int, float>
            {
                [(int)joints[vertex].X] = weights[vertex].X,
                [(int)joints[vertex].Y] = weights[vertex].Y
            };
            Assert.Equal(.25f, contributions[0]);
            Assert.Equal(.75f, contributions[1]);
            Assert.Equal(0, weights[vertex].Z);
            Assert.Equal(0, weights[vertex].W);
        }
    }

    /// <summary>Committed GLBs retain complete bindings and native motion from the final influence, including matrix channels.</summary>
    /// <param name="kind">The Granny producer whose document uses the shared disk writer.</param>
    /// <param name="influenceCount">Five exercises a second set; ten also exercises the third set and zero padding.</param>
    /// <param name="matrixAnimation">Whether the final joint uses the explicit disk matrix sidecar.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1, 5, false)]
    [InlineData(ModelSourceKind.Granny2, 5, false)]
    [InlineData(ModelSourceKind.Granny1, 10, false)]
    [InlineData(ModelSourceKind.Granny2, 10, false)]
    [InlineData(ModelSourceKind.Granny1, 10, true)]
    [InlineData(ModelSourceKind.Granny2, 10, true)]
    public void DiskExportRetainsAllInfluencesAndNativeDeformation(
        ModelSourceKind kind, int influenceCount, bool matrixAnimation)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var document = FullInfluenceSkin(kind, influenceCount, matrixAnimation);
        var source = document.Meshes[0].Primitives[0];
        var sourceVertices = source.Vertices.ToArray();
        var sourceIndices = source.Indices.ToArray();
        var sourceBindings = source.VertexSkin!.ToArray();
        var sourceInfluences = sourceBindings[0].AllInfluences!.ToArray();
        var sourcePalette = document.Skins[0].JointNodeIndices.ToArray();
        var sourceBinds = document.Skins[0].InverseBindMatrices.ToArray();
        var sourceTransforms = document.Nodes.Select(static node => node.Transform).ToArray();

        var saved = GltfModelExporter.Save(document, output.Root, "complete-skin", token);
        Assert.Equal(1, saved.Triangles);
        var bytes = File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var skin = Assert.Single(graph.LogicalSkins);
        Assert.Equal(sourcePalette, skin.Joints.Select(static joint => joint.LogicalIndex));
        Assert.Equal(sourceBinds, skin.InverseBindMatrices);
        var primitive = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        var sets = (influenceCount + 3) / 4;
        for (var set = 0; set < sets; set++)
        {
            var joints = primitive.GetVertexAccessor("JOINTS_" + set);
            var weights = primitive.GetVertexAccessor("WEIGHTS_" + set);
            Assert.Equal(EncodingType.UNSIGNED_SHORT, joints.Encoding);
            Assert.Equal(EncodingType.FLOAT, weights.Encoding);
            var jointRows = joints.AsVector4Array();
            var weightRows = weights.AsVector4Array();
            Assert.Equal(sourceVertices.Length, jointRows.Count);
            Assert.Equal(sourceVertices.Length, weightRows.Count);
            for (var vertex = 0; vertex < sourceVertices.Length; vertex++)
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    var influence = set * 4 + slot;
                    Assert.Equal(influence < influenceCount ? sourceInfluences[influence].JointIndex : 0,
                        jointRows[vertex][slot]);
                    Assert.Equal(influence < influenceCount ? sourceInfluences[influence].Weight : 0,
                        weightRows[vertex][slot]);
                }
            }
        }
        Assert.Null(primitive.GetVertexAccessor("JOINTS_" + sets));
        Assert.Null(primitive.GetVertexAccessor("WEIGHTS_" + sets));
        if (matrixAnimation)
        {
            Assert.NotNull(graph.Extras?["multitoolMatrixAnimations"]);
            Assert.NotNull(graph.Extras?["aweMatrixAnimations"]);
        }

        var prepared = ModelPreviewPreparation.FromGlb(bytes, document.Name, document.SourceIdentity, token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var reopened = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(sets * 4, reopened.Meshes[0].Primitives[0].SkinInfluences!.InfluencesPerVertex);
        Assert.Equal(matrixAnimation ? 1 : 0, Assert.Single(reopened.Animations).MatrixTracks.Count);
        var evaluator = new ScenePoseEvaluator(reopened, token);
        var pose = evaluator.CreateWorkspace(reopened.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        foreach (var time in PoseTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            // Only the final joint moves: its authored bind subtracts two from the translation 8 + 4t.
            var expectedShift = new Vector3(0, sourceInfluences[^1].Weight * (6 + 4 * time), 0);
            var positions = pose.GetWorldPositions(0).Span;
            for (var vertex = 0; vertex < sourceVertices.Length; vertex++)
                Assert.True(Vector3.Distance(sourceVertices[vertex].Position + expectedShift, positions[vertex]) < .0001f);
        }
        evaluator.EvaluateRest(pose, token);
        Assert.Equal(sourceVertices[0].Position + new Vector3(0, sourceInfluences[^1].Weight * 6, 0),
            pose.GetWorldPositions(0).Span[0]);

        Assert.Same(source, document.Meshes[0].Primitives[0]);
        Assert.Equal(sourceVertices, source.Vertices);
        Assert.Equal(sourceIndices, source.Indices);
        Assert.Equal(sourceBindings, source.VertexSkin);
        Assert.All(source.VertexSkin!, binding => Assert.Equal(sourceInfluences, binding.AllInfluences));
        Assert.Equal(sourcePalette, document.Skins[0].JointNodeIndices);
        Assert.Equal(sourceBinds, document.Skins[0].InverseBindMatrices);
        Assert.Equal(sourceTransforms, document.Nodes.Select(static node => node.Transform));
    }

    /// <summary>Compares actual exported positions against source-normalized poses at each retained occurrence and sample time.</summary>
    /// <param name="document">The source model whose data must remain intact.</param>
    /// <param name="bytes">The actual viewer or disk-export bytes.</param>
    /// <param name="animated">Whether the source contains a standard skeletal clip.</param>
    private static void AssertPoses(LegacyModelDocument document, byte[] bytes, bool animated)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(document, out var expected, out var reason, token), reason);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, document.Name, document.SourceIdentity, token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var expectedEvaluator = new ScenePoseEvaluator(expected!, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(0, token);
        var actualPose = actualEvaluator.CreateWorkspace(0, token);
        Assert.Equal(expectedPose.Instances.Count, actualPose.Instances.Count);
        foreach (var time in PoseTimes)
        {
            if (animated)
            {
                expectedEvaluator.EvaluateClip(expectedPose, 0, time, token);
                actualEvaluator.EvaluateClip(actualPose, 0, time, token);
            }
            else
            {
                expectedEvaluator.EvaluateRest(expectedPose, token);
                actualEvaluator.EvaluateRest(actualPose, token);
            }
            for (var instance = 0; instance < expectedPose.Instances.Count; instance++)
            {
                var positions = expectedPose.GetWorldPositions(instance).Span;
                var output = actualPose.GetWorldPositions(instance).Span;
                Assert.Equal(positions.Length, output.Length);
                for (var vertex = 0; vertex < positions.Length; vertex++)
                    Assert.True(Vector3.Distance(positions[vertex], output[vertex]) < .0001f);
            }
        }
    }

    /// <summary>Creates one indexed triangle reused by two identically named nodes under a translated parent.</summary>
    /// <param name="kind">The explicit reader family.</param>
    /// <returns>An owned single-scene model with stable source provenance.</returns>
    private static LegacyModelDocument Rigid(ModelSourceKind kind)
    {
        var document = new LegacyModelDocument { Name = "instances", SourceKind = kind, SourceIdentity = "fixture:instances" };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "root", Transform = Matrix4x4.CreateTranslation(10, 0, 0) });
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(0, 2, 0) });
        document.Nodes[0].ChildNodeIndices.AddRange([1, 2]);
        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        document.Scenes.Add(scene);
        return document;
    }

    /// <summary>Creates two joints, a two-influence mesh and a standard translation clip with authored inverse binds.</summary>
    /// <param name="kind">The explicit Granny producer.</param>
    /// <returns>An owned skeletal model for production export.</returns>
    private static LegacyModelDocument Skinned(ModelSourceKind kind)
    {
        var document = Rigid(kind);
        document.Nodes.Clear();
        document.Nodes.Add(new ModelNode { Name = "root", LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) });
        document.Nodes.Add(new ModelNode
        {
            Name = "joint",
            Transform = Matrix4x4.CreateTranslation(0, 1, 0),
            LocalTrs = new ModelTrs(Vector3.UnitY, Quaternion.Identity, Vector3.One)
        });
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        document.Nodes[0].ChildNodeIndices.AddRange([1, 2]);
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0, 1],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)],
            SkeletonRootNodeIndex = 0
        });
        var original = document.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(new Vector4(0, 1, 0, 0), new Vector4(.25f, .75f, 0, 0));
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = original.Indices,
            VertexSkin = [binding, binding, binding]
        };
        var clip = new ModelSkeletalAnimation { Name = "move", Duration = 1 };
        clip.Tracks.Add(new ModelBoneTrack(1, [0, 1], [Vector3.UnitY, new Vector3(0, 3, 0)], null, null));
        document.SkeletalAnimations.Add(clip);
        return document;
    }

    /// <summary>Extends the ordinary fixture with complete bindings whose final joint supplies all observable movement.</summary>
    /// <param name="kind">The explicit Granny source family.</param>
    /// <param name="influenceCount">Five or ten positive normalized influences.</param>
    /// <param name="matrixAnimation">Whether the final joint retains a raw-matrix channel instead of standard translation.</param>
    /// <returns>A single skinned triangle with a deliberately distinct legacy four-slot projection.</returns>
    internal static LegacyModelDocument FullInfluenceSkin(ModelSourceKind kind, int influenceCount, bool matrixAnimation)
    {
        var document = Skinned(kind);
        var lastNode = influenceCount;
        for (var joint = 3; joint <= lastNode; joint++)
        {
            var translation = joint == lastNode ? new Vector3(0, 8, 0) : Vector3.Zero;
            document.Nodes.Add(new ModelNode
            {
                Name = "joint-" + joint,
                Transform = Matrix4x4.CreateTranslation(translation),
                LocalTrs = matrixAnimation ? null : new ModelTrs(translation, Quaternion.Identity, Vector3.One)
            });
            document.Nodes[0].ChildNodeIndices.Add(joint);
        }
        var inverseBinds = Enumerable.Repeat(Matrix4x4.Identity, influenceCount).ToArray();
        inverseBinds[1] = Matrix4x4.CreateTranslation(0, -1, 0);
        inverseBinds[^1] = Matrix4x4.CreateTranslation(0, -2, 0);
        document.Skins[0] = new ModelSkin
        {
            Name = "skin",
            JointNodeIndices =
            Enumerable.Range(0, influenceCount + 1).Where(static index => index != 2).ToArray(),
            InverseBindMatrices = inverseBinds,
            SkeletonRootNodeIndex = 0
        };
        float[] weights = influenceCount == 5
            ? [.125f, .125f, .125f, .125f, .5f]
            : [.0625f, .0625f, .0625f, .0625f, .0625f, .0625f, .0625f, .0625f, .25f, .25f];
        var original = document.Meshes[0].Primitives[0];
        var binding = original.VertexSkin![0] with
        {
            AllInfluences = weights.Select(static (weight, index) => new ModelVertexInfluence(index, weight)).ToArray()
        };
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = original.Indices,
            VertexSkin = [binding, binding, binding]
        };
        var clip = document.SkeletalAnimations[0];
        clip.Tracks.Clear();
        if (matrixAnimation)
            clip.MatrixTracks.Add(new ModelMatrixTrack(lastNode, [0, 1],
                [Matrix4x4.CreateTranslation(0, 8, 0), Matrix4x4.CreateTranslation(0, 12, 0)], ModelKeyframeInterpolation.Linear));
        else
            clip.Tracks.Add(new ModelBoneTrack(lastNode, [0, 1],
                [new Vector3(0, 8, 0), new Vector3(0, 12, 0)], null, null));
        return document;
    }
}

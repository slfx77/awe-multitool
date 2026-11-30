using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the shared rigid export projection independently of the unchanged native source hierarchy.</summary>
public sealed class SharedGltfRigidProjectionTests
{
    private static readonly int[] MeshNodes = [1, 2];
    private static readonly int[] ExplicitOrder = [3, 1, 2];
    private static readonly int[] ImplicitOrder = [2, 1];
    private static readonly int[] RecoveredOrder = [2, 0, 1];
    private static readonly float[] SampleTimes = [0, .5f, 1, .25f, 0];

    /// <summary>Canceling local shears produce shared browser and disk files without changing instanced morphs or the native cache.</summary>
    /// <param name="kind">The explicit producer admitted to the shared export path.</param>
    [Theory]
    [InlineData(ModelSourceKind.Ase)]
    [InlineData(ModelSourceKind.Omt)]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void SharedProjectionRetainsInstancesMorphsAndIndependentNativeCache(ModelSourceKind kind)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(kind);
        var unchanged = Snapshot(source);
        var prepared = new ModelPreviewPreparation(source, 1);
        var native = prepared.GetExportGlb(token);
        var browser = prepared.GetGlb(token);
        var saved = GltfModelExporter.Save(source, output.Root, "rigid", token);
        Assert.Equal(2, browser.Triangles);
        Assert.Equal(2, saved.Triangles);
        Assert.NotSame(native.Glb, browser.Glb);
        foreach (var bytes in new[] { browser.Glb!, File.ReadAllBytes(saved.OutputPath!) })
        {
            var graph = AssertProjection(source, bytes, MeshNodes);
            Assert.Same(graph.LogicalNodes[1].Mesh, graph.LogicalNodes[2].Mesh);
            Assert.Equal(source.Materials[0].BaseColor, graph.LogicalMaterials[0].FindChannel("BaseColor")!.Value.Color);
            var scene = Reopen(source, bytes);
            AssertMorphPositions(scene, node => new Vector3(node == 1 ? 10 : -4, node == 1 ? 0 : 3, 0));
        }
        var nativeGraph = ModelRoot.ParseGLB(native.Glb!);
        Assert.Null(nativeGraph.Extras?["aweRigidExportProjection"]);
        Assert.NotNull(nativeGraph.Extras?["multitoolNodeMatrices"]);
        var nativeScene = Reopen(source, native.Glb!);
        Assert.Equal(source.Nodes.Select(static node => node.Transform), nativeScene.Nodes.Select(static node => node.LocalTransform));
        Assert.Equal(MeshNodes, nativeScene.Nodes[0].Children);
        AssertMorphPositions(nativeScene, node => new Vector3(node == 1 ? 10 : -4, node == 1 ? 0 : 3, 0));
        Assert.Same(native.Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(source, prepared.Document);
        unchanged();
    }

    /// <summary>Explicit scene traversal keeps first-visit order and inherited sky while unreachable malformed references stay inert.</summary>
    [Fact]
    public void ExplicitSceneUnionPreservesPresentationAndIgnoresUnvisitedNodes()
    {
        var source = Rigid(ModelSourceKind.Omt);
        var parent = source.Nodes[0];
        source.Nodes[0] = new ModelNode
        {
            Name = parent.Name,
            Transform = parent.Transform,
            Sky = true,
            ChildNodeIndices = { 1, 2 }
        };
        var sprite = source.Nodes[2];
        source.Nodes[2] = new ModelNode
        {
            Name = sprite.Name,
            MeshIndex = 0,
            Transform = sprite.Transform,
            Billboard = ModelBillboard.Spherical,
            Flipbook = new ModelFlipbook(7, 0, 1, 1000)
        };
        source.Nodes.Add(new ModelNode
        {
            Name = "ordinary world",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(20, 0, 0)
        });
        source.Nodes.Add(new ModelNode
        {
            Name = "unused malformed attachment",
            MeshIndex = 99,
            Transform = parent.Transform,
            ChildNodeIndices = { -1, 123 }
        });
        source.Scenes.Clear();
        AddScene(source, "first", 3, 0);
        AddScene(source, "repeated child", 1);
        var unchanged = Snapshot(source);

        var encoded = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(3, encoded.Triangles);
        var graph = AssertProjection(source, encoded.GlbBytes!, ExplicitOrder);
        Assert.Equal(Matrix4x4.Identity, graph.LogicalNodes[4].LocalMatrix);
        Assert.Null(graph.LogicalNodes[4].Mesh);
        Assert.Empty(graph.LogicalNodes[4].VisualChildren);
        var scene = Reopen(source, encoded.GlbBytes!);
        var presentation = new ScenePresentationWorkspace(scene, scene.DefaultSceneIndex,
            TestContext.Current.CancellationToken);
        Assert.True(presentation.IsSky(1));
        Assert.True(presentation.IsSky(2));
        Assert.False(presentation.IsSky(3));
        Assert.Equal(SceneBillboardMode.CameraPlane, scene.Nodes[2].Presentation!.Billboard);
        Assert.Equal("7", scene.Nodes[2].Presentation!.Flipbook!.GroupIdentity);
        Assert.Equal(0, scene.Nodes[2].Presentation!.Flipbook!.FrameIndex);
        Assert.Equal(1d, scene.Nodes[2].Presentation!.Flipbook!.PeriodSeconds);
        AssertMorphPositions(scene, node => node switch
        {
            1 => new Vector3(10, 0, 0),
            2 => new Vector3(-4, 3, 0),
            _ => new Vector3(20, 0, 0)
        });
        unchanged();
    }

    /// <summary>Implicit roots are visited in source order, with a parent's depth-first child preceding later root placements.</summary>
    [Fact]
    public void ImplicitTraversalKeepsHistoricalFirstVisitOrder()
    {
        var source = Rigid(ModelSourceKind.Granny1);
        var child = source.Nodes[1];
        source.Nodes[0] = new ModelNode
        {
            Name = "parent",
            Transform = source.Nodes[0].Transform,
            ChildNodeIndices = { 2 }
        };
        source.Nodes[1] = new ModelNode
        {
            Name = "later root",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(40, 0, 0)
        };
        source.Nodes[2] = child;
        source.Scenes.Clear();
        var unchanged = Snapshot(source);

        var encoded = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(2, encoded.Triangles);
        AssertProjection(source, encoded.GlbBytes!, ImplicitOrder);
        AssertMorphPositions(Reopen(source, encoded.GlbBytes!), node => new Vector3(node == 2 ? 10 : 40, 0, 0));
        unchanged();
    }

    /// <summary>Triangle recovery and missing morph defaults precede flattening without changing retained vertex identity.</summary>
    [Fact]
    public void ProjectionComposesWithAttributeDefaultsAndGeometryRecovery()
    {
        var source = Rigid(ModelSourceKind.Omt);
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = 0,
            Vertices = primitive.Vertices,
            Indices = [2, 0, 1, 0, 99, 2],
            MorphTargets = [new[] { new Vector3(0, 0, 4) }]
        };
        var unchanged = Snapshot(source);
        var encoded = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(2, encoded.Triangles);
        var graph = AssertProjection(source, encoded.GlbBytes!, MeshNodes);
        Assert.NotNull(graph.Extras?["aweAttributeDefaults"]);
        var recovered = Assert.Single(Assert.Single(graph.Extras!["aweGeometryRecovery"]!["meshes"]!.AsArray())!["primitives"]!.AsArray())!;
        Assert.Equal(RecoveredOrder, recovered["sourceVertices"]!.AsArray().Select(static value => value!.GetValue<int>()));
        var scene = Reopen(source, encoded.GlbBytes!);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, TestContext.Current.CancellationToken);
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, TestContext.Current.CancellationToken);
            for (var instance = 0; instance < pose.Instances.Count; instance++)
            {
                var shift = pose.Instances[instance].NodeIndex == 1 ? new Vector3(10, 0, 0) : new Vector3(-4, 3, 0);
                var actual = pose.GetWorldPositions(instance).Span;
                for (var vertex = 0; vertex < RecoveredOrder.Length; vertex++)
                {
                    var original = RecoveredOrder[vertex];
                    AssertPoint(primitive.Vertices[original].Position + shift +
                        (original == 0 ? new Vector3(0, 0, 4 * time) : Vector3.Zero), actual[vertex]);
                }
            }
        }
        unchanged();
    }

    /// <summary>Cancellation and unsupported skin, animation or emitted shear reject preparation without editing the source.</summary>
    [Fact]
    public void CanceledAndIneligibleProjectionDoesNotMutateSource()
    {
        var source = Rigid(ModelSourceKind.Omt);
        var unchanged = Snapshot(source);
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweRigidExportProjection.TryPrepare(source, out _, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        unchanged();
        var token = TestContext.Current.CancellationToken;
        source.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "not rigid", Duration = 1 });
        Assert.False(AweRigidExportProjection.TryPrepare(source, out _, token));
        source.SkeletalAnimations.Clear();
        source.Skins.Add(new ModelSkin { Name = "not rigid", JointNodeIndices = [0], InverseBindMatrices = [Matrix4x4.Identity] });
        Assert.False(AweRigidExportProjection.TryPrepare(source, out _, token));
        source.Skins.Clear();
        unchanged();
        source.Nodes[1] = new ModelNode { Name = "uncanceled shear", MeshIndex = 0 };
        var unsupported = Snapshot(source);
        Assert.False(AweRigidExportProjection.TryPrepare(source, out _, token));
        unsupported();
    }

    /// <summary>Creates two instances under a sheared parent, with inverse local shears and complete per-vertex morph deltas.</summary>
    private static LegacyModelDocument Rigid(ModelSourceKind kind)
    {
        var source = new LegacyModelDocument
        {
            Name = "rigid projection",
            SourceKind = kind,
            SourceIdentity = "fixture:rigid-projection",
            ExtrasJson = "{\"fixture\":\"rigid\"}",
            Animation = new ModelMorphAnimation("idle", [0, 1])
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", BaseColor = new Vector4(.2f, .4f, .6f, 1) });
        var mesh = new ModelMesh { Name = "morph triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Vertices = [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY)],
            Indices = [0, 1, 2],
            MorphTargets = [new[] { Vector3.UnitZ, new Vector3(0, 0, 2), new Vector3(0, 0, 3) }]
        });
        source.Meshes.Add(mesh);
        var shear = Matrix4x4.Identity;
        shear.M12 = .5f;
        Assert.True(Matrix4x4.Invert(shear, out var inverse));
        source.Nodes.Add(new ModelNode { Name = "sheared parent", Transform = shear, ChildNodeIndices = { 1, 2 } });
        source.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(10, 0, 0) * inverse
        });
        source.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(-4, 3, 0) * inverse
        });
        AddScene(source, "authored scene", 0);
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Creates a finite triangle vertex with a resolved normal and neutral color.</summary>
    private static ModelVertex Vertex(Vector3 position) => new(position, Vector3.UnitZ, Vector4.One, Vector2.Zero);

    /// <summary>Adds explicit roots in their authored traversal order.</summary>
    private static void AddScene(LegacyModelDocument source, string name, params int[] roots)
    {
        var scene = new ModelScene { Name = name };
        scene.RootNodeIndices.AddRange(roots);
        source.Scenes.Add(scene);
    }

    /// <summary>Checks shared encoding, stable node indices, flattened roots and provenance against the untouched source graph.</summary>
    private static ModelRoot AssertProjection(LegacyModelDocument source, byte[] bytes, int[] expectedRoots)
    {
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Equal("rigid", graph.Extras!["fixture"]!.GetValue<string>());
        var metadata = graph.Extras!["aweRigidExportProjection"]!;
        Assert.Equal(1, metadata["version"]!.GetValue<int>());
        Assert.Equal("composed-rigid-world", metadata["policy"]!.GetValue<string>());
        Assert.Equal(expectedRoots, Assert.Single(graph.LogicalScenes).VisualChildren.Select(static node => node.LogicalIndex));
        Assert.Equal(source.Nodes.Count, graph.LogicalNodes.Count);
        Assert.Equal(source.Nodes.Count, metadata["nodes"]!.AsArray().Count);
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            var node = metadata["nodes"]![index]!;
            Assert.Equal(index, node["sourceNode"]!.GetValue<int>());
            Assert.Equal(MatrixValues(source.Nodes[index].Transform), node["sourceTransform"]!.AsArray().Select(static value => value!.GetValue<float>()));
            Assert.Equal(source.Nodes[index].ChildNodeIndices, node["sourceChildren"]!.AsArray().Select(static value => value!.GetValue<int>()));
            Assert.Equal(expectedRoots.Contains(index), node["exported"]!.GetValue<bool>());
            Assert.Empty(graph.LogicalNodes[index].VisualChildren);
            if (!expectedRoots.Contains(index))
            {
                Assert.Null(graph.LogicalNodes[index].Mesh);
                Assert.Equal(Matrix4x4.Identity, graph.LogicalNodes[index].LocalMatrix);
            }
        }
        Assert.Equal(source.Scenes.Count, metadata["sourceScenes"]!.AsArray().Count);
        for (var index = 0; index < source.Scenes.Count; index++)
        {
            Assert.Equal(source.Scenes[index].Name, metadata["sourceScenes"]![index]!["name"]!.GetValue<string>());
            Assert.Equal(source.Scenes[index].RootNodeIndices,
                metadata["sourceScenes"]![index]!["roots"]!.AsArray().Select(static value => value!.GetValue<int>()));
        }
        return graph;
    }

    /// <summary>Reopens exact output through the production importer and requires usable native scene admission.</summary>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(reopened.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(reopened.SharedScene);
    }

    /// <summary>Checks every instance and morph sample against simple expected triangle arithmetic, including a rewind.</summary>
    private static void AssertMorphPositions(ModelDocument scene, Func<int, Vector3> shift)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        var clip = Assert.Single(scene.Animations.Select(static (animation, index) => (animation, index)),
            static item => item.animation.Name == "idle").index;
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, clip, time, token);
            for (var instance = 0; instance < pose.Instances.Count; instance++)
            {
                var offset = shift(pose.Instances[instance].NodeIndex);
                var actual = pose.GetWorldPositions(instance).Span;
                Assert.Equal(3, actual.Length);
                AssertPoint(offset + new Vector3(0, 0, time), actual[0]);
                AssertPoint(offset + new Vector3(1, 0, 2 * time), actual[1]);
                AssertPoint(offset + new Vector3(0, 1, 3 * time), actual[2]);
            }
        }
    }

    /// <summary>Captures source graph and mesh values so preparation cannot silently flatten or repair the retained native document.</summary>
    private static Action Snapshot(LegacyModelDocument source)
    {
        var nodes = source.Nodes.ToArray();
        var transforms = nodes.Select(static node => node.Transform).ToArray();
        var children = nodes.Select(static node => node.ChildNodeIndices.ToArray()).ToArray();
        var scenes = source.Scenes.ToArray();
        var roots = scenes.Select(static scene => scene.RootNodeIndices.ToArray()).ToArray();
        var primitive = source.Meshes[0].Primitives[0];
        var vertices = primitive.Vertices.ToArray();
        var indices = primitive.Indices.ToArray();
        var morphs = primitive.MorphTargets.Select(static values => values.ToArray()).ToArray();
        var animation = source.Animation;
        var extras = source.ExtrasJson;
        return () =>
        {
            Assert.Equal(nodes, source.Nodes);
            Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
            for (var index = 0; index < nodes.Length; index++) Assert.Equal(children[index], source.Nodes[index].ChildNodeIndices);
            Assert.Equal(scenes, source.Scenes);
            for (var index = 0; index < scenes.Length; index++) Assert.Equal(roots[index], source.Scenes[index].RootNodeIndices);
            Assert.Same(primitive, source.Meshes[0].Primitives[0]);
            Assert.Equal(vertices, primitive.Vertices);
            Assert.Equal(indices, primitive.Indices);
            for (var target = 0; target < morphs.Length; target++) Assert.Equal(morphs[target], primitive.MorphTargets[target]);
            Assert.Same(animation, source.Animation);
            Assert.Equal(extras, source.ExtrasJson);
        };
    }

    /// <summary>Lists matrix values in the source metadata's documented row-major order.</summary>
    private static float[] MatrixValues(Matrix4x4 value) =>
        [value.M11, value.M12, value.M13, value.M14, value.M21, value.M22, value.M23, value.M24,
            value.M31, value.M32, value.M33, value.M34, value.M41, value.M42, value.M43, value.M44];

    /// <summary>Allows only floating-point composition error in independently expected world geometry.</summary>
    private static void AssertPoint(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < .0001f, $"Expected {expected}, received {actual}.");
}

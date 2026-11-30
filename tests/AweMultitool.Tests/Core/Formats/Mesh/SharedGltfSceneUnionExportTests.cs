using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the export-only ordered union against explicit placement, presentation and complete-skin expectations.</summary>
public sealed class SharedGltfSceneUnionExportTests
{
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];
    private static readonly int[] NodeZero = [0];
    private static readonly int[] NodeOne = [1];
    private static readonly int[] NodeTwo = [2];
    private static readonly int[] RepeatedZero = [0, 0];
    private static readonly int[] RepeatedOne = [1, 1];
    private static readonly int[] ZeroThenTwo = [0, 2];
    private static readonly int[] OneThenTwoThenZero = [1, 2, 0];
    private static readonly int[] TwoThenZero = [2, 0];

    /// <summary>A node first encountered as a root keeps its own transform and does not inherit a later parent's sky.</summary>
    /// <param name="parentFirst">Whether the parent's subtree is traversed before the child's separate scene root.</param>
    /// <param name="sky">Whether the parent carries inherited sky presentation.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ChildRootsKeepFirstTraversalTransformAndSky(bool parentFirst, bool sky)
    {
        var source = Rigid(Node("parent", new Vector3(10, 0, 0), sky: sky, children: NodeOne),
            Node("child", new Vector3(0, 2, 0), mesh: 0), Node("world", new Vector3(-10, 0, 0), mesh: 0));
        AddScene(source, parentFirst ? 0 : 1, 2);
        AddScene(source, parentFirst ? 1 : 0);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(2, triangles);
        var graph = AssertUnion(source, bytes!);
        Assert.Equal(parentFirst ? ZeroThenTwo : OneThenTwoThenZero,
            graph.LogicalScenes[0].VisualChildren.Select(static node => node.LogicalIndex));
        Assert.Equal(parentFirst ? graph.LogicalNodes[0] : null, graph.LogicalNodes[1].VisualParent);
        var reopened = Reopen(source, bytes!);
        AssertRestPoint(reopened, 1, new Vector3(parentFirst ? 10 : 0, 2, 0));
        var presentation = new ScenePresentationWorkspace(reopened, reopened.DefaultSceneIndex,
            TestContext.Current.CancellationToken);
        Assert.Equal(parentFirst && sky, presentation.IsSky(1));
        Assert.False(presentation.IsSky(2));
        Assert.Equal(NodeOne, source.Nodes[0].ChildNodeIndices);
        Assert.Equal(new[] { parentFirst ? 0 : 1, 2 }, source.Scenes[0].RootNodeIndices);
        Assert.Equal(new[] { parentFirst ? 1 : 0 }, source.Scenes[1].RootNodeIndices);
    }

    /// <summary>Repeated roots and child references identify one occurrence and cannot inflate the triangle count.</summary>
    [Fact]
    public void DuplicateRootsAndChildrenAreVisitedOnce()
    {
        var source = Rigid(Node("parent", Vector3.Zero, children: RepeatedOne), Node("mesh", Vector3.UnitY, mesh: 0));
        AddScene(source, 0, 0);
        AddScene(source, 0, 1, 1);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, triangles);
        var graph = AssertUnion(source, bytes!);
        Assert.Equal(0, Assert.Single(graph.LogicalScenes[0].VisualChildren).LogicalIndex);
        Assert.Equal(1, Assert.Single(graph.LogicalNodes[0].VisualChildren).LogicalIndex);
        var changed = Assert.Single(graph.LogicalScenes[0].Extras!["aweSceneUnion"]!["sourceChildren"]!.AsArray());
        Assert.Equal(0, changed!["node"]!.GetValue<int>());
        Assert.Equal(RepeatedOne, changed["children"]!.AsArray().Select(static child => child!.GetValue<int>()));
        AssertRestPoint(Reopen(source, bytes!), 1, Vector3.UnitY);
        Assert.Equal(RepeatedOne, source.Nodes[0].ChildNodeIndices);
        Assert.Equal(RepeatedZero, source.Scenes[0].RootNodeIndices);
    }

    /// <summary>The first depth-first path owns a shared child's parent rather than its source array order.</summary>
    /// <param name="firstParent">The scene root visited first, with the larger index deliberately tested first too.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CompetingParentsKeepFirstDepthFirstPath(int firstParent)
    {
        var source = Rigid(Node("first", new Vector3(10, 0, 0), children: NodeTwo),
            Node("second", new Vector3(100, 0, 0), children: NodeTwo), Node("mesh", new Vector3(0, 3, 0), mesh: 0));
        AddScene(source, firstParent);
        AddScene(source, 1 - firstParent);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, triangles);
        var graph = AssertUnion(source, bytes!);
        Assert.Same(graph.LogicalNodes[firstParent], graph.LogicalNodes[2].VisualParent);
        Assert.Empty(graph.LogicalNodes[1 - firstParent].VisualChildren);
        AssertRestPoint(Reopen(source, bytes!), 2, new Vector3(firstParent == 0 ? 10 : 100, 3, 0));
        Assert.All(source.Nodes.Take(2), node => Assert.Equal(NodeTwo, node.ChildNodeIndices));
    }

    /// <summary>Separate placements share geometry in the exported union while direct native adaptation retains authored scenes.</summary>
    [Fact]
    public void DistinctPlacementsRemainDistinctAndNativeSourceScenesRemainIntact()
    {
        var source = Rigid(Node("parent", new Vector3(10, 0, 0), children: NodeOne),
            Node("same", new Vector3(0, 2, 0), mesh: 0), Node("same", new Vector3(0, 20, 0), mesh: 0));
        AddScene(source, 0);
        AddScene(source, 2);
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var native, out var reason, token), reason);
        Assert.Equal(2, native.Scenes.Count);
        Assert.Equal(NodeZero, native.Scenes[0].RootNodeIndices);
        Assert.Equal(NodeTwo, native.Scenes[1].RootNodeIndices);
        AssertRestPoint(native, 1, new Vector3(10, 2, 0), sceneIndex: 0);
        AssertRestPoint(native, 2, new Vector3(0, 20, 0), sceneIndex: 1);
        var prepared = new ModelPreviewPreparation(source, 1);
        var exported = prepared.GetExportGlb(token);
        Assert.Equal(2, exported.Triangles);
        var graph = AssertUnion(source, exported.Glb!);
        Assert.Same(graph.LogicalNodes[1].Mesh, graph.LogicalNodes[2].Mesh);
        var reopened = Reopen(source, exported.Glb!);
        AssertRestPoint(reopened, 1, new Vector3(10, 2, 0));
        AssertRestPoint(reopened, 2, new Vector3(0, 20, 0));
        Assert.Equal(2, new ScenePoseEvaluator(reopened, token).CreateWorkspace(0, token).Instances.Count);
        Assert.Equal(2, source.Scenes.Count);
    }

    /// <summary>An unreachable parent cannot reparent a declared root or introduce its other mesh into the union.</summary>
    [Fact]
    public void UnreachableParentAndMeshStayOutsideTheUnion()
    {
        var source = Rigid(Node("selected", new Vector3(10, 0, 0), mesh: 0),
            Node("unreachable parent", new Vector3(100, 0, 0), children: ZeroThenTwo),
            Node("unreachable mesh", new Vector3(0, 50, 0), mesh: 0));
        AddScene(source, 0);
        AddScene(source);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, triangles);
        var graph = AssertUnion(source, bytes!);
        Assert.Equal(0, Assert.Single(graph.LogicalScenes[0].VisualChildren).LogicalIndex);
        Assert.Null(graph.LogicalNodes[0].VisualParent);
        var reopened = Reopen(source, bytes!);
        var token = TestContext.Current.CancellationToken;
        var pose = new ScenePoseEvaluator(reopened, token).CreateWorkspace(0, token);
        Assert.Equal(0, Assert.Single(pose.Instances).NodeIndex);
        AssertRestPoint(reopened, 0, new Vector3(10, 0, 0));
        Assert.Equal(ZeroThenTwo, source.Nodes[1].ChildNodeIndices);
    }

    /// <summary>Separate mesh and skeleton scenes unite for full-influence file output and raw-matrix native playback.</summary>
    /// <param name="gui">Whether the registered GUI operation consumes the independent full-fidelity prepared file cache.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrossSceneSkinRetainsTenInfluencesAndMatrixPlayback(bool gui)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 10, matrixAnimation: true);
        source.Nodes[0].ChildNodeIndices.Remove(2);
        source.Scenes.Clear();
        AddScene(source, 2);
        AddScene(source, 0);
        byte[] bytes;
        if (gui)
        {
            var prepared = new ModelPreviewPreparation(source, 1);
            var encoded = prepared.GetExportGlb(token);
            var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "union"), token);
            Assert.Equal(1, saved.Triangles);
            bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
            Assert.Equal(encoded.Glb, bytes);
        }
        else
        {
            var saved = GltfModelExporter.Save(source, output.Root, "union", token);
            Assert.Equal(1, saved.Triangles);
            bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
        }
        var graph = AssertUnion(source, bytes);
        Assert.Equal(TwoThenZero, graph.LogicalScenes[0].VisualChildren.Select(static node => node.LogicalIndex));
        var skin = Assert.Single(graph.LogicalSkins);
        Assert.Equal(source.Skins[0].JointNodeIndices, skin.Joints.Select(static joint => joint.LogicalIndex));
        Assert.Equal(source.Skins[0].InverseBindMatrices, skin.InverseBindMatrices);
        var primitive = graph.LogicalMeshes[0].Primitives[0];
        Assert.Equal(new Vector4(8, 9, 0, 0), primitive.GetVertexAccessor("JOINTS_2").AsVector4Array()[0]);
        Assert.Equal(new Vector4(.25f, .25f, 0, 0), primitive.GetVertexAccessor("WEIGHTS_2").AsVector4Array()[0]);
        Assert.NotNull(graph.Extras?["multitoolMatrixAnimations"]);
        Assert.NotNull(graph.Extras?["aweMatrixAnimations"]);
        var reopened = Reopen(source, bytes);
        var evaluator = new ScenePoseEvaluator(reopened, token);
        var pose = evaluator.CreateWorkspace(0, token);
        Assert.Equal(2, Assert.Single(pose.Instances).NodeIndex);
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var actual = pose.GetWorldPositions(0).ToArray();
            for (var vertex = 0; vertex < actual.Length; vertex++)
                Assert.Equal(source.Meshes[0].Primitives[0].Vertices[vertex].Position + new Vector3(0, 1.5f + time, 0), actual[vertex]);
        }
        Assert.Equal(NodeTwo, source.Scenes[0].RootNodeIndices);
        Assert.Equal(NodeZero, source.Scenes[1].RootNodeIndices);
        Assert.DoesNotContain(2, source.Nodes[0].ChildNodeIndices);
    }

    /// <summary>Canceled union work neither mutates the authored scenes nor creates a disk destination.</summary>
    [Fact]
    public void CanceledUnionPreparationLeavesSourceAndDestinationUntouched()
    {
        using var output = new ModelExportTestDirectory();
        var source = Rigid(Node("first", Vector3.Zero, mesh: 0), Node("second", Vector3.UnitY, mesh: 0));
        AddScene(source, 0);
        AddScene(source, 1);
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(source, out var snapshot, out var reason,
            TestContext.Current.CancellationToken), reason);
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweExportSceneUnion.Prepare(snapshot, false, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled", canceled));
        Assert.False(Directory.Exists(output.Root));
        Assert.Equal(2, snapshot.Scenes.Count);
        Assert.Equal(NodeZero, snapshot.Scenes[0].RootNodeIndices);
        Assert.Equal(NodeOne, snapshot.Scenes[1].RootNodeIndices);
        Assert.Equal(NodeZero, source.Scenes[0].RootNodeIndices);
        Assert.Equal(NodeOne, source.Scenes[1].RootNodeIndices);
    }

    /// <summary>An empty union retains the no-output result even when unused skin and matrix data remain in the source.</summary>
    [Fact]
    public void EmptyUnionCreatesNoOutputWithUnreachableMatrixSkin()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 10, matrixAnimation: true);
        source.Scenes[0].RootNodeIndices.Clear();
        AddScene(source);
        var saved = GltfModelExporter.Save(source, output.Root, "empty", token);
        Assert.Null(saved.OutputPath);
        Assert.Equal(0, saved.Triangles);
        var prepared = new ModelPreviewPreparation(source, 1).GetExportGlb(token);
        Assert.Null(prepared.Glb);
        Assert.Equal(0, prepared.Triangles);
        Assert.False(Directory.Exists(output.Root));
    }

    /// <summary>A visible full-influence skin cannot silently omit a palette joint excluded by every source scene.</summary>
    [Fact]
    public void MissingSkinJointIsExplicitlyRejectedBeforePublication()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, matrixAnimation: false);
        source.Nodes[0].ChildNodeIndices.Remove(5);
        AddScene(source, 2);
        var failure = Assert.Throws<NotSupportedException>(() => GltfModelExporter.Save(source, output.Root, "missing-joint", token));
        Assert.Contains("joint", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<NotSupportedException>(() => new ModelPreviewPreparation(source, 1).GetExportGlb(token));
        Assert.False(Directory.Exists(output.Root));
        Assert.DoesNotContain(5, source.Nodes[0].ChildNodeIndices);
        Assert.Equal(5, source.Skins[0].JointNodeIndices[^1]);
    }

    /// <summary>Requires one default shared scene with source node indices and labels unchanged.</summary>
    /// <param name="source">The original model defining index identity.</param>
    /// <param name="bytes">Actual encoded output.</param>
    /// <returns>The parsed output graph for further topology assertions.</returns>
    private static ModelRoot AssertUnion(LegacyModelDocument source, byte[] bytes)
    {
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Same(Assert.Single(graph.LogicalScenes), graph.DefaultScene);
        Assert.Equal(source.Nodes.Select(static node => node.Name), graph.LogicalNodes.Select(static node => node.Name));
        var metadata = graph.LogicalScenes[0].Extras!["aweSceneUnion"]!;
        Assert.Equal(1, metadata["version"]!.GetValue<int>());
        var originalScenes = metadata["sourceScenes"]!.AsArray();
        Assert.Equal(source.Scenes.Count, originalScenes.Count);
        for (var index = 0; index < originalScenes.Count; index++)
        {
            var original = originalScenes[index]!;
            Assert.Equal(index, original["scene"]!.GetValue<int>());
            Assert.Equal(source.Scenes[index].Name, original["name"]!.GetValue<string>());
            Assert.Equal(source.Scenes[index].RootNodeIndices, original["roots"]!.AsArray().Select(static root => root!.GetValue<int>()));
        }
        foreach (var changed in metadata["sourceChildren"]!.AsArray())
            Assert.Equal(source.Nodes[changed!["node"]!.GetValue<int>()].ChildNodeIndices,
                changed["children"]!.AsArray().Select(static child => child!.GetValue<int>()));
        return graph;
    }

    /// <summary>Imports the actual output through the production native GLB preparation path.</summary>
    /// <param name="source">The source identity used when reopening.</param>
    /// <param name="bytes">Actual encoded output.</param>
    /// <returns>The native shared scene without an unsupported fallback.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Checks a node's first source vertex against an independently specified world position.</summary>
    /// <param name="scene">The source or reopened native scene.</param>
    /// <param name="nodeIndex">Exact placement identity to inspect.</param>
    /// <param name="expected">The expected transformed origin.</param>
    /// <param name="sceneIndex">The selected authored scene or exported union.</param>
    private static void AssertRestPoint(ModelDocument scene, int nodeIndex, Vector3 expected, int sceneIndex = 0)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(sceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        var instance = Enumerable.Range(0, pose.Instances.Count).Single(index => pose.Instances[index].NodeIndex == nodeIndex);
        Assert.Equal(expected, pose.GetWorldPositions(instance).Span[0]);
    }

    /// <summary>Creates one shared triangle and caller-specified indexed nodes without implicit scenes.</summary>
    /// <param name="nodes">The source node order that export must retain.</param>
    /// <returns>A rigid OMT model ready for explicit scene definitions.</returns>
    private static LegacyModelDocument Rigid(params ModelNode[] nodes)
    {
        var source = new LegacyModelDocument { Name = "scene union", SourceKind = ModelSourceKind.Omt, SourceIdentity = "fixture:scene-union" };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
             new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)]
        });
        source.Meshes.Add(mesh);
        source.Nodes.AddRange(nodes);
        return source;
    }

    /// <summary>Creates a node with explicit transform, placement and child order.</summary>
    /// <param name="name">The retained display label.</param>
    /// <param name="translation">Authored local translation.</param>
    /// <param name="mesh">Optional shared triangle placement.</param>
    /// <param name="sky">Whether descendants inherit sky presentation.</param>
    /// <param name="children">Ordered source child references.</param>
    /// <returns>The owned mutable application node.</returns>
    private static ModelNode Node(string name, Vector3 translation, int? mesh = null, bool sky = false, int[]? children = null)
    {
        var node = new ModelNode { Name = name, Transform = Matrix4x4.CreateTranslation(translation), MeshIndex = mesh, Sky = sky };
        if (children is not null) node.ChildNodeIndices.AddRange(children);
        return node;
    }

    /// <summary>Appends one scene while retaining supplied duplicate roots and order for normalization tests.</summary>
    /// <param name="source">The fixture receiving another authored scene.</param>
    /// <param name="roots">Exact ordered root references.</param>
    private static void AddScene(LegacyModelDocument source, params int[] roots)
    {
        var scene = new ModelScene { Name = "scene " + source.Scenes.Count };
        scene.RootNodeIndices.AddRange(roots);
        source.Scenes.Add(scene);
    }
}

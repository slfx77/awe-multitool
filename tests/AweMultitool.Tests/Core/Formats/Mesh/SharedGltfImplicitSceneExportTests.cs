using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks implicit export roots against independent world positions and unchanged native source hierarchies.</summary>
public sealed class SharedGltfImplicitSceneExportTests
{
    private static readonly int[] NodeZero = [0];
    private static readonly int[] NodeOne = [1];
    private static readonly int[] NodeTwo = [2];
    private static readonly int[] ZeroThenOne = [0, 1];
    private static readonly int[] TriangleIndices = [0, 1, 2];
    private static readonly Vector3[] TrianglePositions = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];

    /// <summary>A rigid child encountered before its parent remains an independent exported root, while native adaptation inherits.</summary>
    [Fact]
    public void ChildBeforeParentRemainsIndependentInMemory()
    {
        var source = Rigid(Node("child", new Vector3(0, 2, 0), mesh: 0),
            Node("parent", new Vector3(10, 0, 0), children: NodeZero));
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();
        var native = Native(source);
        Assert.Equal(NodeOne, Assert.Single(native.Scenes).RootNodeIndices);
        AssertVertices(native, 0, new Vector3(10, 2, 0));

        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(source);

        Assert.Equal(1, triangles);
        var graph = AssertGraph(source, Assert.IsType<byte[]>(bytes), "source-node-order", transforms);
        Assert.Equal(ZeroThenOne, graph.DefaultScene.VisualChildren.Select(static node => node.LogicalIndex));
        Assert.Null(graph.LogicalNodes[0].VisualParent);
        Assert.Empty(graph.LogicalNodes[1].VisualChildren);
        AssertVertices(Reopen(source, bytes!), 0, new Vector3(0, 2, 0));
        Assert.Equal(NodeZero, source.Nodes[1].ChildNodeIndices);
        Assert.Equal(NodeZero, native.Nodes[1].Children);
        AssertVertices(Native(source), 0, new Vector3(10, 2, 0));
        AssertSourceUnchanged(source, transforms);
    }

    /// <summary>A parent encountered first keeps its child in the saved hierarchy and contributes its local transform once.</summary>
    [Fact]
    public async Task ParentBeforeChildInheritsItsParentInSavedOutput()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(Node("parent", new Vector3(10, 0, 0), children: NodeOne),
            Node("child", new Vector3(0, 2, 0), mesh: 0));
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();

        var saved = GltfModelExporter.Save(source, output.Root, "implicit-parent-first", token);
        var bytes = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);

        Assert.Equal(1, saved.Triangles);
        var graph = AssertGraph(source, bytes, "source-node-order", transforms);
        Assert.Equal(0, Assert.Single(graph.DefaultScene.VisualChildren).LogicalIndex);
        Assert.Same(graph.LogicalNodes[0], graph.LogicalNodes[1].VisualParent);
        AssertVertices(Reopen(source, bytes), 1, new Vector3(10, 2, 0));
        var native = Native(source);
        Assert.Equal(NodeZero, Assert.Single(native.Scenes).RootNodeIndices);
        AssertVertices(native, 1, new Vector3(10, 2, 0));
        Assert.Equal(NodeOne, source.Nodes[0].ChildNodeIndices);
        AssertSourceUnchanged(source, transforms);
    }

    /// <summary>The registered prepared route visits a later branch depth-first without reclaiming a child already exported as a root.</summary>
    [Fact]
    public async Task PreparedExportKeepsFirstDepthFirstVisitWithinSourceOrderedRoots()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(Node("early child", new Vector3(0, 2, 0), mesh: 0),
            Node("parent", new Vector3(10, 0, 0), children: NodeTwo),
            Node("branch", new Vector3(0, 0, 100), mesh: 0, children: NodeZero));
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();
        var prepared = new ModelPreviewPreparation(source, 1);

        var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "implicit-branch"), token);
        var bytes = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);

        Assert.Equal(2, saved.Triangles);
        Assert.Equal(prepared.GetExportGlb(token).Glb, bytes);
        var graph = AssertGraph(source, bytes, "source-node-order", transforms);
        Assert.Equal(ZeroThenOne, graph.DefaultScene.VisualChildren.Select(static node => node.LogicalIndex));
        Assert.Same(graph.LogicalNodes[1], graph.LogicalNodes[2].VisualParent);
        Assert.Empty(graph.LogicalNodes[2].VisualChildren);
        Assert.Same(graph.LogicalNodes[0].Mesh, graph.LogicalNodes[2].Mesh);
        var reopened = Reopen(source, bytes);
        AssertVertices(reopened, 0, new Vector3(0, 2, 0));
        AssertVertices(reopened, 2, new Vector3(10, 0, 100));
        var native = Native(source);
        Assert.Equal(NodeOne, Assert.Single(native.Scenes).RootNodeIndices);
        AssertVertices(native, 0, new Vector3(10, 2, 100));
        AssertVertices(native, 2, new Vector3(10, 0, 100));
        Assert.Equal(NodeTwo, source.Nodes[1].ChildNodeIndices);
        Assert.Equal(NodeZero, source.Nodes[2].ChildNodeIndices);
        Assert.Equal(NodeZero, native.Nodes[2].Children);
        AssertSourceUnchanged(source, transforms);
    }

    /// <summary>A skinned model derives its topological root even when every joint and mesh precedes the parent in source order.</summary>
    [Fact]
    public async Task SkinnedImplicitSceneKeepsTopologicalRootAndTenInfluences()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 10, matrixAnimation: false);
        source.Scenes.Clear();
        var parentIndex = source.Nodes.Count;
        source.Nodes.Add(Node("last parent", new Vector3(10, 0, 0), children: NodeZero));
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();
        var children = source.Nodes[0].ChildNodeIndices.ToArray();
        var sourcePalette = source.Skins[0].JointNodeIndices.ToArray();
        var sourceBinds = source.Skins[0].InverseBindMatrices.ToArray();
        var sourceInfluences = source.Meshes[0].Primitives[0].VertexSkin![0].AllInfluences!.ToArray();
        var native = Native(source);
        Assert.Equal(parentIndex, Assert.Single(Assert.Single(native.Scenes).RootNodeIndices));
        AssertVertices(native, 2, new Vector3(10, 1.5f, 0));

        var saved = GltfModelExporter.Save(source, output.Root, "implicit-complete-skin", token);
        var bytes = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);

        Assert.Equal(1, saved.Triangles);
        var graph = AssertGraph(source, bytes, "topological-roots", transforms);
        Assert.Equal(parentIndex, Assert.Single(graph.DefaultScene.VisualChildren).LogicalIndex);
        Assert.Same(graph.LogicalNodes[parentIndex], graph.LogicalNodes[0].VisualParent);
        Assert.Same(graph.LogicalNodes[0], graph.LogicalNodes[2].VisualParent);
        var skin = Assert.Single(graph.LogicalSkins);
        Assert.Equal(sourcePalette, skin.Joints.Select(static node => node.LogicalIndex));
        Assert.Equal(sourceBinds, skin.InverseBindMatrices);
        var primitive = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        for (var set = 0; set < 3; set++)
        {
            var joints = primitive.GetVertexAccessor("JOINTS_" + set).AsVector4Array();
            var weights = primitive.GetVertexAccessor("WEIGHTS_" + set).AsVector4Array();
            Assert.Equal(TrianglePositions.Length, joints.Count);
            Assert.Equal(TrianglePositions.Length, weights.Count);
            for (var vertex = 0; vertex < TrianglePositions.Length; vertex++)
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    var influence = set * 4 + slot;
                    Assert.Equal(influence < 10 ? sourceInfluences[influence].JointIndex : 0, joints[vertex][slot]);
                    Assert.Equal(influence < 10 ? sourceInfluences[influence].Weight : 0, weights[vertex][slot]);
                }
            }
        }
        Assert.Null(primitive.GetVertexAccessor("JOINTS_3"));
        Assert.Null(primitive.GetVertexAccessor("WEIGHTS_3"));
        var reopened = Reopen(source, bytes);
        AssertVertices(reopened, 2, new Vector3(10, 1.5f, 0));
        foreach (var time in SampleTimes)
        {
            AssertVertices(reopened, 2, new Vector3(10, 1.5f + time, 0), time);
            AssertVertices(native, 2, new Vector3(10, 1.5f + time, 0), time);
        }
        Assert.Equal(children, source.Nodes[0].ChildNodeIndices);
        Assert.Equal(NodeZero, source.Nodes[parentIndex].ChildNodeIndices);
        Assert.Equal(sourcePalette, source.Skins[0].JointNodeIndices);
        Assert.Equal(sourceBinds, source.Skins[0].InverseBindMatrices);
        Assert.All(source.Meshes[0].Primitives[0].VertexSkin!, binding => Assert.Equal(sourceInfluences, binding.AllInfluences));
        AssertSourceUnchanged(source, transforms);
    }

    /// <summary>Checks the actual shared output, preserved node indices and local matrices, and the declared implicit-root policy.</summary>
    /// <param name="source">The original indexed model.</param>
    /// <param name="bytes">Bytes from the exercised production export route.</param>
    /// <param name="fallback">The expected implicit-root policy recorded in source-scene metadata.</param>
    /// <param name="transforms">The original local matrices captured before export.</param>
    /// <returns>The parsed graph for additional topology assertions.</returns>
    private static ModelRoot AssertGraph(LegacyModelDocument source, byte[] bytes, string fallback, IReadOnlyList<Matrix4x4> transforms)
    {
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Same(Assert.Single(graph.LogicalScenes), graph.DefaultScene);
        Assert.Equal(source.Nodes.Select(static node => node.Name), graph.LogicalNodes.Select(static node => node.Name));
        Assert.Equal(transforms, graph.LogicalNodes.Select(static node => node.LocalMatrix));
        var originalScene = Assert.Single(graph.DefaultScene.Extras!["aweSceneUnion"]!["sourceScenes"]!.AsArray());
        Assert.Equal(fallback, originalScene!["extras"]!["aweSceneFallback"]!.GetValue<string>());
        return graph;
    }

    /// <summary>Adapts the original source through the strict native path without export traversal normalization.</summary>
    /// <param name="source">The unchanged source with no explicit scenes.</param>
    /// <returns>The admitted native scene retaining its topological hierarchy.</returns>
    private static ModelDocument Native(LegacyModelDocument source)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var native = Assert.IsType<ModelDocument>(scene);
        Assert.Null(Assert.Single(native.Scenes).ExtrasJson);
        return native;
    }

    /// <summary>Reopens actual output through production native GLB preparation.</summary>
    /// <param name="source">The identity of the exported source.</param>
    /// <param name="bytes">Actual encoded output bytes.</param>
    /// <returns>The native shared scene admitted without a compatibility fallback.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Checks every triangle vertex against an independent translation at rest or at an absolute animation time.</summary>
    /// <param name="scene">The native source or reopened output.</param>
    /// <param name="nodeIndex">The original mesh placement index.</param>
    /// <param name="translation">The independently expected world-space shift.</param>
    /// <param name="time">An optional absolute clip time; null selects rest pose.</param>
    private static void AssertVertices(ModelDocument scene, int nodeIndex, Vector3 translation, float? time = null)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (time is { } seconds) evaluator.EvaluateClip(pose, 0, seconds, token);
        else evaluator.EvaluateRest(pose, token);
        var instance = Enumerable.Range(0, pose.Instances.Count).Single(index => pose.Instances[index].NodeIndex == nodeIndex);
        var positions = pose.GetWorldPositions(instance).Span;
        Assert.Equal(TrianglePositions.Length, positions.Length);
        for (var vertex = 0; vertex < positions.Length; vertex++)
            Assert.True(Vector3.Distance(TrianglePositions[vertex] + translation, positions[vertex]) < .0001f);
    }

    /// <summary>Requires implicit scenes, original local transforms and triangle buffers to remain untouched.</summary>
    /// <param name="source">The application model after export and native adaptation.</param>
    /// <param name="transforms">Original local matrices captured before either operation.</param>
    private static void AssertSourceUnchanged(LegacyModelDocument source, IReadOnlyList<Matrix4x4> transforms)
    {
        Assert.Empty(source.Scenes);
        Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
        var primitive = Assert.Single(Assert.Single(source.Meshes).Primitives);
        Assert.Equal(TriangleIndices, primitive.Indices);
        Assert.Equal(TrianglePositions, primitive.Vertices.Select(static vertex => vertex.Position));
    }

    /// <summary>Creates one shared triangle with caller-specified source node order and no explicit scene.</summary>
    /// <param name="nodes">The original indexed node array.</param>
    /// <returns>An owned rigid OMT fixture.</returns>
    private static LegacyModelDocument Rigid(params ModelNode[] nodes)
    {
        var source = new LegacyModelDocument
        {
            Name = "implicit scene",
            SourceKind = ModelSourceKind.Omt,
            SourceIdentity = "fixture:implicit-scene"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = TriangleIndices.ToArray(),
            Vertices = TrianglePositions.Select(static position =>
                new ModelVertex(position, Vector3.UnitZ, Vector4.One, new Vector2(position.X, position.Y))).ToArray()
        });
        source.Meshes.Add(mesh);
        source.Nodes.AddRange(nodes);
        return source;
    }

    /// <summary>Creates a source node with an explicit local translation and ordered children.</summary>
    /// <param name="name">The retained source label.</param>
    /// <param name="translation">The authored local translation.</param>
    /// <param name="mesh">The optional triangle placement.</param>
    /// <param name="children">The optional ordered source child references.</param>
    /// <returns>The mutable source node.</returns>
    private static ModelNode Node(string name, Vector3 translation, int? mesh = null, int[]? children = null)
    {
        var node = new ModelNode { Name = name, Transform = Matrix4x4.CreateTranslation(translation), MeshIndex = mesh };
        if (children is not null) node.ChildNodeIndices.AddRange(children);
        return node;
    }
}

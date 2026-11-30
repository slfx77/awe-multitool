using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks recoverable export geometry independently of strict native source admission.</summary>
public sealed class SharedGltfRecoveryExportTests
{
    private static readonly int[] RetainedCorners = [2, 0, 1, 1, 2, 0];
    private static readonly int[] RetainedSourceTriangles = [0, 2];
    private static readonly int[] RetainedSourceVertices = [2, 0, 1];
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];

    /// <summary>Browser and disk output retain ordered valid triangles, source metadata and each independent placement.</summary>
    /// <param name="kind">The explicit source producer whose recoverable indices are exported.</param>
    [Theory]
    [InlineData(ModelSourceKind.Omt)]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void RecoveryKeepsTriangleOrderInSharedBrowserAndDisk(ModelSourceKind kind)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(kind);
        var primitive = source.Meshes[0].Primitives[0];
        var vertices = primitive.Vertices.ToArray();
        var indices = primitive.Indices.ToArray();
        Assert.Throws<InvalidDataException>(() => ModelNeutralSceneAdapter.TryAdapt(source, out _, out _, token));

        var browser = GltfModelExporter.BuildGlbBytes(source);
        var saved = GltfModelExporter.Save(source, output.Root, "recovered", token);
        Assert.Equal(4, browser.Triangles);
        Assert.Equal(4, saved.Triangles);
        foreach (var bytes in new[] { Assert.IsType<byte[]>(browser.GlbBytes), File.ReadAllBytes(saved.OutputPath!) })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
            var recovery = graph.Extras!["aweGeometryRecovery"]!;
            Assert.Equal(1, recovery["version"]!.GetValue<int>());
            var meshMapping = Assert.Single(recovery["meshes"]!.AsArray())!;
            Assert.Equal(0, meshMapping["sourceMesh"]!.GetValue<int>());
            Assert.Equal(0, meshMapping["exportMesh"]!.GetValue<int>());
            var primitiveMapping = Assert.Single(meshMapping["primitives"]!.AsArray())!;
            Assert.Equal(RetainedSourceTriangles, primitiveMapping["sourceTriangles"]!.AsArray().Select(static value => value!.GetValue<int>()));
            Assert.Equal(RetainedSourceVertices, primitiveMapping["sourceVertices"]!.AsArray().Select(static value => value!.GetValue<int>()));
            Assert.Equal("fixture", graph.Extras?["author"]?.GetValue<string>());
            Assert.Equal(3, Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives).GetVertexAccessor("POSITION").Count);
            var scene = Reopen(source, bytes);
            var evaluator = new ScenePoseEvaluator(scene, token);
            var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
            evaluator.EvaluateRest(pose, token);
            Assert.Equal(2, pose.Instances.Count);
            for (var instance = 0; instance < pose.Instances.Count; instance++)
            {
                var identity = pose.Instances[instance];
                var expectedShift = identity.NodeIndex == 1 ? new Vector3(10, 0, 0) : new Vector3(10, 2, 0);
                var recovered = scene.Meshes[identity.MeshIndex].Primitives[identity.PrimitiveIndex];
                var positions = pose.GetWorldPositions(instance).Span;
                Assert.Equal(RetainedCorners.Length, recovered.Indices.Count);
                for (var corner = 0; corner < RetainedCorners.Length; corner++)
                    AssertPoint(vertices[RetainedCorners[corner]].Position + expectedShift, positions[recovered.Indices[corner]]);
            }
        }
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(vertices, primitive.Vertices);
        Assert.Equal(indices, primitive.Indices);
        Assert.Equal("{\"author\":\"fixture\"}", source.ExtrasJson);
    }

    /// <summary>Recovery retains every influence on each compacted vertex and the motion contributed by the final joint.</summary>
    /// <param name="influenceCount">Five and ten exercise the second and third skin attribute sets.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void FullInfluenceRecoveryMaintainsDeformation(int influenceCount)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, influenceCount, false);
        var original = source.Meshes[0].Primitives[0];
        var vertices = original.Vertices.Append(Vertex(new Vector3(99, 99, 99))).ToArray();
        var bindings = Enumerable.Range(0, vertices.Length).Select(vertex => original.VertexSkin![0] with
        {
            AllInfluences = Enumerable.Range(0, influenceCount).Select(joint => new ModelVertexInfluence(joint,
                joint == influenceCount - 1 ? (vertex + 1) * .25f : (1 - (vertex + 1) * .25f) / (influenceCount - 1))).ToArray()
        }).ToArray();
        var damaged = new ModelPrimitive
        {
            Name = "damaged skin",
            MaterialIndex = 0,
            Vertices = vertices,
            Indices = [2, 0, 1, 0, 99, 2, 1, 2, 0, 1, -1, 0],
            VertexSkin = bindings
        };
        source.Meshes[0].Primitives[0] = damaged;
        var sourceIndices = damaged.Indices.ToArray();
        var sourceInfluences = bindings.Select(static binding => binding.AllInfluences!.ToArray()).ToArray();
        var generated = GltfModelExporter.BuildExportGlbBytes(source, token);
        var saved = GltfModelExporter.Save(source, output.Root, "complete-recovery", token);
        Assert.Equal(2, generated.Triangles);
        Assert.Equal(2, saved.Triangles);
        foreach (var bytes in new[] { generated.GlbBytes!, File.ReadAllBytes(saved.OutputPath!) })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
            var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
            Assert.Equal(3, encoded.GetVertexAccessor("POSITION").Count);
            Assert.NotNull(encoded.GetVertexAccessor("JOINTS_" + ((influenceCount - 1) / 4)));
            var scene = Reopen(source, bytes);
            var recovered = scene.Meshes[0].Primitives[0];
            var evaluator = new ScenePoseEvaluator(scene, token);
            var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
            Assert.Single(pose.Instances);
            foreach (var time in SampleTimes)
            {
                evaluator.EvaluateClip(pose, 0, time, token);
                var positions = pose.GetWorldPositions(0).Span;
                for (var corner = 0; corner < RetainedCorners.Length; corner++)
                {
                    var sourceIndex = RetainedCorners[corner];
                    var finalWeight = sourceInfluences[sourceIndex][^1].Weight;
                    AssertPoint(vertices[sourceIndex].Position + new Vector3(0, finalWeight * (6 + 4 * time), 0),
                        positions[recovered.Indices[corner]]);
                }
            }
        }
        Assert.Same(damaged, source.Meshes[0].Primitives[0]);
        Assert.Equal(sourceIndices, damaged.Indices);
        Assert.Equal(vertices, damaged.Vertices);
        for (var vertex = 0; vertex < bindings.Length; vertex++)
            Assert.Equal(sourceInfluences[vertex], damaged.VertexSkin![vertex].AllInfluences);
    }

    /// <summary>Morph deltas follow compacted vertices, while empty sibling primitives do not erase repeated placements.</summary>
    [Fact]
    public void MorphRecoveryCompactsDeltasAcrossRepeatedPlacements()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(ModelSourceKind.Omt);
        var original = source.Meshes[0].Primitives[0];
        Vector3[] deltas = [new(0, 0, 1), new(0, 0, 2), new(0, 0, 3), new(0, 0, 99)];
        var damaged = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = original.Indices,
            MorphTargets = [deltas]
        };
        source.Meshes[0].Primitives.Clear();
        source.Meshes[0].Primitives.Add(new ModelPrimitive { Name = "empty sibling", Vertices = [], Indices = [] });
        source.Meshes[0].Primitives.Add(damaged);
        source.Animation = new ModelMorphAnimation("morph", [0, 1]);
        var encoded = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(4, encoded.Triangles);
        var scene = Reopen(source, encoded.GlbBytes!);
        var recovered = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(3, recovered.Vertices.Count);
        Assert.Single(recovered.MorphTargets);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            for (var instance = 0; instance < pose.Instances.Count; instance++)
            {
                var shift = pose.Instances[instance].NodeIndex == 1 ? new Vector3(10, 0, 0) : new Vector3(10, 2, 0);
                var positions = pose.GetWorldPositions(instance).Span;
                for (var corner = 0; corner < RetainedCorners.Length; corner++)
                {
                    var sourceIndex = RetainedCorners[corner];
                    AssertPoint(original.Vertices[sourceIndex].Position + deltas[sourceIndex] * time + shift,
                        positions[recovered.Indices[corner]]);
                }
            }
        }
        Assert.Equal(2, source.Meshes[0].Primitives.Count);
        Assert.Same(damaged, source.Meshes[0].Primitives[1]);
        Assert.Same(deltas, damaged.MorphTargets[0]);
        Assert.Equal(4, deltas.Length);
    }

    /// <summary>An empty parent attachment is removed without renumbering animated joints or losing descendant geometry.</summary>
    [Fact]
    public void EmptyMeshAttachmentKeepsAnimatedNodeIndices()
    {
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var originalRoot = source.Nodes[0];
        var originalMeshNode = source.Nodes[2];
        source.Meshes.Insert(0, new ModelMesh { Name = "empty parent mesh" });
        var parent = new ModelNode
        {
            Name = originalRoot.Name,
            MeshIndex = 0,
            SkinIndex = 0,
            LocalTrs = originalRoot.LocalTrs,
            Transform = originalRoot.Transform
        };
        parent.ChildNodeIndices.AddRange(originalRoot.ChildNodeIndices);
        source.Nodes[0] = parent;
        source.Nodes[2] = new ModelNode { Name = originalMeshNode.Name, MeshIndex = 1, SkinIndex = 0 };
        source.SkeletalAnimations[0].Tracks.Add(new ModelBoneTrack(0, [0, 1], [Vector3.Zero, new Vector3(4, 0, 0)], null, null));
        var encoded = GltfModelExporter.BuildExportGlbBytes(source, token);
        Assert.Equal(1, encoded.Triangles);
        var scene = Reopen(source, encoded.GlbBytes!);
        Assert.Equal(source.Nodes.Count, scene.Nodes.Count);
        Assert.Null(scene.Nodes[0].MeshIndex);
        Assert.Null(scene.Nodes[0].SkinIndex);
        Assert.Equal(source.Nodes[0].ChildNodeIndices, scene.Nodes[0].Children);
        Assert.Equal(0, scene.Nodes[2].MeshIndex);
        Assert.Equal(0, scene.Nodes[2].SkinIndex);
        Assert.Equal(source.Skins[0].JointNodeIndices, scene.Skins[0].JointNodeIndices);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        evaluator.EvaluateClip(pose, 0, .5f, token);
        AssertPoint(new Vector3(2, 4, 0), pose.GetWorldPositions(0).Span[0]);
        Assert.Same(parent, source.Nodes[0]);
        Assert.Equal(0, parent.MeshIndex);
        Assert.Equal(0, parent.SkinIndex);
        Assert.Equal(2, source.Meshes.Count);
    }

    /// <summary>All-invalid geometry preserves the no-output result even when the discarded skin has more than four influences.</summary>
    /// <param name="skinned">Whether the source requires complete influence preservation when geometry survives.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllInvalidGeometryCreatesNoOutput(bool skinned)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = skinned ? SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, false) : Rigid(ModelSourceKind.Omt);
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            VertexSkin = original.VertexSkin,
            Indices = [0, -1, 2, 0, 1, 99]
        };
        var browser = GltfModelExporter.BuildGlbBytes(source);
        var generated = GltfModelExporter.BuildExportGlbBytes(source, token);
        var saved = GltfModelExporter.Save(source, output.Root, "empty", token);
        Assert.Null(browser.GlbBytes);
        Assert.Null(generated.GlbBytes);
        Assert.Null(saved.OutputPath);
        Assert.Equal(0, browser.Triangles);
        Assert.Equal(0, generated.Triangles);
        Assert.Equal(0, saved.Triangles);
        Assert.False(Directory.Exists(output.Root));
    }

    /// <summary>An incomplete final triangle remains an explicit error and does not partially overwrite existing output.</summary>
    [Fact]
    public void IncompleteTrianglePreservesExistingOutput()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Rigid(ModelSourceKind.Omt);
        Directory.CreateDirectory(output.Root);
        var path = Path.Combine(output.Root, "preserved.glb");
        byte[] previous = [1, 2, 3, 4];
        File.WriteAllBytes(path, previous);
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = 0,
            Vertices = original.Vertices,
            Indices = [0, 1, 2, 0, 99, 2, 1]
        };
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildExportGlbBytes(source, token));
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, output.Root, "preserved", token));
        Assert.Equal(previous, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(output.Root));
    }

    /// <summary>Cancellation prevents recovery and destination creation without changing the retained source.</summary>
    [Fact]
    public void CanceledRecoveryPreservesSourceAndCreatesNoDestination()
    {
        using var output = new ModelExportTestDirectory();
        var source = Rigid(ModelSourceKind.Omt);
        var primitive = source.Meshes[0].Primitives[0];
        var indices = primitive.Indices.ToArray();
        var canceled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.BuildExportGlbBytes(source, canceled));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled", canceled));
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(indices, primitive.Indices);
        Assert.Equal("{\"author\":\"fixture\"}", source.ExtrasJson);
        Assert.False(Directory.Exists(output.Root));
    }

    /// <summary>Creates two rigid instances with ordered retained triangles, both stale-index variants and one unused vertex.</summary>
    /// <param name="kind">The producer admitted by the source adapter.</param>
    /// <returns>A source document deliberately invalid for direct native presentation.</returns>
    private static LegacyModelDocument Rigid(ModelSourceKind kind)
    {
        var source = new LegacyModelDocument
        {
            Name = "recovery",
            SourceKind = kind,
            SourceIdentity = "fixture:recovery",
            ExtrasJson = "{\"author\":\"fixture\"}"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "retained" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "mixed triangles",
            MaterialIndex = 0,
            Vertices = [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY), Vertex(new Vector3(99, 99, 99))],
            Indices = [2, 0, 1, 0, 99, 2, 1, 2, 0, 1, -1, 0]
        });
        source.Meshes.Add(mesh);
        source.Nodes.Add(new ModelNode { Name = "root", Transform = Matrix4x4.CreateTranslation(10, 0, 0) });
        source.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        source.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(0, 2, 0) });
        source.Nodes[0].ChildNodeIndices.AddRange([1, 2]);
        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        source.Scenes.Add(scene);
        return source;
    }

    /// <summary>Creates a finite vertex with a valid normal and ordinary portable attributes.</summary>
    /// <param name="position">The source-space point.</param>
    /// <returns>A vertex whose complete value can be compared after normalization.</returns>
    private static ModelVertex Vertex(Vector3 position) => new(position, Vector3.UnitZ, Vector4.One, Vector2.Zero);

    /// <summary>Reopens actual exported bytes through the production native importer.</summary>
    /// <param name="source">The original source identity supplied to import.</param>
    /// <param name="bytes">The actual browser or file representation.</param>
    /// <returns>The fully supported native scene.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(reopened.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(reopened.SharedScene);
    }

    /// <summary>Compares a deformed point against an independently computed position.</summary>
    /// <param name="expected">The source geometry plus authored placement and deformation.</param>
    /// <param name="actual">The point evaluated after native reopening.</param>
    private static void AssertPoint(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < .0001f, $"Expected {expected}; received {actual}.");
}

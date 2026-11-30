using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks export-only attribute defaults against retained output without weakening native source admission.</summary>
public sealed class SharedGltfAttributeExportTests
{
    private static readonly float[] PoseTimes = [0, .5f, 1];
    private static readonly float[] MorphTimes = [0, 1];
    private static readonly int[] TriangleIndices = [0, 1, 2];
    private static readonly int[] RecoveredSourceRows = [4, 2, 1];
    private static readonly Vector3[] ShortMorphDeltas = [Vector3.UnitZ, Vector3.Zero, Vector3.Zero];
    private static readonly Vector3[] CompleteMorphDeltas = [Vector3.UnitZ, 2 * Vector3.UnitZ, 3 * Vector3.UnitZ];
    private static readonly Vector3[] ZeroMorphDeltas = [Vector3.Zero, Vector3.Zero, Vector3.Zero];
    private static readonly Vector3[] RecoveredMorphDeltas = [Vector3.Zero, 3 * Vector3.UnitZ, 2 * Vector3.UnitZ];
    private static readonly ModelVertexInfluence[] DefaultInfluences = [new(0, 1)];
    private static readonly ModelVertexInfluence[] LegacyInfluences = [new(0, .25f), new(1, .75f)];

    /// <summary>Missing morph rows become zero deltas while authored rows and sampled world positions match retained export.</summary>
    [Fact]
    public void ShortMorphRowsMatchLegacyZeroDefaults()
    {
        var source = Morph([Vector3.UnitZ]);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        var legacy = ExportLegacy(source);
        Assert.Equal(ShortMorphDeltas, Primitive(graph).GetMorphTargetAccessors(0)["POSITION"].AsVector3Array());
        AssertCompatibleAttributes(graph, ModelRoot.ParseGLB(legacy));
        AssertPositions(bytes, "idle", (vertex, time) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
            new Vector3(10, 0, 0) + ShortMorphDeltas[vertex] * time);
        AssertPositions(legacy, "idle", (vertex, time) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
            new Vector3(10, 0, 0) + ShortMorphDeltas[vertex] * time);
        assertUnchanged();
        AssertNativeRejects(source);
    }

    /// <summary>Surplus morph rows, including unusable deltas outside the vertex domain, do not affect exported poses.</summary>
    [Fact]
    public void SurplusMorphRowsIgnoreOutOfDomainDeltas()
    {
        var source = Morph([.. CompleteMorphDeltas, new Vector3(float.NaN, float.PositiveInfinity, 99)]);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.Equal(CompleteMorphDeltas, Primitive(graph).GetMorphTargetAccessors(0)["POSITION"].AsVector3Array());
        AssertCompatibleAttributes(graph, ModelRoot.ParseGLB(ExportLegacy(source)));
        AssertPositions(bytes, "idle", (vertex, time) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
            new Vector3(10, 0, 0) + CompleteMorphDeltas[vertex] * time);
        assertUnchanged();
    }

    /// <summary>An empty authored pose retains its target and clock even though the legacy toolkit can drop an empty target.</summary>
    [Fact]
    public void EmptyMorphTargetRetainsPoseSlotAndTiming()
    {
        var source = Morph([]);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.Equal(1, Primitive(graph).MorphTargetsCount);
        Assert.Equal(ZeroMorphDeltas, Primitive(graph).GetMorphTargetAccessors(0)["POSITION"].AsVector3Array());
        var node = Assert.Single(graph.LogicalNodes, static node => node.Mesh is not null);
        var sampler = Assert.Single(graph.LogicalAnimations).FindMorphChannel(node).GetMorphSampler();
        Assert.Equal(MorphTimes, sampler.GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(0, sampler.CreateCurveSampler().GetPoint(0)[0]);
        Assert.Equal(1, sampler.CreateCurveSampler().GetPoint(1)[0]);
        AssertPositions(bytes, "idle", (vertex, _) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
            new Vector3(10, 0, 0));
        assertUnchanged();
    }

    /// <summary>A skinned placement defaults each absent binding to palette joint zero with unit weight.</summary>
    /// <param name="nullBindings">Whether the whole skin attribute is absent or only its final rows are missing.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingSkinRowsMatchLegacyJointZero(bool nullBindings)
    {
        var source = Skin(nullBindings);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        var legacy = ExportLegacy(source);
        AssertCompatibleAttributes(graph, ModelRoot.ParseGLB(legacy));
        for (var row = 0; row < 3; row++)
            AssertInfluences(Primitive(graph), row, !nullBindings && row == 0 ? LegacyInfluences : DefaultInfluences);
        Func<int, float, Vector3> expected = (vertex, time) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
            new Vector3(10, !nullBindings && vertex == 0 ? 2.25f + 3 * time : 0, 0);
        AssertPositions(bytes, "move", expected);
        AssertPositions(legacy, "move", expected);
        assertUnchanged();
        AssertNativeRejects(source);
    }

    /// <summary>Bindings beyond the vertex domain cannot introduce invalid palette indices or alter valid source rows.</summary>
    [Fact]
    public void SurplusSkinRowsIgnoreOutOfRangeInfluences()
    {
        var source = Skin(false);
        var primitive = source.Meshes[0].Primitives[0];
        var binding = primitive.VertexSkin![0];
        Replace(source, [binding, binding, binding, new ModelVertexSkin(new Vector4(999), Vector4.One)]);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertCompatibleAttributes(graph, ModelRoot.ParseGLB(ExportLegacy(source)));
        for (var row = 0; row < 3; row++) AssertInfluences(Primitive(graph), row, LegacyInfluences);
        AssertPositions(bytes, "move", (vertex, time) => primitive.Vertices[vertex].Position +
            new Vector3(10, 2.25f + 3 * time, 0));
        assertUnchanged();
    }

    /// <summary>GUI and CLI files retain all authored influences and one default binding while a prewarmed browser retains its projection.</summary>
    [Fact]
    public async Task PartialCompleteSkinRetainsFileInfluencesAndBrowserCache()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var binding = source.Meshes[0].Primitives[0].VertexSkin![0];
        Replace(source, [binding, binding]);
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var prepared = new ModelPreviewPreparation(source, 1);
        var browser = prepared.GetGlb(token);
        var browserGraph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(browser.Glb));
        Assert.Null(Primitive(browserGraph).GetVertexAccessor("JOINTS_1"));
        AssertCompatibleAttributes(browserGraph, ModelRoot.ParseGLB(ExportLegacy(source)));
        AssertInfluences(Primitive(browserGraph), 0, LegacyInfluences);
        AssertInfluences(Primitive(browserGraph), 2, DefaultInfluences);

        var generated = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "gui"), token);
        var cli = GltfModelExporter.Save(source, output.Root, "cli", token);
        Assert.Equal(1, generated.Triangles);
        Assert.Equal(1, cli.Triangles);
        var generatedBytes = await File.ReadAllBytesAsync(Assert.IsType<string>(generated.OutputPath), token);
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Equal(generatedBytes, prepared.GetExportGlb(token).Glb);
        Assert.Same(prepared.GetExportGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(source, prepared.Document);
        foreach (var bytes in new[] { generatedBytes, await File.ReadAllBytesAsync(Assert.IsType<string>(cli.OutputPath), token) })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            AssertProvenance(graph);
            var defaults = graph.Extras!["aweAttributeDefaults"]!["meshes"]![0]!["primitives"]![0]!["skin"]!;
            Assert.Equal(2, defaults["originalRowCount"]!.GetValue<int>());
            Assert.Equal(2, defaults["retainedRowCount"]!.GetValue<int>());
            Assert.Equal(1, defaults["defaultedRowCount"]!.GetValue<int>());
            Assert.Equal(0, defaults["discardedRowCount"]!.GetValue<int>());
            var exported = Primitive(graph);
            Assert.NotNull(exported.GetVertexAccessor("JOINTS_1"));
            Assert.Null(exported.GetVertexAccessor("JOINTS_2"));
            AssertInfluences(exported, 0, binding.AllInfluences!);
            AssertInfluences(exported, 1, binding.AllInfluences!);
            AssertInfluences(exported, 2, DefaultInfluences);
            AssertPositions(bytes, "move", (vertex, time) => source.Meshes[0].Primitives[0].Vertices[vertex].Position +
                new Vector3(0, vertex < 2 ? 3 + 2 * time : 0, 0));
        }
        assertUnchanged();
        AssertNativeRejects(source);
    }

    /// <summary>Defaults use original row identities before stale triangles compact the retained skin and morph domains.</summary>
    [Fact]
    public void PartialAttributesAndDamagedTriangleRetainSourceRows()
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, false);
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].FrameTimes = MorphTimes;
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = original.MaterialIndex,
            Vertices = [.. original.Vertices, Vertex(new Vector3(2, 0, 0)), Vertex(new Vector3(2, 1, 0))],
            Indices = [4, 2, 1, 0, 3, 99],
            VertexSkin = original.VertexSkin,
            MorphTargets = [CompleteMorphDeltas.ToArray()]
        };
        var assertUnchanged = Snapshot(source);
        AssertNativeRejects(source);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        var primitive = Primitive(graph);
        var mapping = graph.Extras!["aweGeometryRecovery"]!["meshes"]![0]!["primitives"]![0]!["sourceVertices"]!;
        Assert.Equal(RecoveredSourceRows, mapping.AsArray().Select(static value => value!.GetValue<int>()));
        Assert.Equal(TriangleIndices, primitive.IndexAccessor.AsIndicesArray().Select(static value => (int)value));
        Assert.Equal(RecoveredMorphDeltas, primitive.GetMorphTargetAccessors(0)["POSITION"].AsVector3Array());
        AssertInfluences(primitive, 0, DefaultInfluences);
        AssertInfluences(primitive, 1, original.VertexSkin![0].AllInfluences!);
        AssertInfluences(primitive, 2, original.VertexSkin[0].AllInfluences!);
        AssertPositions(bytes, "idle", (vertex, time) =>
            source.Meshes[0].Primitives[0].Vertices[RecoveredSourceRows[vertex]].Position +
            new Vector3(0, vertex == 0 ? 0 : 3, 0) + RecoveredMorphDeltas[vertex] * time);
        assertUnchanged();
    }

    /// <summary>Pre-canceled file work cannot replace cached browser bytes, mutate short attributes or create an output directory.</summary>
    [Fact]
    public void PreCanceledDefaultsPreserveSourceAndBrowserCache()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var canceled = new CancellationToken(canceled: true);
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        Replace(source, [source.Meshes[0].Primitives[0].VertexSkin![0]]);
        var assertUnchanged = Snapshot(source);
        var prepared = new ModelPreviewPreparation(source, 1);
        var browser = prepared.GetGlb(token);
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.BuildExportGlbBytes(source, canceled));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled", canceled));
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(canceled));
        Assert.False(Directory.Exists(output.Root));
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(source, prepared.Document);
        assertUnchanged();
        AssertNativeRejects(source);
    }

    /// <summary>Encodes the actual generated file path and requires explicit shared/defaulting provenance.</summary>
    private static byte[] Export(LegacyModelDocument source)
    {
        var result = GltfModelExporter.BuildExportGlbBytes(source, TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Triangles);
        var bytes = Assert.IsType<byte[]>(result.GlbBytes);
        AssertProvenance(ModelRoot.ParseGLB(bytes));
        return bytes;
    }

    /// <summary>Requires export-only provenance without depending on unrelated metadata field ordering.</summary>
    private static void AssertProvenance(ModelRoot graph)
    {
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var defaults = graph.Extras?["aweAttributeDefaults"];
        Assert.NotNull(defaults);
        Assert.Equal(1, defaults["version"]!.GetValue<int>());
        Assert.Equal("legacy-export-attribute-defaults", defaults["policy"]!.GetValue<string>());
    }

    /// <summary>Reads independent frozen browser output for the otherwise identical Generic prepared model.</summary>
    private static byte[] ExportLegacy(LegacyModelDocument source)
    {
        var legacy = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = ModelSourceKind.Generic,
            SourceIdentity = source.SourceIdentity,
            Animation = source.Animation,
            ExtrasJson = source.ExtrasJson
        };
        legacy.Meshes.AddRange(source.Meshes);
        legacy.Nodes.AddRange(source.Nodes);
        legacy.Scenes.AddRange(source.Scenes);
        legacy.Materials.AddRange(source.Materials);
        legacy.Skins.AddRange(source.Skins);
        legacy.SkeletalAnimations.AddRange(source.SkeletalAnimations);
        var bytes = LegacyGltfBaseline.Read(legacy, false);
        Assert.Null(ModelRoot.ParseGLB(bytes).Extras?["multitoolSceneSource"]);
        return bytes;
    }

    /// <summary>Checks source admission before and after export without prescribing whether strict validation throws or reports rejection.</summary>
    private static void AssertNativeRejects(LegacyModelDocument source)
    {
        var admitted = false;
        ModelDocument? scene = null;
        string? reason = null;
        var failure = Record.Exception(() => admitted = ModelNeutralSceneAdapter.TryAdaptForNative(source,
            out scene, out reason, TestContext.Current.CancellationToken));
        Assert.False(admitted);
        Assert.Null(scene);
        Assert.True(failure is not null || !string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Compares actual vertex and morph accessors, and compares weights by palette entry despite toolkit slot sorting.</summary>
    private static void AssertCompatibleAttributes(ModelRoot current, ModelRoot legacy)
    {
        var actual = Primitive(current);
        var expected = Primitive(legacy);
        Assert.Equal(expected.GetVertexAccessor("POSITION").AsVector3Array(), actual.GetVertexAccessor("POSITION").AsVector3Array());
        Assert.Equal(expected.MorphTargetsCount, actual.MorphTargetsCount);
        for (var target = 0; target < expected.MorphTargetsCount; target++)
            Assert.Equal(expected.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array(),
                actual.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array());
        if (expected.GetVertexAccessor("JOINTS_0") is null) return;
        for (var row = 0; row < expected.GetVertexAccessor("POSITION").Count; row++)
            AssertInfluences(actual, row, ReadInfluences(expected, row));
    }

    /// <summary>Requires every positive expected binding, unit total weight and zero-only padding across all emitted sets.</summary>
    private static void AssertInfluences(MeshPrimitive primitive, int row, IReadOnlyList<ModelVertexInfluence> expected)
    {
        var actual = ReadInfluences(primitive, row).OrderBy(static influence => influence.JointIndex).ToArray();
        Assert.Equal(expected.OrderBy(static influence => influence.JointIndex), actual);
        Assert.Equal(1, actual.Sum(static influence => influence.Weight));
    }

    /// <summary>Reads complete emitted bindings while requiring finite, nonnegative weights in padding as well as active slots.</summary>
    private static ModelVertexInfluence[] ReadInfluences(MeshPrimitive primitive, int row)
    {
        var result = new List<ModelVertexInfluence>();
        for (var set = 0; primitive.GetVertexAccessor("JOINTS_" + set) is { } accessor; set++)
        {
            var joints = accessor.AsVector4Array()[row];
            var weights = primitive.GetVertexAccessor("WEIGHTS_" + set).AsVector4Array()[row];
            for (var slot = 0; slot < 4; slot++)
            {
                Assert.True(float.IsFinite(weights[slot]) && weights[slot] >= 0);
                if (weights[slot] > 0) result.Add(new ModelVertexInfluence((int)joints[slot], weights[slot]));
                else Assert.Equal(0, joints[slot]);
            }
        }
        return result.ToArray();
    }

    /// <summary>Reopens file bytes and checks native world positions against fixture arithmetic independent of source adaptation.</summary>
    private static void AssertPositions(byte[] bytes, string clip, Func<int, float, Vector3> expected)
    {
        var token = TestContext.Current.CancellationToken;
        var reopened = ModelPreviewPreparation.FromGlb(bytes, "attributes", "fixture:attributes", token);
        Assert.Null(reopened.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(reopened.SharedScene);
        var animation = Assert.Single(scene.Animations.Select(static (animation, index) => (animation, index)),
            item => item.animation.Name == clip).index;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        foreach (var time in PoseTimes)
        {
            evaluator.EvaluateClip(pose, animation, time, token);
            var positions = pose.GetWorldPositions(0).Span;
            Assert.Equal(3, positions.Length);
            for (var vertex = 0; vertex < positions.Length; vertex++)
                Assert.True(Vector3.Distance(expected(vertex, time), positions[vertex]) < .0001f);
        }
    }

    /// <summary>Returns the one triangle primitive shared by these fixtures.</summary>
    private static MeshPrimitive Primitive(ModelRoot graph) => Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);

    /// <summary>Creates one translated triangle with explicit pose timing and an intentionally irregular delta domain.</summary>
    private static LegacyModelDocument Morph(Vector3[] deltas)
    {
        var source = new LegacyModelDocument
        {
            Name = "attributes",
            SourceKind = ModelSourceKind.Omt,
            SourceIdentity = "fixture:attributes",
            ExtrasJson = "{\"fixtureMarker\":\"attributes\"}"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle", FrameTimes = MorphTimes };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Vertices = [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY)],
            Indices = TriangleIndices.ToArray(),
            MorphTargets = [deltas]
        });
        source.Meshes.Add(mesh);
        source.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(10, 0, 0) });
        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        source.Scenes.Add(scene);
        return source;
    }

    /// <summary>Creates two translated joints whose retained row moves independently of palette-zero defaults.</summary>
    private static LegacyModelDocument Skin(bool nullBindings)
    {
        var source = Morph([]);
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].FrameTimes = null;
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = 0,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = nullBindings ? null : [new ModelVertexSkin(new Vector4(0, 1, 0, 0), new Vector4(.25f, .75f, 0, 0))]
        };
        source.Nodes.Clear();
        source.Nodes.Add(new ModelNode
        {
            Name = "root",
            Transform = Matrix4x4.CreateTranslation(10, 0, 0),
            LocalTrs = new ModelTrs(new Vector3(10, 0, 0), Quaternion.Identity, Vector3.One)
        });
        source.Nodes.Add(new ModelNode
        {
            Name = "joint",
            Transform = Matrix4x4.CreateTranslation(0, 4, 0),
            LocalTrs = new ModelTrs(new Vector3(0, 4, 0), Quaternion.Identity, Vector3.One)
        });
        source.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        source.Nodes[0].ChildNodeIndices.AddRange([1, 2]);
        source.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0, 1],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)],
            SkeletonRootNodeIndex = 0
        });
        var clip = new ModelSkeletalAnimation { Name = "move", Duration = 1 };
        clip.Tracks.Add(new ModelBoneTrack(1, MorphTimes, [new Vector3(0, 4, 0), new Vector3(0, 8, 0)], null, null));
        source.SkeletalAnimations.Add(clip);
        return source;
    }

    /// <summary>Creates an ordinary finite render vertex with a resolved normal.</summary>
    private static ModelVertex Vertex(Vector3 position) => new(position, Vector3.UnitZ, Vector4.One, Vector2.Zero);

    /// <summary>Replaces only a fixture's skin domain while preserving its original vertex and index arrays.</summary>
    private static void Replace(LegacyModelDocument source, IReadOnlyList<ModelVertexSkin> skin)
    {
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            MorphTargets = primitive.MorphTargets,
            VertexSkin = skin
        };
    }

    /// <summary>Captures source references and values so export cannot silently normalize the retained native document.</summary>
    private static Action Snapshot(LegacyModelDocument source)
    {
        var mesh = source.Meshes[0];
        var primitive = mesh.Primitives[0];
        var vertices = primitive.Vertices.ToArray();
        var indices = primitive.Indices.ToArray();
        var morphs = primitive.MorphTargets.Select(static deltas => deltas.ToArray()).ToArray();
        var bindings = primitive.VertexSkin?.ToArray();
        var influences = bindings?.Select(static binding => binding.AllInfluences?.ToArray()).ToArray();
        var nodes = source.Nodes.ToArray();
        var transforms = nodes.Select(static node => node.Transform).ToArray();
        var palettes = source.Skins.Select(static skin => skin.JointNodeIndices.ToArray()).ToArray();
        var binds = source.Skins.Select(static skin => skin.InverseBindMatrices.ToArray()).ToArray();
        var frameTimes = mesh.FrameTimes?.ToArray();
        var extras = source.ExtrasJson;
        return () =>
        {
            Assert.Same(mesh, source.Meshes[0]);
            Assert.Same(primitive, mesh.Primitives[0]);
            Assert.Equal(vertices, primitive.Vertices);
            Assert.Equal(indices, primitive.Indices);
            Assert.Equal(frameTimes, mesh.FrameTimes);
            Assert.Equal(morphs.Length, primitive.MorphTargets.Count);
            for (var target = 0; target < morphs.Length; target++) Assert.Equal(morphs[target], primitive.MorphTargets[target]);
            Assert.Equal(bindings, primitive.VertexSkin);
            if (bindings is not null)
                for (var row = 0; row < bindings.Length; row++) Assert.Equal(influences![row], primitive.VertexSkin![row].AllInfluences);
            Assert.Equal(nodes, source.Nodes);
            Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
            for (var skin = 0; skin < palettes.Length; skin++)
            {
                Assert.Equal(palettes[skin], source.Skins[skin].JointNodeIndices);
                Assert.Equal(binds[skin], source.Skins[skin].InverseBindMatrices);
            }
            Assert.Equal(extras, source.ExtrasJson);
        };
    }
}

using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared browser skin projection against frozen legacy output without reducing native source bindings.</summary>
public sealed class SharedGltfBrowserSkinTests
{
    private static readonly float[] MorphFrameTimes = [0, 1];

    /// <summary>All four authored slots retain the toolkit's ordering, duplicate merging and palette clamping.</summary>
    /// <param name="kind">The admitted source family whose browser output uses the shared writer.</param>
    [Theory]
    [InlineData(ModelSourceKind.Omt)]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void BrowserProjectionMatchesLegacyAuthoredSlots(ModelSourceKind kind)
    {
        var source = AuthoredSlots(kind);
        var expected = Export(AuthoredSlots(ModelSourceKind.Generic));
        var actual = Export(source);
        Assert.NotNull(actual.Extras?["multitoolSceneSource"]);
        Assert.Null(expected.Extras?["multitoolSceneSource"]);
        AssertProjectionEqual(SinglePrimitive(expected), SinglePrimitive(actual));
        AssertCompleteNativeBindings(source, 5);
    }

    /// <summary>Instances of one mesh clamp independently against their own palettes while complete native bindings remain shared.</summary>
    [Fact]
    public void SharedMeshUsesEachInstancesJointCount()
    {
        var source = InstancedSkin(ModelSourceKind.Granny2);
        var expected = Export(InstancedSkin(ModelSourceKind.Generic));
        var actual = Export(source);
        Assert.NotNull(actual.Extras?["multitoolSceneSource"]);
        Assert.Equal(2, actual.LogicalNodes.Count(static node => node.Mesh is not null));
        var narrow = actual.LogicalNodes.Single(static node => node.Name == "mesh");
        var wide = actual.LogicalNodes.Single(static node => node.Name == "mesh-wide");
        Assert.Equal(5, narrow.Skin.Joints.Count);
        Assert.Equal(6, wide.Skin.Joints.Count);
        Assert.NotSame(narrow.Mesh, wide.Mesh);
        foreach (var node in actual.LogicalNodes.Where(static node => node.Mesh is not null))
        {
            var legacy = expected.LogicalNodes.Single(candidate => candidate.Name == node.Name && candidate.Mesh is not null);
            AssertProjectionEqual(Assert.Single(legacy.Mesh.Primitives), Assert.Single(node.Mesh.Primitives));
        }
        var narrowPrimitive = Assert.Single(narrow.Mesh.Primitives);
        var widePrimitive = Assert.Single(wide.Mesh.Primitives);
        Assert.Equal(.625f, Contribution(narrowPrimitive, 0));
        Assert.Equal(0, Contribution(narrowPrimitive, 5));
        Assert.Equal(.125f, Contribution(widePrimitive, 0));
        Assert.Equal(.5f, Contribution(widePrimitive, 5));
        Assert.Single(source.Meshes);
        Assert.Equal(0, source.Nodes[2].MeshIndex);
        Assert.Equal(0, source.Nodes[^1].MeshIndex);
        AssertCompleteNativeBindings(source, 5);
    }

    /// <summary>Mixed attachments keep legacy browser morph placement while native data and files retain the complete mesh.</summary>
    [Fact]
    public void MixedSkinAndRigidInstancesKeepLegacyBrowserMorphs()
    {
        var token = TestContext.Current.CancellationToken;
        var source = MixedMorphSkin(ModelSourceKind.Granny2);
        var primitive = source.Meshes[0].Primitives[0];
        var deltas = primitive.MorphTargets[0].ToArray();
        var expected = Export(MixedMorphSkin(ModelSourceKind.Generic));
        var actual = Export(source);
        Assert.NotNull(actual.Extras?["multitoolSceneSource"]);
        Assert.Equal(expected.LogicalAnimations.Select(static clip => clip.Name), actual.LogicalAnimations.Select(static clip => clip.Name));
        foreach (var node in actual.LogicalNodes.Where(static node => node.Mesh is not null))
        {
            var legacy = expected.LogicalNodes.Single(candidate => candidate.Name == node.Name && candidate.Mesh is not null);
            var expectedPrimitive = Assert.Single(legacy.Mesh.Primitives);
            var actualPrimitive = Assert.Single(node.Mesh.Primitives);
            Assert.Equal(expectedPrimitive.MorphTargetsCount, actualPrimitive.MorphTargetsCount);
            if (node.Skin is not null)
            {
                Assert.Equal(0, actualPrimitive.MorphTargetsCount);
                AssertProjectionEqual(expectedPrimitive, actualPrimitive);
            }
            else
            {
                Assert.Equal(1, actualPrimitive.MorphTargetsCount);
                Assert.Null(actualPrimitive.GetVertexAccessor("JOINTS_0"));
                Assert.Null(actualPrimitive.GetVertexAccessor("WEIGHTS_0"));
                Assert.Equal(expectedPrimitive.GetMorphTargetAccessors(0)["POSITION"].AsVector3Array(),
                    actualPrimitive.GetMorphTargetAccessors(0)["POSITION"].AsVector3Array());
            }
        }
        var expectedMorph = Assert.Single(expected.LogicalAnimations, static clip => clip.Name == "morph");
        var actualMorph = Assert.Single(actual.LogicalAnimations, static clip => clip.Name == "morph");
        var expectedChannel = Assert.Single(expectedMorph.Channels);
        var actualChannel = Assert.Single(actualMorph.Channels);
        Assert.Equal("mesh-rigid", actualChannel.TargetNode.Name);
        Assert.Equal(expectedChannel.TargetNode.Name, actualChannel.TargetNode.Name);
        var expectedKeys = expectedChannel.GetMorphSampler().GetLinearKeys().ToArray();
        var actualKeys = actualChannel.GetMorphSampler().GetLinearKeys().ToArray();
        Assert.Equal(expectedKeys.Length, actualKeys.Length);
        for (var key = 0; key < expectedKeys.Length; key++)
        {
            Assert.Equal(expectedKeys[key].Key, actualKeys[key].Key);
            Assert.Equal(expectedKeys[key].Value, actualKeys[key].Value);
        }
        var file = ModelRoot.ParseGLB(Assert.IsType<byte[]>(GltfModelExporter.BuildExportGlbBytes(source, token).GlbBytes));
        AssertCompleteFileBindings(file, primitive.VertexSkin![0].AllInfluences!);
        Assert.All(file.LogicalNodes.Where(static node => node.Mesh is not null), static node =>
            Assert.Equal(1, Assert.Single(node.Mesh.Primitives).MorphTargetsCount));
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var native, out var reason, token), reason);
        Assert.NotNull(native);
        Assert.Single(Assert.Single(Assert.Single(native.Meshes).Primitives).MorphTargets);
        Assert.Equal(2, Assert.Single(native.Animations, static clip => clip.Name == "morph").MorphTracks.Count);
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(deltas, Assert.Single(primitive.MorphTargets));
        AssertCompleteNativeBindings(source, 5);
    }

    /// <summary>A dropped skinned morph still participates in legacy matrix-name collision validation.</summary>
    [Fact]
    public void SkinnedMorphCollisionPreservesLegacyMatrixFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var source = MatrixMorphCollision(ModelSourceKind.Granny2);
        var expected = Assert.Throws<InvalidDataException>(() => ExportActual(MatrixMorphCollision(ModelSourceKind.Generic)));
        var actual = Assert.Throws<InvalidDataException>(() => Export(source));
        Assert.Equal(expected.Message, actual.Message);
        var bytes = Assert.IsType<byte[]>(GltfModelExporter.BuildExportGlbBytes(source, token).GlbBytes);
        var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
        Assert.Null(reopened.NativeUnsupportedReason);
        var native = Assert.IsType<ModelDocument>(reopened.SharedScene);
        Assert.Equal(2, native.Animations.Count);
        Assert.All(native.Animations, static clip => Assert.Equal("move", clip.Name));
        Assert.Single(native.Animations, static clip => clip.MatrixTracks.Count == 1);
        Assert.Single(native.Animations, static clip => clip.MorphTracks.Count == 1);
        AssertCompleteFileBindings(ModelRoot.ParseGLB(bytes), source.Meshes[0].Primitives[0].VertexSkin![0].AllInfluences!);
    }

    /// <summary>Warming the browser cache leaves generated files, CLI files, native bindings and every authored array intact.</summary>
    /// <param name="influenceCount">The number of complete influences retained independently of browser projection.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void BrowserCachePreservesFullNativeAndFileBindings(int influenceCount)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, influenceCount, false);
        var primitive = source.Meshes[0].Primitives[0];
        var vertices = primitive.Vertices.ToArray();
        var indices = primitive.Indices.ToArray();
        var bindings = primitive.VertexSkin!.ToArray();
        var complete = bindings.Select(static binding => binding.AllInfluences!.ToArray()).ToArray();
        var palette = source.Skins[0].JointNodeIndices.ToArray();
        var inverseBinds = source.Skins[0].InverseBindMatrices.ToArray();
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();
        var browserCalls = 0;
        var fileCalls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: document =>
        {
            browserCalls++;
            return GltfModelExporter.BuildGlbBytes(document);
        }, exportForFile: (document, cancellationToken) =>
        {
            fileCalls++;
            return GltfModelExporter.BuildExportGlbBytes(document, cancellationToken);
        });
        var browser = prepared.GetGlb(token);
        var browserGraph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(browser.Glb));
        Assert.NotNull(browserGraph.Extras?["multitoolSceneSource"]);
        Assert.Null(SinglePrimitive(browserGraph).GetVertexAccessor("JOINTS_1"));
        Assert.Null(SinglePrimitive(browserGraph).GetVertexAccessor("WEIGHTS_1"));
        var file = prepared.GetExportGlb(token);
        AssertCompleteFileBindings(ModelRoot.ParseGLB(Assert.IsType<byte[]>(file.Glb)), complete[0]);
        var saved = GltfModelExporter.Save(source, output.Root, "complete", token);
        AssertCompleteFileBindings(ModelRoot.ParseGLB(File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath))), complete[0]);
        AssertCompleteNativeBindings(source, influenceCount);
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(file.Glb, prepared.GetExportGlb(token).Glb);
        Assert.NotSame(browser.Glb, file.Glb);
        Assert.Same(source, prepared.Document);
        Assert.Equal(1, browserCalls);
        Assert.Equal(1, fileCalls);
        Assert.Equal(1, browser.Triangles);
        Assert.Equal(browser.Triangles, prepared.Triangles);
        Assert.Equal(1, file.Triangles);
        Assert.Equal(1, saved.Triangles);
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(vertices, primitive.Vertices);
        Assert.Equal(indices, primitive.Indices);
        Assert.Equal(bindings, primitive.VertexSkin);
        for (var vertex = 0; vertex < bindings.Length; vertex++)
        {
            Assert.Same(bindings[vertex].AllInfluences, primitive.VertexSkin![vertex].AllInfluences);
            Assert.Equal(complete[vertex], primitive.VertexSkin![vertex].AllInfluences);
        }
        Assert.Equal(palette, source.Skins[0].JointNodeIndices);
        Assert.Equal(inverseBinds, source.Skins[0].InverseBindMatrices);
        Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
    }

    /// <summary>Canceled projection leaves source bindings and previously prepared browser and file caches unchanged.</summary>
    [Fact]
    public void CanceledProjectionDoesNotMutateSourceOrCaches()
    {
        var token = TestContext.Current.CancellationToken;
        var source = AuthoredSlots(ModelSourceKind.Granny1);
        var primitive = source.Meshes[0].Primitives[0];
        var bindings = primitive.VertexSkin!.ToArray();
        var complete = bindings.Select(static binding => binding.AllInfluences!.ToArray()).ToArray();
        var prepared = new ModelPreviewPreparation(source, 1);
        var browser = prepared.GetGlb(token);
        var file = prepared.GetExportGlb(token);
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweExportSkinProjection.Prepare(source, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.Throws<OperationCanceledException>(() => prepared.GetGlb(canceled));
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(canceled));
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(file.Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(bindings, primitive.VertexSkin);
        for (var vertex = 0; vertex < bindings.Length; vertex++)
            Assert.Equal(complete[vertex], primitive.VertexSkin![vertex].AllInfluences);
        AssertCompleteNativeBindings(source, 5);
    }

    /// <summary>Creates valid complete bindings with deliberately different unordered, repeated and out-of-range legacy slots.</summary>
    /// <param name="kind">Generic identifies the frozen oracle; explicit game kinds select shared export.</param>
    /// <returns>One triangle whose complete binding remains valid for native adaptation.</returns>
    private static LegacyModelDocument AuthoredSlots(ModelSourceKind kind)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(kind, 5, false);
        var primitive = source.Meshes[0].Primitives[0];
        var complete = primitive.VertexSkin![0].AllInfluences;
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin =
            [
                new ModelVertexSkin(new Vector4(3, 1, 0, 2), new Vector4(.125f, .5f, .25f, .125f)) { AllInfluences = complete },
                new ModelVertexSkin(new Vector4(2, 0, 2, 1), new Vector4(.125f, .25f, .375f, .25f)) { AllInfluences = complete },
                new ModelVertexSkin(new Vector4(-1, 99, 2.9f, 1), new Vector4(.125f, .25f, .125f, .5f)) { AllInfluences = complete }
            ]
        };
        return source;
    }

    /// <summary>Uses one complete five-influence mesh with a legacy sixth-joint slot and two differently sized palettes.</summary>
    /// <param name="kind">The export route used by the fixture.</param>
    /// <returns>Two mesh instances with valid complete bindings and different browser clamping requirements.</returns>
    private static LegacyModelDocument InstancedSkin(ModelSourceKind kind)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(kind, 5, false);
        var primitive = source.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(new Vector4(5, 4, 1, 0), new Vector4(.5f, .25f, .125f, .125f))
        { AllInfluences = primitive.VertexSkin![0].AllInfluences };
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [binding, binding, binding]
        };
        source.Nodes.Add(new ModelNode { Name = "joint-extra" });
        source.Nodes[0].ChildNodeIndices.Add(source.Nodes.Count - 1);
        source.Skins.Add(new ModelSkin
        {
            Name = "skin-wide",
            SkeletonRootNodeIndex = 0,
            JointNodeIndices = [.. source.Skins[0].JointNodeIndices, source.Nodes.Count - 1],
            InverseBindMatrices = [.. source.Skins[0].InverseBindMatrices, Matrix4x4.Identity]
        });
        source.Nodes.Add(new ModelNode { Name = "mesh-wide", MeshIndex = 0, SkinIndex = 1 });
        source.Nodes[0].ChildNodeIndices.Add(source.Nodes.Count - 1);
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Attaches one complete skinned and morphed mesh both to a skin and to an ordinary rigid node.</summary>
    /// <param name="kind">The production export route.</param>
    /// <returns>A mesh whose browser representation differs for its two attachments.</returns>
    private static LegacyModelDocument MixedMorphSkin(ModelSourceKind kind)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(kind, 5, false);
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = primitive.VertexSkin,
            MorphTargets = [Enumerable.Repeat(new Vector3(0, 2, 0), primitive.Vertices.Length).ToArray()]
        };
        source.Animation = new ModelMorphAnimation("morph", MorphFrameTimes);
        source.Nodes.Add(new ModelNode { Name = "mesh-rigid", MeshIndex = 0 });
        source.Nodes[0].ChildNodeIndices.Add(source.Nodes.Count - 1);
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Creates a matrix clip whose name collides with morph data present only on a skinned attachment.</summary>
    /// <param name="kind">The legacy or shared production route.</param>
    /// <returns>A complete source accepted by indexed native export and rejected by the legacy name policy.</returns>
    private static LegacyModelDocument MatrixMorphCollision(ModelSourceKind kind)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(kind, 5, true);
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = primitive.VertexSkin,
            MorphTargets = [Enumerable.Repeat(Vector3.UnitY, primitive.Vertices.Length).ToArray()]
        };
        source.Animation = new ModelMorphAnimation("move", MorphFrameTimes);
        return source;
    }

    /// <summary>Reads the frozen Generic oracle or encodes the current browser GLB through production.</summary>
    /// <param name="source">The completed test model.</param>
    /// <returns>The emitted graph.</returns>
    private static ModelRoot Export(LegacyModelDocument source) =>
        ModelRoot.ParseGLB(source.SourceKind == ModelSourceKind.Generic
            ? LegacyGltfBaseline.Read(source, false)
            : ExportActual(source));

    /// <summary>Calls production directly, including failure cases that must never be substituted with a baseline.</summary>
    /// <param name="source">The unchanged prepared model.</param>
    /// <returns>The emitted browser GLB bytes.</returns>
    private static byte[] ExportActual(LegacyModelDocument source) =>
        Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes);

    /// <summary>Checks and retrieves the fixture's only mesh primitive.</summary>
    /// <param name="graph">A single-triangle exported graph.</param>
    /// <returns>The only encoded primitive.</returns>
    private static MeshPrimitive SinglePrimitive(ModelRoot graph) => Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);

    /// <summary>Compares all emitted vertex slots, including order and zero padding, with the legacy writer.</summary>
    /// <param name="expected">The retained toolkit writer's primitive.</param>
    /// <param name="actual">The shared writer's browser primitive.</param>
    private static void AssertProjectionEqual(MeshPrimitive expected, MeshPrimitive actual)
    {
        Assert.Equal(expected.GetVertexAccessor("POSITION").AsVector3Array(), actual.GetVertexAccessor("POSITION").AsVector3Array());
        Assert.Equal(expected.GetVertexAccessor("JOINTS_0").AsVector4Array(), actual.GetVertexAccessor("JOINTS_0").AsVector4Array());
        Assert.Equal(expected.GetVertexAccessor("WEIGHTS_0").AsVector4Array(), actual.GetVertexAccessor("WEIGHTS_0").AsVector4Array());
        Assert.Null(actual.GetVertexAccessor("JOINTS_1"));
        Assert.Null(actual.GetVertexAccessor("WEIGHTS_1"));
    }

    /// <summary>Reads the first vertex's total weight assigned to one palette index.</summary>
    /// <param name="primitive">The emitted browser primitive.</param>
    /// <param name="joint">The palette index to inspect.</param>
    /// <returns>The weight of every slot addressing that joint.</returns>
    private static float Contribution(MeshPrimitive primitive, int joint)
    {
        var joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array()[0];
        var weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array()[0];
        var result = 0f;
        for (var slot = 0; slot < 4; slot++)
            if ((int)joints[slot] == joint) result += weights[slot];
        return result;
    }

    /// <summary>Checks that direct native admission still receives every positive source influence.</summary>
    /// <param name="source">The retained source model after browser projection.</param>
    /// <param name="count">The expected complete stride.</param>
    private static void AssertCompleteNativeBindings(LegacyModelDocument source, int count)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var native, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.NotNull(native);
        var actual = Assert.Single(Assert.Single(native.Meshes).Primitives).SkinInfluences!;
        Assert.Equal(count, actual.InfluencesPerVertex);
        var bindings = source.Meshes[0].Primitives[0].VertexSkin!;
        for (var vertex = 0; vertex < bindings.Count; vertex++)
        {
            var expected = bindings[vertex].AllInfluences!;
            for (var slot = 0; slot < count; slot++)
            {
                Assert.Equal(expected[slot].JointIndex, actual.JointIndices[vertex * count + slot]);
                Assert.Equal(expected[slot].Weight, actual.Weights[vertex * count + slot]);
            }
        }
    }

    /// <summary>Checks generated and CLI GLBs against the complete authored binding instead of the browser slots.</summary>
    /// <param name="graph">The emitted file graph.</param>
    /// <param name="expected">All source influences shared by the fixture's vertices.</param>
    private static void AssertCompleteFileBindings(ModelRoot graph, IReadOnlyList<ModelVertexInfluence> expected)
    {
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        var primitive = SinglePrimitive(graph);
        for (var influence = 0; influence < expected.Count; influence++)
        {
            var set = influence / 4;
            var slot = influence % 4;
            var joints = primitive.GetVertexAccessor("JOINTS_" + set).AsVector4Array();
            var weights = primitive.GetVertexAccessor("WEIGHTS_" + set).AsVector4Array();
            for (var vertex = 0; vertex < joints.Count; vertex++)
            {
                Assert.Equal(expected[influence].JointIndex, joints[vertex][slot]);
                Assert.Equal(expected[influence].Weight, weights[vertex][slot]);
            }
        }
    }
}

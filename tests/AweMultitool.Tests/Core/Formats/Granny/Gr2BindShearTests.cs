using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original GR2 bind shear through reflected object reading, exact native deformation and projected legacy export.</summary>
public sealed class Gr2BindShearTests
{
    private static readonly Matrix4x4 BindShear = new(1, 2, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly Matrix4x4 BindInverse = new(1, -2, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly Matrix4x4 SingularBind = new(1, 2, 0, 0, .5f, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly float[] SampleTimes = [0, .5f, 1, 2, 0];
    private static readonly Vector3[] RestPoints = [Vector3.Zero, Vector3.UnitX, -Vector3.UnitZ];

    /// <summary>Skinned and rigid-bone instances retain exact inverse binds and parent-shear motion while legacy files keep their old projection.</summary>
    /// <param name="skinned">Whether the actual reflected vertex layout contains a skin binding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParsedBindShearPreservesNativeRestAndAnimationWithCompatibleLegacyExport(bool skinned)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        // The skinned case rebuilds an inconsistent stored identity; the rigid case retains the authored exact inverse.
        var source = Build(Gr2BindShearFixture.Create(skinned, skinned ? Matrix4x4.Identity : BindInverse));
        var skin = Assert.Single(source.Skins);
        var parentMatrixIndex = skin.JointNodeIndices[0];
        var meshNode = Assert.Single(source.Nodes, static node => node.MeshIndex is not null);
        Assert.Equal(BindShear, source.Nodes[parentMatrixIndex].Transform);
        Assert.Equal(Matrix4x4.Identity, source.Nodes[parentMatrixIndex].LegacyExportTransform);
        Assert.All(skin.InverseBindMatrices, inverse => Assert.Equal(BindInverse, inverse));
        Assert.All(Assert.IsType<Matrix4x4[]>(skin.LegacyExportInverseBindMatrices), inverse => Assert.Equal(Matrix4x4.Identity, inverse));
        Assert.Equal(skinned ? Matrix4x4.Identity : BindInverse, meshNode.Transform);
        Assert.Equal(skinned ? (Matrix4x4?)null : Matrix4x4.Identity, meshNode.LegacyExportTransform);
        Assert.Empty(source.NativePreviewLimitations);
        var transforms = source.Nodes.Select(static node => node.Transform).ToArray();
        var inverses = skin.InverseBindMatrices.ToArray();
        var native = Native(source);
        AssertPose(native, null, projected: false);
        foreach (var time in SampleTimes) AssertPose(native, time, projected: false);

        var browser = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, browser.Triangles);
        AssertLegacy(source, Assert.IsType<byte[]>(browser.GlbBytes), parentMatrixIndex, skinned);
        var saved = GltfModelExporter.Save(source, output.Root, "legacy-bind", token);
        Assert.Equal(1, saved.Triangles);
        var legacyBytes = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);
        AssertLegacy(source, legacyBytes, parentMatrixIndex, skinned);

        var generated = new ModelPreviewPreparation(source, 1).GetExportGlb(token);
        Assert.Equal(1, generated.Triangles);
        var exactBytes = Assert.IsType<byte[]>(generated.Glb);
        Assert.NotNull(ModelRoot.ParseGLB(exactBytes).Extras?["multitoolNodeMatrices"]);
        var reopened = Reopen(source, exactBytes);
        Assert.Equal(BindShear, reopened.Nodes[parentMatrixIndex].LocalTransform);
        if (skinned) Assert.Equal(inverses, Assert.Single(reopened.Skins).InverseBindMatrices);
        AssertPose(reopened, null, projected: false);
        foreach (var time in SampleTimes) AssertPose(reopened, time, projected: false);
        Assert.Equal(transforms, source.Nodes.Select(static node => node.Transform));
        Assert.Equal(inverses, skin.InverseBindMatrices);
        Assert.Equal(BindShear, source.Nodes[parentMatrixIndex].Transform);
    }

    /// <summary>The authored stored-inverse acceptance tolerance is evaluated against exact and projected worlds independently.</summary>
    [Fact]
    public void AcceptedExactStoredInverseIsNotReplacedByLegacyReconstruction()
    {
        var stored = BindInverse;
        stored.M41 = .0001f;
        var tree = Gr2BindShearFixture.Create(skinned: true, stored);

        var source = Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(tree, "stored-bind",
            cancellationToken: TestContext.Current.CancellationToken));

        var skin = Assert.Single(source.Skins);
        Assert.All(skin.InverseBindMatrices, inverse => Assert.Equal(stored, inverse));
        Assert.All(Assert.IsType<Matrix4x4[]>(skin.LegacyExportInverseBindMatrices), inverse => Assert.Equal(Matrix4x4.Identity, inverse));
        Assert.Equal(BindShear, source.Nodes[skin.JointNodeIndices[0]].Transform);
        Assert.Equal(Matrix4x4.Identity, source.Nodes[skin.JointNodeIndices[0]].LegacyExportTransform);
    }

    /// <summary>Static placement shear survives native admission and generated files while historical exports keep their projection.</summary>
    [Fact]
    public async Task PlacementShearIsExactWithSeparateLegacyProjection()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var tree = Gr2BindShearFixture.Create(skinned: true, BindInverse, shearedPlacement: true);
        var source = Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(tree, "placement-shear",
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(source.NativePreviewLimitations);
        var placement = Assert.Single(source.Nodes, static node => node.Name == "bind-shear");
        Assert.Equal(BindShear, placement.Transform);
        Assert.Equal(Matrix4x4.Identity, placement.LegacyExportTransform);
        var native = Native(source);
        var extras = JsonNode.Parse(Assert.IsType<string>(source.ExtrasJson))!;
        var entry = Assert.Single(extras["aweGrannyPlacementCompatibility"]!["nodes"]!.AsArray())!;
        Assert.Equal(source.Nodes.IndexOf(placement), entry["node"]!.GetValue<int>());
        Assert.Equal(16, entry["source"]!.AsArray().Count);
        Assert.Equal(16, entry["projected"]!.AsArray().Count);
        Assert.Equal(2, entry["source"]![1]!.GetValue<float>());
        Assert.Equal(0, entry["projected"]![1]!.GetValue<float>());
        var browser = Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes);
        var saved = GltfModelExporter.Save(source, output.Root, "placement-legacy", token);
        var file = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);
        foreach (var bytes in new[] { browser, file })
        {
            var metadata = ModelRoot.ParseGLB(bytes).Extras!;
            Assert.True(JsonNode.DeepEquals(extras["aweGrannyPlacementCompatibility"], metadata["aweGrannyPlacementCompatibility"]));
            Assert.NotNull(metadata["aweGrannyBindCompatibility"]);
            AssertPose(Reopen(source, bytes), null, projected: true);
        }
        var generated = new ModelPreviewPreparation(source, 1).GetExportGlb(token);
        foreach (var scene in new[] { native, Reopen(source, Assert.IsType<byte[]>(generated.Glb)) })
        {
            var evaluator = new ScenePoseEvaluator(scene, token);
            var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
            evaluator.EvaluateRest(pose, token);
            var positions = pose.GetWorldPositions(0).ToArray();
            Assert.True(Vector3.Distance(Vector3.Zero, positions[0]) < .0001f);
            Assert.True(Vector3.Distance(new Vector3(1, 0, -2), positions[1]) < .0001f);
            Assert.True(Vector3.Distance(new Vector3(0, 0, -1), positions[2]) < .0001f);
        }
        Assert.Equal(BindShear, placement.Transform);
    }

    /// <summary>A singular original bind retains its explicitly projected historical exports and cannot claim native source fidelity.</summary>
    [Fact]
    public async Task SingularOriginalBindRetainsLegacyExportAndRefusesNativeAdmission()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Build(Gr2BindShearFixture.Create(skinned: true, Matrix4x4.Identity, singularBind: true));
        var skin = Assert.Single(source.Skins);
        var parentMatrixIndex = skin.JointNodeIndices[0];
        Assert.False(Gr2ModelBuilder.TryResolveInverseBind(SingularBind, Matrix4x4.Identity, out _));
        Assert.Equal(SingularBind, source.Nodes[parentMatrixIndex].Transform);
        Assert.All(skin.InverseBindMatrices, inverse => Assert.Equal(Matrix4x4.Identity, inverse));
        Assert.True(source.RequiresLegacyBindExport);
        var limitation = Assert.Single(source.NativePreviewLimitations);
        Assert.Contains("no usable affine inverse", limitation, StringComparison.Ordinal);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out var reason, token));
        Assert.Contains(limitation, reason!, StringComparison.Ordinal);
        var extras = JsonNode.Parse(Assert.IsType<string>(source.ExtrasJson))!;
        var unresolved = extras["aweGrannyUnresolvedBind"]!;
        Assert.Equal(1, unresolved["version"]!.GetValue<int>());
        var entries = unresolved["nodes"]!.AsArray();
        Assert.Equal(2, entries.Count);
        var parent = Assert.Single(entries, entry => entry!["node"]!.GetValue<int>() == parentMatrixIndex)!;
        Assert.Equal(0, parent["bone"]!.GetValue<int>());
        Assert.Equal("Bone_00", parent["name"]!.GetValue<string>());
        Assert.Equal(2, parent["sourceWorld"]![1]!.GetValue<float>());
        Assert.Equal(.5f, parent["sourceWorld"]![4]!.GetValue<float>());
        Assert.Equal(0, parent["projectedWorld"]![1]!.GetValue<float>());
        Assert.Equal(0, parent["projectedInverse"]![1]!.GetValue<float>());

        var browser = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, browser.Triangles);
        var saved = GltfModelExporter.Save(source, output.Root, "singular-bind-legacy", token);
        Assert.Equal(1, saved.Triangles);
        var file = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);
        var generated = new ModelPreviewPreparation(source, 1).GetExportGlb(token);
        Assert.Equal(1, generated.Triangles);
        foreach (var bytes in new[] { Assert.IsType<byte[]>(browser.GlbBytes), file, Assert.IsType<byte[]>(generated.Glb) })
        {
            AssertLegacy(source, bytes, parentMatrixIndex, skinned: true);
            Assert.True(JsonNode.DeepEquals(unresolved, ModelRoot.ParseGLB(bytes).Extras!["aweGrannyUnresolvedBind"]));
        }
        Assert.Equal(SingularBind, source.Nodes[parentMatrixIndex].Transform);
        Assert.True(source.RequiresLegacyBindExport);
        Assert.Equal(limitation, Assert.Single(source.NativePreviewLimitations));
    }

    /// <summary>Runs both production reflected readers using the existing two-clip animation fixture.</summary>
    /// <param name="modelTree">The independently constructed GR2 model objects.</param>
    /// <returns>The builder's exact source model with child animation tracks.</returns>
    private static LegacyModelDocument Build(Gr2TypeTree modelTree)
    {
        var animationTree = Gr2TypeTree.Parse(Gr2Container.Parse(Gr2MultiClipFixture.Create(), "bind-animation.gr2"));
        return Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(modelTree, animationTree, "bind-shear",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Requires native admission of the full original bind matrices.</summary>
    /// <param name="source">The actual GR2 builder output.</param>
    /// <returns>The owned canonical native scene.</returns>
    private static ModelDocument Native(LegacyModelDocument source)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return Assert.IsType<ModelDocument>(scene);
    }

    /// <summary>Checks the old projected matrix graph and its independently different child motion.</summary>
    /// <param name="source">The unchanged exact source model.</param>
    /// <param name="bytes">Actual browser or CLI export bytes.</param>
    /// <param name="parentMatrixIndex">The original parent scale/shear node.</param>
    /// <param name="skinned">Whether an encoded skin is attached to the mesh.</param>
    private static void AssertLegacy(LegacyModelDocument source, byte[] bytes, int parentMatrixIndex, bool skinned)
    {
        var graph = ModelRoot.ParseGLB(bytes);
        var matrixNode = Assert.Single(graph.LogicalNodes, node => node.Name == source.Nodes[parentMatrixIndex].Name);
        Assert.Equal(Matrix4x4.Identity, matrixNode.LocalMatrix);
        var projection = graph.Extras!["aweGrannyBindCompatibility"]!;
        Assert.Equal("diagonal-scale-bind", projection["policy"]!.GetValue<string>());
        var parent = Assert.Single(projection["nodes"]!.AsArray(), entry => entry!["node"]!.GetValue<int>() == parentMatrixIndex)!;
        Assert.Equal(2, parent["source"]![1]!.GetValue<float>());
        Assert.Equal(0, parent["projected"]![1]!.GetValue<float>());
        if (skinned) Assert.All(Assert.Single(graph.LogicalSkins).InverseBindMatrices, inverse => Assert.Equal(Matrix4x4.Identity, inverse));
        Assert.Null(graph.Extras?["multitoolNodeMatrices"]);
        var reopened = Reopen(source, bytes);
        AssertPose(reopened, null, projected: true);
        AssertPose(reopened, 1, projected: true);
    }

    /// <summary>Reopens encoded bytes through actual native GLB preparation.</summary>
    /// <param name="source">The identity of the original model.</param>
    /// <param name="bytes">The exported bytes.</param>
    /// <returns>The admitted native scene, including exact metadata when present.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Checks all triangle vertices after the known Y-up conversion and an independent child translation.</summary>
    /// <param name="scene">The canonical source, generated exact file or projected legacy file.</param>
    /// <param name="time">The first clip's absolute time, or null for rest pose.</param>
    /// <param name="projected">Whether the historical bind projection intentionally removes parent shear.</param>
    private static void AssertPose(ModelDocument scene, float? time, bool projected)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (time is { } seconds) evaluator.EvaluateClip(pose, 0, seconds, token);
        else evaluator.EvaluateRest(pose, token);
        Assert.Single(pose.Instances);
        var positions = pose.GetWorldPositions(0).Span;
        var translation = Vector3.Zero;
        if (time is { } sample)
            translation = new Vector3(20 * sample, 0, projected ? 0 : -40 * sample);
        Assert.Equal(RestPoints.Length, positions.Length);
        for (var vertex = 0; vertex < positions.Length; vertex++)
            Assert.True(Vector3.Distance(RestPoints[vertex] + translation, positions[vertex]) < .0001f);
    }
}

using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks ASE pilot routing, exact morph identity and preservation of native fallback families.</summary>
public sealed class AseNeutralSceneAdapterTests
{
    private static readonly float[] FastTimes = [0, 1];
    private static readonly float[] SlowTimes = [0, 5];
    /// <summary>Duplicate labels and reused meshes retain independent explicitly authored timing and all instances.</summary>
    [Fact]
    public void DuplicateNamesAndMeshInstancesKeepExactMorphDomains()
    {
        var document = Fixture();
        Assert.True(AseNeutralSceneAdapter.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken), reason);
        Assert.Equal("fixture:ase", scene.SourceIdentity);
        Assert.Equal(5f, Assert.Single(scene.Animations).DurationSeconds);
        var graph = SceneGltfBuilder.Build(scene, GltfExportIntent.Viewer, TestContext.Current.CancellationToken);
        var encoded = ModelRoot.ParseGLB(GltfExporter.Encode(graph, TestContext.Current.CancellationToken));
        Assert.Equal(3, encoded.LogicalAnimations[0].Channels.Count);
        Assert.Equal(FastTimes, encoded.LogicalAnimations[0].FindMorphChannel(encoded.LogicalNodes[0])
            .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(SlowTimes, encoded.LogicalAnimations[0].FindMorphChannel(encoded.LogicalNodes[1])
            .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.Same(encoded.LogicalMeshes[0], encoded.LogicalNodes[2].Mesh);
        Assert.Equal(FastTimes, encoded.LogicalAnimations[0].FindMorphChannel(encoded.LogicalNodes[2])
            .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(EncodingType.UNSIGNED_BYTE, encoded.LogicalMeshes[0].Primitives[0].GetVertexAccessor("COLOR_0").Encoding);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.Equal(3, triangles);
        Assert.Equal("ASE", ModelRoot.ParseGLB(bytes!).Extras!["multitoolSceneSource"]!["format"]!.GetValue<string>());
    }

    /// <summary>Unsupported native semantics are reported explicitly without flattening or linearizing them.</summary>
    [Theory]
    [InlineData("matrix")]
    [InlineData("additive")]
    [InlineData("missing-times")]
    [InlineData("descending-times")]
    [InlineData("sky")]
    public void UnsupportedCapabilitiesKeepTheirNativePath(string capability)
    {
        var document = Fixture();
        switch (capability)
        {
            case "matrix":
                document.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "native" });
                break;
            case "additive": document.Materials[0].AlphaMode = ModelAlphaMode.Add; break;
            case "missing-times": document.Meshes[0].FrameTimes = null; break;
            case "descending-times": document.Meshes[0].FrameTimes = new[] { 1f, 0f }; break;
            case "sky": document.Nodes.Add(new ModelNode { Name = "native", Sky = true }); break;
        }
        Assert.False(AseNeutralSceneAdapter.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Coincident ASE times select the last authored pose without dropping targets or source timing.</summary>
    [Fact]
    public void CoincidentTimesRetainEveryTargetAndNativeLastPosePlayback()
    {
        var document = Fixture();
        var mesh = document.Meshes[0];
        mesh.FrameTimes = [0, 0, 1];
        var primitive = mesh.Primitives[0];
        mesh.Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Indices = primitive.Indices,
            Vertices = primitive.Vertices,
            MorphTargets = [.. primitive.MorphTargets, new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY }]
        };
        Assert.True(AseNeutralSceneAdapter.TryAdapt(document, out var source, out var reason,
            TestContext.Current.CancellationToken), reason);
        var restored = ModelRoot.ParseGLB(GltfExporter.Encode(SceneGltfBuilder.Build(source,
            GltfExportIntent.Viewer, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken));
        var meshOutput = restored.LogicalMeshes[0];
        Assert.Equal(2, meshOutput.Primitives[0].MorphTargetsCount);
        var timing = meshOutput.Extras!["aweAsePoseTiming"]!;
        Assert.Equal("last-authored-pose", timing["coincidentKeyPolicy"]!.GetValue<string>());
        Assert.Equal(mesh.FrameTimes, timing["sourcePoseTimes"]!.AsArray().Select(static value => value!.GetValue<float>()));
        var sampler = restored.LogicalAnimations[0].FindMorphChannel(restored.LogicalNodes[0]).GetMorphSampler();
        Assert.Equal(FastTimes, sampler.GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(1, sampler.CreateCurveSampler().GetPoint(0)[0]);
        Assert.Equal(0, sampler.CreateCurveSampler().GetPoint(0)[1]);
        Assert.Equal(0.5f, sampler.CreateCurveSampler().GetPoint(0.5f)[0]);
        Assert.Equal(0.5f, sampler.CreateCurveSampler().GetPoint(0.5f)[1]);
        Assert.Equal(1, sampler.CreateCurveSampler().GetPoint(1)[1]);
    }

    /// <summary>Source buffers remain independent after adaptation, and cancellation is honored even for unsupported input.</summary>
    [Fact]
    public void AdaptationOwnsBuffersAndObservesCancellation()
    {
        var document = Fixture();
        Assert.True(AseNeutralSceneAdapter.TryAdapt(document, out var scene, out _, TestContext.Current.CancellationToken));
        document.Meshes[0].Primitives[0].Vertices[0] = new ModelVertex(new Vector3(99), Vector3.UnitZ, Vector4.One, Vector2.Zero);
        Assert.Equal(Vector3.Zero, scene.Meshes[0].Primitives[0].Vertices[0].Position);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => AseNeutralSceneAdapter.TryAdapt(
            new LegacyModelDocument { Name = "generic" }, out _, out _, cancellation.Token));
    }

    /// <summary>A class-table basename is retained as native metadata but cannot masquerade as an exact file identity.</summary>
    [Fact]
    public void TextParsingDoesNotInferAnIdentityFromItsBasename()
    {
        var parsed = AseParser.Parse("*3DSMAX_ASCIIEXPORT 200", "label", "same.ASE");
        Assert.Equal("same.ASE", parsed.SourceFile);
        Assert.Null(parsed.SourceIdentity);
        Assert.Null(AseSceneBuilder.Build(parsed, cancellationToken: TestContext.Current.CancellationToken).SourceIdentity);
    }

    /// <summary>Builds explicit normalized ASE geometry with repeated names and mesh-local timing.</summary>
    private static LegacyModelDocument Fixture()
    {
        var document = new LegacyModelDocument { Name = "same", SourceKind = ModelSourceKind.Ase, SourceIdentity = "fixture:ase" };
        document.Materials.Add(new RenderMaterial { Name = "plain" });
        for (var mesh = 0; mesh < 2; mesh++)
        {
            var modelMesh = new ModelMesh { Name = "same", FrameTimes = new[] { 0f, mesh == 0 ? 1f : 5f } };
            modelMesh.Primitives.Add(new ModelPrimitive
            {
                Name = "same",
                MaterialIndex = 0,
                Indices = [0, 1, 2],
                Vertices =
                [
                    new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                    new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                    new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
                ],
                MorphTargets = [new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ }]
            });
            document.Meshes.Add(modelMesh);
            document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = mesh });
        }
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        var scene = new ModelScene { Name = "same" };
        scene.RootNodeIndices.AddRange([0, 1, 2]);
        document.Scenes.Add(scene);
        document.RecomputeTriangleCount();
        return document;
    }
}

using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks export-only admission of explicitly resolved historical Granny bind projections.</summary>
public sealed class GrannyProjectedBindExportTests
{
    private const string RootLimitation =
        "A Granny root placement has no usable affine correction; only its historical projected animation can be exported.";

    /// <summary>Actual reflected GR2 input retains its source rejection while projected browser and file output use Shared.</summary>
    [Fact]
    public async Task ResolvedBindUsesSharedWriterWithoutChangingNativeSource()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Source();
        var nodes = source.Nodes.ToArray();
        var skins = source.Skins.ToArray();
        var limitations = source.NativePreviewLimitations.ToArray();
        var extras = source.ExtrasJson;
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
        var projected = GrannyBindCompatibility.Prepare(source, token);
        Assert.Empty(projected.NativePreviewLimitations);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(projected, out _, out var reason, token), reason);
        var prepared = new ModelPreviewPreparation(source, 1);
        var browser = prepared.GetGlb(token);
        var saved = GltfModelExporter.Save(source, output.Root, "cli", token);
        var generated = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "gui"), token);
        foreach (var bytes in new[] { Assert.IsType<byte[]>(browser.Glb),
                     await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token),
                     await File.ReadAllBytesAsync(Assert.IsType<string>(generated.OutputPath), token) })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
            Assert.NotNull(graph.Extras?["aweGrannyBindCompatibility"]);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(extras!)!["aweGrannyUnresolvedBind"],
                graph.Extras?["aweGrannyUnresolvedBind"]));
            var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
            Assert.Null(reopened.NativeUnsupportedReason);
            Assert.IsType<ModelDocument>(reopened.SharedScene);
        }
        Assert.Equal(1, browser.Triangles);
        Assert.Equal(1, saved.Triangles);
        Assert.Equal(1, generated.Triangles);
        Assert.Equal(nodes, source.Nodes);
        Assert.Equal(skins, source.Skins);
        Assert.Equal(extras, source.ExtrasJson);
        Assert.Equal(limitations, source.NativePreviewLimitations);
        Assert.True(source.RequiresLegacyBindExport);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Projected binds no longer force complete generated and CLI files through the four-slot legacy writer.</summary>
    [Fact]
    public async Task ProjectedBindRetainsCompleteFileInfluences()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Source();
        AddCompleteInfluences(source);
        var primitive = source.Meshes[0].Primitives[0];
        var bindings = primitive.VertexSkin;
        var influences = bindings![0].AllInfluences!.ToArray();
        var prepared = new ModelPreviewPreparation(source, 1);
        var browser = prepared.GetGlb(token);
        Assert.Null(Assert.Single(Assert.Single(ModelRoot.ParseGLB(browser.Glb!).LogicalMeshes).Primitives)
            .GetVertexAccessor("JOINTS_1"));
        var generated = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "gui-complete"), token);
        var cli = GltfModelExporter.Save(source, output.Root, "cli-complete", token);
        foreach (var path in new[] { generated.OutputPath!, cli.OutputPath! })
        {
            var graph = ModelRoot.ParseGLB(await File.ReadAllBytesAsync(path, token));
            Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
            var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
            Assert.Equal(new Vector4(4, 0, 0, 0), encoded.GetVertexAccessor("JOINTS_1").AsVector4Array()[0]);
            Assert.Equal(new Vector4(.2f, 0, 0, 0), encoded.GetVertexAccessor("WEIGHTS_1").AsVector4Array()[0]);
            Assert.Equal(new Vector4(.2f), encoded.GetVertexAccessor("WEIGHTS_0").AsVector4Array()[0]);
        }
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(bindings, primitive.VertexSkin);
        Assert.All(bindings, binding => Assert.Equal(influences, binding.AllInfluences));
        Assert.Single(source.NativePreviewLimitations);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Resolving a bind cannot erase other unsupported deformation or root-placement requirements.</summary>
    /// <param name="limitation">An independent capability gap that the bind projection does not resolve.</param>
    [Theory]
    [InlineData(RootLimitation)]
    [InlineData("Granny 1 varying degree-2 scale/shear curve at node 4 is unsupported.")]
    public void OtherNativeLimitationsRemain(string limitation)
    {
        var source = Source();
        source.NativePreviewLimitations.Add(limitation);
        var projected = GrannyBindCompatibility.Prepare(source, TestContext.Current.CancellationToken);
        Assert.Equal(limitation, Assert.Single(projected.NativePreviewLimitations));
        Assert.Equal(2, source.NativePreviewLimitations.Count);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(projected, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Contains(limitation, reason);
    }

    /// <summary>Unknown, incomplete or inconsistent provenance never authorizes removing a native limitation.</summary>
    /// <param name="damage">The part of the producer's recorded bind evidence invalidated by the fixture.</param>
    [Theory]
    [InlineData("revision")]
    [InlineData("missing-world")]
    [InlineData("wrong-inverse")]
    [InlineData("wrong-joint")]
    [InlineData("unchanged-path")]
    [InlineData("wrong-transform")]
    public void IncompleteProjectionEvidenceKeepsLimitation(string damage)
    {
        var source = Source();
        var metadata = JsonNode.Parse(source.ExtrasJson!)!;
        var record = metadata["aweGrannyUnresolvedBind"]!;
        var first = record["nodes"]![0]!;
        switch (damage)
        {
            case "revision": record["version"] = 2; break;
            case "missing-world": first.AsObject().Remove("projectedWorld"); break;
            case "wrong-inverse": first["projectedInverse"]![0] = 2; break;
            case "wrong-joint": first["node"] = source.Nodes.Count; break;
            case "unchanged-path":
            case "wrong-transform":
                var index = first["node"]!.GetValue<int>();
                var original = source.Nodes[index];
                var unchanged = new ModelNode
                {
                    Name = original.Name,
                    Transform = original.Transform,
                    LegacyExportTransform = damage == "unchanged-path" ? original.Transform : Matrix4x4.CreateScale(2)
                };
                unchanged.ChildNodeIndices.AddRange(original.ChildNodeIndices);
                source.Nodes[index] = unchanged;
                break;
        }
        source.ExtrasJson = SceneJson.Serialize(metadata);
        var projected = GrannyBindCompatibility.Prepare(source, TestContext.Current.CancellationToken);
        Assert.Equal(source.NativePreviewLimitations, projected.NativePreviewLimitations);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(projected, out _, out _, TestContext.Current.CancellationToken));
    }

    /// <summary>Deferred historical root failures and cancellation still terminate projection before publishing an export snapshot.</summary>
    [Fact]
    public void RootFailureAndCancellationRemainExplicit()
    {
        var source = Source();
        const string failure = "The historical root projection cannot retain this source matrix.";
        source.SkeletalAnimations[0].LegacyExportError = failure;
        var error = Assert.Throws<InvalidDataException>(() => GrannyBindCompatibility.Prepare(source,
            TestContext.Current.CancellationToken));
        Assert.Equal(failure, error.Message);
        Assert.Throws<OperationCanceledException>(() => GrannyBindCompatibility.Prepare(source,
            new CancellationToken(canceled: true)));
        Assert.Single(source.NativePreviewLimitations);
    }

    /// <summary>Builds actual reflected reader output with a singular parent bind and the existing child-animation fixture.</summary>
    /// <returns>The unmodified source model, including recorded unresolved binds and explicit historical overrides.</returns>
    private static LegacyModelDocument Source()
    {
        var model = Gr2BindShearFixture.Create(skinned: true, Matrix4x4.Identity, singularBind: true);
        var animation = Gr2TypeTree.Parse(Gr2Container.Parse(Gr2MultiClipFixture.Create(), "projected-bind-animation.gr2"));
        return Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(model, animation, "projected-bind",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Extends the parsed fixture with five positive influences while retaining the original unresolved parent and child binds.</summary>
    /// <param name="source">The privately owned fixture being extended before preview preparation.</param>
    private static void AddCompleteInfluences(LegacyModelDocument source)
    {
        var skin = Assert.Single(source.Skins);
        var joints = skin.JointNodeIndices.ToList();
        var inverseBinds = skin.InverseBindMatrices.ToList();
        for (var index = 0; index < 3; index++)
        {
            joints.Add(source.Nodes.Count);
            source.Nodes[skin.SkeletonRootNodeIndex!.Value].ChildNodeIndices.Add(source.Nodes.Count);
            source.Nodes.Add(new ModelNode { Name = "extra-joint-" + index });
            inverseBinds.Add(Matrix4x4.Identity);
        }
        source.Skins[0] = new ModelSkin
        {
            Name = skin.Name,
            JointNodeIndices = joints.ToArray(),
            InverseBindMatrices = inverseBinds.ToArray(),
            SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex
        };
        var primitive = source.Meshes[0].Primitives[0];
        var binding = primitive.VertexSkin![0] with
        {
            AllInfluences = Enumerable.Range(0, 5).Select(static index => new ModelVertexInfluence(index, .2f)).ToArray()
        };
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [binding, binding, binding]
        };
    }
}

using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks native parent arithmetic at the consumer's node-copy boundaries.</summary>
public sealed class GrannyWorldCompositionCopyTests
{
    /// <summary>Matrix-target decoration preserves the imported arithmetic and every evaluated matrix.</summary>
    [Fact]
    public void MatrixTargetImportRetainsNativeWorldComposition()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(NativeLegacyGlbFixture.MatrixAnimation(),
            out var original, out var reason, token), reason);
        var basis = Assert.IsType<ModelDocument>(original);
        var nodes = basis.Nodes.ToArray();
        var target = nodes[1];
        nodes[1] = new SceneNode(target.Name, target.LocalTransform, target.Children)
            { WorldComposition = SceneWorldComposition.Granny1Pc53 };
        var source = new ModelDocument(basis.SourceFormat, basis.Name, basis.Scenes, nodes, basis.Meshes,
            basis.Materials, basis.Images, basis.Samplers, basis.Animations, skins: basis.Skins);
        var bytes = GltfExporter.Encode(SceneGltfBuilder.Build(source, GltfExportIntent.Viewer, token), token);
        var originalBytes = bytes.ToArray();
        var imported = SceneGlbImporter.Read(bytes, "native matrix", cancellationToken: token);
        Assert.Equal(SceneWorldComposition.Granny1Pc53, imported.Nodes[1].WorldComposition);

        var restored = AweGlbMetadataAdapter.Apply(imported, bytes, token);

        Assert.NotSame(imported.Nodes[1], restored.Nodes[1]);
        Assert.Equal(SceneWorldComposition.Granny1Pc53, restored.Nodes[1].WorldComposition);
        Assert.Null(restored.Nodes[1].LocalTrs);
        Assert.Equal(imported.Nodes[1].LocalTransform, restored.Nodes[1].LocalTransform);
        Assert.Equal(originalBytes, bytes);
        var expectedEvaluator = new ScenePoseEvaluator(source, token);
        var actualEvaluator = new ScenePoseEvaluator(restored, token);
        var expected = expectedEvaluator.CreateWorkspace(0, token);
        var actual = actualEvaluator.CreateWorkspace(0, token);
        for (var clip = 0; clip < source.Animations.Count; clip++)
        {
            foreach (var seconds in new[] { 0f, .5f, 1.75f, .5f })
            {
                expectedEvaluator.EvaluateClip(expected, clip, seconds, token);
                actualEvaluator.EvaluateClip(actual, clip, seconds, token);
                Assert.Equal(expected.WorldMatrices.ToArray(), actual.WorldMatrices.ToArray());
            }
        }
    }

    /// <summary>Removing a repeated child edge preserves each node's explicit arithmetic and transform representation.</summary>
    /// <param name="matrix">Whether the changed node contains a raw affine matrix instead of authored TRS.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedEdgeUnionRetainsNativeWorldComposition(bool matrix)
    {
        var token = TestContext.Current.CancellationToken;
        var trs = new SceneTrs(new Vector3(2, 3, 4), Quaternion.Identity, new Vector3(-2, 3, 4));
        var changed = matrix
            ? new SceneNode("second", trs.ToMatrix(), [2]) { WorldComposition = SceneWorldComposition.Granny1Pc53 }
            : new SceneNode("second", trs, [2]) { WorldComposition = SceneWorldComposition.Granny1Pc53 };
        var source = new ModelDocument("fixture", "overlapping scenes",
            [new SceneDefinition("first", [0]), new SceneDefinition("second", [1])],
            [new SceneNode("first", Matrix4x4.Identity, [2]), changed,
                new SceneNode("shared child", Matrix4x4.Identity)], []);

        var result = AweExportSceneUnion.Prepare(source, false, token);

        Assert.NotSame(changed, result.Nodes[1]);
        Assert.Equal(SceneWorldComposition.Granny1Pc53, result.Nodes[1].WorldComposition);
        Assert.Equal(changed.LocalTrs, result.Nodes[1].LocalTrs);
        Assert.Equal(changed.LocalTransform, result.Nodes[1].LocalTransform);
        Assert.Empty(result.Nodes[1].Children);
        Assert.Equal([2], changed.Children);
        Assert.Same(source.Nodes[0], result.Nodes[0]);
        Assert.Equal([0, 1], Assert.Single(result.Scenes).RootNodeIndices);
        SceneValidation.ValidatePose(result, token);
    }
}

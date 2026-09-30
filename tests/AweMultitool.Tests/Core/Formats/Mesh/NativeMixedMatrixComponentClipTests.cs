using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks separate matrix and component clips targeting the same exact node through actual GLB preparation.</summary>
public sealed class NativeMixedMatrixComponentClipTests
{
    /// <summary>A matrix clip cannot erase another clip's base components, including omitted glTF identity defaults.</summary>
    /// <param name="identity">Whether the authored base components are exactly the standard format defaults.</param>
    /// <param name="aweAliases">Whether output also contains AWE's generated matrix compatibility aliases.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void SameNodeRetainsComponentsAcrossIndependentMatrixClips(bool identity, bool aweAliases)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Source(identity, token);
        var bytes = aweAliases
            ? Assert.IsType<byte[]>(ModelPreviewPreparation.FromScene(source, 1, token).GetGlb(token).Glb)
            : GltfExporter.Encode(SceneGltfBuilder.Build(source, GltfExportIntent.Viewer, token), token);
        var originalBytes = bytes.ToArray();

        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        var restored = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(source.Nodes[1].LocalTrs, restored.Nodes[1].LocalTrs);
        Assert.Equal(SceneWorldComposition.Granny1Pc53, restored.Nodes[1].WorldComposition);
        Assert.Equal(source.Animations.Select(static clip => clip.Name),
            restored.Animations.Select(static clip => clip.Name));
        Assert.Equal(1, Assert.Single(restored.Animations[0].MatrixTracks).NodeIndex);
        Assert.Equal(1, Assert.Single(restored.Animations[1].MatrixTracks).NodeIndex);
        Assert.Equal(1, Assert.Single(restored.Animations[2].TransformTracks).NodeIndex);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(originalBytes, bytes);

        var expectedEvaluator = new ScenePoseEvaluator(source, token);
        var actualEvaluator = new ScenePoseEvaluator(restored, token);
        var expected = expectedEvaluator.CreateWorkspace(0, token);
        var actual = actualEvaluator.CreateWorkspace(0, token);
        foreach (var clip in new[] { 2, 0, 1, 2 })
        {
            foreach (var seconds in new[] { 0f, .5f, 1.75f, .5f })
            {
                expectedEvaluator.EvaluateClip(expected, clip, seconds, token);
                actualEvaluator.EvaluateClip(actual, clip, seconds, token);
                Assert.Equal(expected.WorldMatrices.ToArray(), actual.WorldMatrices.ToArray());
                Assert.Equal(expected.GetWorldPositions(0).ToArray(), actual.GetWorldPositions(0).ToArray());
            }
        }
    }

    /// <summary>Adds a partial component clip to the existing actual skin and matrix fixture without altering its matrix keys.</summary>
    /// <param name="identity">Whether the target's authored components use identity defaults.</param>
    /// <param name="token">Cancellation during source normalization.</param>
    /// <returns>A prepared scene with one exact node independently driven by both channel representations.</returns>
    private static ModelDocument Source(bool identity, CancellationToken token)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(NativeLegacyGlbFixture.MatrixAnimation(),
            out var original, out var reason, token), reason);
        var basis = Assert.IsType<ModelDocument>(original);
        var components = identity
            ? new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One)
            : new SceneTrs(new Vector3(5, 6, 7), new Quaternion(0, 0, 1, 0), new Vector3(2, 3, 4));
        var nodes = basis.Nodes.ToArray();
        nodes[1] = new SceneNode(nodes[1].Name, components, nodes[1].Children)
            { WorldComposition = SceneWorldComposition.Granny1Pc53 };
        var start = components.Translation;
        var clips = basis.Animations.ToList();
        clips.Add(new SceneAnimation("component", [], transformTracks:
            [new SceneTransformTrack(1, SceneTransformProperty.Translation, [0, 2],
                [start.X, start.Y, start.Z, start.X + 4, start.Y + 4, start.Z + 4])], durationSeconds: 2));
        return new ModelDocument(basis.SourceFormat, basis.Name, basis.Scenes, nodes, basis.Meshes,
            basis.Materials, basis.Images, basis.Samplers, clips, skins: basis.Skins,
            sourceIdentity: "fixture:mixed-matrix-components");
    }
}

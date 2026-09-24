using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared viewer-format GLBs at AWE's actual native preparation and original-export boundary.</summary>
public sealed class NativeSharedGlbPresentationTests
{
    private static readonly float[] PoseTimes = [0f, .25f, 1f, 1.75f, 2f, .25f];
    /// <summary>The shared producer's typed effects and presentation clock survive the consumer's legacy adapter unchanged.</summary>
    [Fact]
    public void SharedEffectsReachNativePreparationWithoutReencoding()
    {
        var token = TestContext.Current.CancellationToken;
        var original = Adapt(NativeLegacyGlbFixture.Effects(), token);
        var bytes = Encode(original, token);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "shared effects", "fixture:shared-effects", token);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(original.Nodes.Count, scene.Nodes.Count);
        Assert.Equal("fixture:shared-effects", scene.SourceIdentity);
        Assert.Equal(1f, Assert.Single(scene.Animations).DurationSeconds);
        for (var index = 0; index < scene.Nodes.Count; index++)
        {
            var expected = original.Nodes[index].Presentation;
            var actual = scene.Nodes[index].Presentation;
            Assert.Equal(expected?.IsSky ?? false, actual?.IsSky ?? false);
            Assert.Equal(expected?.Billboard ?? SceneBillboardMode.None, actual?.Billboard ?? SceneBillboardMode.None);
            Assert.Equal(expected?.Flipbook?.GroupIdentity, actual?.Flipbook?.GroupIdentity);
            Assert.Equal(expected?.Flipbook?.FrameIndex, actual?.Flipbook?.FrameIndex);
            Assert.Equal(expected?.Flipbook?.FrameCount, actual?.Flipbook?.FrameCount);
            Assert.Equal(expected?.Flipbook?.PeriodSeconds, actual?.Flipbook?.PeriodSeconds);
            Assert.Equal(original.Nodes[index].LocalTransform, scene.Nodes[index].LocalTransform);
            Assert.Equal(original.Nodes[index].MeshIndex, scene.Nodes[index].MeshIndex);
            Assert.Equal("same", scene.Nodes[index].Name);
        }
        Assert.Equal(SceneAlphaMode.Additive, scene.Materials[1].AlphaMode);
        Assert.Equal(SceneAlphaMode.Additive, scene.Materials[2].AlphaMode);
    }

    /// <summary>Equal clip names remain separate source slots with complete skin deformation and matrix endpoint behavior.</summary>
    [Fact]
    public void SharedMixedClipsKeepSourceOrderAndSkinnedPoses()
    {
        var token = TestContext.Current.CancellationToken;
        var original = Adapt(NativeLegacyGlbFixture.MatrixAnimation(), token);
        var clips = new List<SceneAnimation>
        {
            new("same", [], transformTracks: original.Animations[0].TransformTracks, durationSeconds: 1)
        };
        clips.AddRange(original.Animations.Select(static clip => new SceneAnimation("same", clip.MorphTracks,
            clip.ExtrasJson, clip.TransformTracks, clip.MatrixTracks, clip.DurationSeconds)));
        var source = new ModelDocument(original.SourceFormat, original.Name, original.Scenes, original.Nodes,
            original.Meshes, original.Materials, original.Images, original.Samplers, clips, original.DefaultSceneIndex,
            original.SourceIdentity, original.ExtrasJson, original.Skins, original.Diagnostics);
        var bytes = Encode(source, token);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "shared matrices", "fixture:shared-matrices", token);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(3, actual.Animations.Count);
        Assert.All(actual.Animations, static clip => Assert.Equal("same", clip.Name));
        Assert.Empty(actual.Animations[0].MatrixTracks);
        Assert.Single(actual.Animations[1].TransformTracks);
        Assert.Empty(actual.Animations[2].TransformTracks);
        var expectedEvaluator = new ScenePoseEvaluator(source, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(0, token);
        var actualPose = actualEvaluator.CreateWorkspace(0, token);
        for (var clip = 0; clip < clips.Count; clip++)
        {
            Assert.Equal(clips[clip].DurationSeconds, actual.Animations[clip].DurationSeconds);
            foreach (var seconds in PoseTimes)
            {
                expectedEvaluator.EvaluateClip(expectedPose, clip, seconds, token);
                actualEvaluator.EvaluateClip(actualPose, clip, seconds, token);
                var expected = expectedPose.GetWorldPositions(0).ToArray();
                var positions = actualPose.GetWorldPositions(0).ToArray();
                Assert.Equal(expected.Length, positions.Length);
                for (var vertex = 0; vertex < expected.Length; vertex++)
                    Assert.True(Vector3.Distance(expected[vertex], positions[vertex]) < .0001f);
            }
        }
    }

    /// <summary>Provides the same bounded production-export fixture for the actual application's Models check.</summary>
    /// <param name="cancellationToken">Cancellation during normalization and shared export.</param>
    /// <returns>Fresh viewer GLB bytes with two authored flipbook frames.</returns>
    internal static byte[] EffectsGlb(CancellationToken cancellationToken) =>
        Encode(Adapt(NativeLegacyGlbFixture.Effects(), cancellationToken), cancellationToken);

    /// <summary>Reuses AWE's existing normalized source adapter as the independent expected presentation.</summary>
    private static ModelDocument Adapt(LegacyModelDocument source, CancellationToken token)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var scene, out var reason, token), reason);
        return scene!;
    }

    /// <summary>Uses the shared exporter directly instead of AWE's separate historical writer.</summary>
    private static byte[] Encode(ModelDocument source, CancellationToken token) =>
        GltfExporter.Encode(SceneGltfBuilder.Build(source, GltfExportIntent.Viewer, token), token);
}

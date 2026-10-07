// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks capture's production source preparation against native Levels and established web/state compatibility.</summary>
public sealed class LevelCapturePreparationTests(TestPaths paths)
{
    /// <summary>Fresh native and layered captures own Shared source data, while web and older state replay retain legacy indices.</summary>
    /// <param name="native">Whether the command attempts native capture.</param>
    /// <param name="copied">Whether the request carries a copied camera state.</param>
    /// <param name="layered">Whether that state explicitly identifies the composed animation layout.</param>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void CapturePreparationPreservesGeometryAndCompatibleSourceIdentities(bool native, bool copied, bool layered)
    {
        using var fixture = new OmtThumbnailFixture();
        var path = Path.Combine(fixture.Root, "fixture.omt");
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        File.WriteAllBytes(path, bytes);
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSky = false, IncludeSprites = false, IncludeCollision = true };
        var original = LevelAssembler.Build(path, options, token);
        var state = copied ? State(layered) : null;
        var stateJson = state is null ? null : SceneCaptureStateJson.ToJson(state);
        var result = LevelPreviewBuilder.PrepareCapture(path, null, options, native, state, token);
        Assert.Equal(original.EntityCount, result.EntityCount);
        Assert.Equal(original.MeshCount, result.MeshCount);
        Assert.Equal(original.Scenario, result.Scenario);
        Assert.Equal(original.SkyContainer, result.SkyContainer);
        Assert.Equal(original.Warnings, result.Warnings);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(original.Document, out var expected, out var reason, token), reason);
        var expectedScene = Assert.IsType<ModelDocument>(expected);
        ModelDocument scene;
        if (native && (!copied || layered))
        {
            scene = Assert.IsType<ModelDocument>(result.Preparation.SharedScene);
            Assert.Null(result.Preparation.Document);
            Assert.NotNull(result.Composition);
            Assert.Same(scene, result.Timeline!.Document);
            Assert.NotEmpty(scene.NativeStates);
        }
        else
        {
            var legacy = Assert.IsType<LegacyModelDocument>(result.Preparation.Document);
            Assert.Null(result.Preparation.SharedScene);
            Assert.Null(result.Timeline);
            Assert.Equal(original.Document.Nodes.Select(node => (node.Name, node.MeshIndex, node.Transform)),
                legacy.Nodes.Select(node => (node.Name, node.MeshIndex, node.Transform)));
            Assert.Equal(original.Document.Scenes[0].RootNodeIndices, legacy.Scenes[0].RootNodeIndices);
            Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(legacy, out var adapted, out reason, token), reason);
            scene = Assert.IsType<ModelDocument>(adapted);
        }
        Assert.Equal(RestPositions(expectedScene, token), RestPositions(scene, token));
        Assert.Equal(stateJson, state is null ? null : SceneCaptureStateJson.ToJson(state));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(exclusive.CanWrite);
        File.Delete(path);
        Assert.Equal(RestPositions(expectedScene, token), RestPositions(scene, token));
        Assert.NotNull(result.Preparation.GetGlb(token).Glb);
    }

    /// <summary>Fresh captures sample every verified placed idle at the same absolute times as native Levels.</summary>
    [CorpusFact]
    public void FreshNativeCaptureMatchesEveryPlacedIdleInNegatronLevel()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs. Negatron is not staged.");
        var path = build.File("omt/level3c.omt");
        Assert.SkipUnless(path is not null, "The level with placed Granny actors is not staged.");
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSprites = false, IncludeSky = false };
        var viewer = LevelPreviewBuilder.PrepareComposed(path, null, null, options, cancellationToken: token);
        var capture = LevelPreviewBuilder.PrepareCapture(path, null, options, true, null, token);
        var scene = Assert.IsType<ModelDocument>(capture.Preparation.SharedScene);
        var viewerScene = Assert.IsType<ModelDocument>(viewer.Preparation.SharedScene);
        Assert.NotEmpty(scene.Animations);
        Assert.Equal(viewerScene.Animations.Select(clip => (clip.Name, clip.DurationSeconds)),
            scene.Animations.Select(clip => (clip.Name, clip.DurationSeconds)));
        Assert.Equal(viewerScene.Skins.Count, scene.Skins.Count);
        Assert.Equal(viewerScene.SourceIdentity, scene.SourceIdentity);
        Assert.Equal(viewer.EntityCount, capture.EntityCount);
        Assert.Empty(capture.Warnings);
        var viewerEvaluator = new ScenePoseEvaluator(viewerScene, token);
        var viewerPose = viewerEvaluator.CreateWorkspace(viewerScene.DefaultSceneIndex, token);
        var captureEvaluator = new ScenePoseEvaluator(scene, token);
        var capturePose = captureEvaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        var expectedLayers = new SceneAnimationLayer[viewer.Timeline!.Clips.Count];
        Matrix4x4[]? initial = null;
        var loopTime = scene.Animations.Max(clip => clip.DurationSeconds ?? 0) + .25;
        foreach (var (seconds, verifyMotion) in new[] { (0d, false), (.5, true), (loopTime, false) })
        {
            viewer.Timeline.Sample(seconds, expectedLayers, token);
            var captureLayers = CaptureAnimationPolicy.CreateLayers(scene, seconds, token);
            Assert.Equal(expectedLayers, captureLayers);
            Assert.Equal(Enumerable.Range(0, scene.Animations.Count), captureLayers.Select(layer => layer.ClipIndex));
            viewerEvaluator.EvaluateLayers(viewerPose, expectedLayers, seconds, token);
            captureEvaluator.EvaluateLayers(capturePose, captureLayers, seconds, token);
            Assert.Equal(viewerPose.WorldMatrices.ToArray(), capturePose.WorldMatrices.ToArray());
            for (var index = 0; index < capturePose.Instances.Count; index++)
                Assert.Equal(viewerPose.GetWorldPositions(index).ToArray(), capturePose.GetWorldPositions(index).ToArray());
            if (initial is null) initial = capturePose.WorldMatrices.ToArray();
            else if (verifyMotion)
                Assert.Contains(scene.Skins.SelectMany(skin => skin.JointNodeIndices),
                    node => initial[node] != capturePose.WorldMatrices.Span[node]);
        }

        var web = LevelPreviewBuilder.PrepareCapture(path, null, options, false, null, token);
        var legacyReplay = LevelPreviewBuilder.PrepareCapture(path, null, options, true, State(false), token);
        Assert.Empty(Assert.IsType<LegacyModelDocument>(web.Preparation.Document).SkeletalAnimations);
        Assert.Empty(Assert.IsType<LegacyModelDocument>(legacyReplay.Preparation.Document).SkeletalAnimations);
    }

    /// <summary>Creates an explicit rest capture, retaining the distinction between absent and empty animation layers.</summary>
    /// <param name="layered">Whether the state identifies composed source indices with explicit rest layers.</param>
    /// <returns>A complete source-independent camera and time snapshot.</returns>
    private static SceneCaptureState State(bool layered) => new(0, 320, 200,
        new CameraPose(new Vector3(1, 2, 3), Vector3.UnitZ, Vector3.UnitY), CameraLens.Orthographic(8, .25f, 300),
        new Vector3(.1f), Vector3.UnitY, Vector3.One, .5f, false, null, 0, 2.75,
        animationLayers: layered ? [] : null);

    /// <summary>Compares the drawn source geometry independently of legacy or composed resource numbering.</summary>
    /// <param name="scene">The complete prepared source.</param>
    /// <param name="token">The current test lifetime.</param>
    /// <returns>Sorted world positions for every instantiated primitive.</returns>
    private static Vector3[] RestPositions(ModelDocument scene, CancellationToken token)
    {
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        return Enumerable.Range(0, pose.Instances.Count).SelectMany(index => pose.GetWorldPositions(index).ToArray())
            .OrderBy(point => point.X).ThenBy(point => point.Y).ThenBy(point => point.Z).ToArray();
    }
}

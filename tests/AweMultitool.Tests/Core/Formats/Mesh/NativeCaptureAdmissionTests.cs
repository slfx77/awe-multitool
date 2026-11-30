using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Protects capture-specific animation admission and framing without reducing interactive viewer capabilities.</summary>
public sealed class NativeCaptureAdmissionTests
{
    /// <summary>Copying one native clip or rest does not ask incompatible unused clips to blend together.</summary>
    /// <param name="clipIndex">The selected matrix clip, component clip, or rest pose.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    public void SelectedViewportStateIgnoresUnusedCrossClipBlendConflicts(int? clipIndex)
    {
        var document = Fixture(1);
        document.Nodes[0] = new ModelNode
        {
            Name = "world",
            MeshIndex = 0,
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One)
        };
        var components = new ModelSkeletalAnimation { Name = "translation", Duration = 2 };
        components.Tracks.Add(new ModelBoneTrack(0, [0, 2], [Vector3.Zero, new Vector3(10, 0, 0)], null, null));
        document.SkeletalAnimations.Add(components);
        var token = TestContext.Current.CancellationToken;
        Assert.False(NativeCaptureAdmission.TryAdapt(document, out _, out var blendFailure, token));
        Assert.NotNull(blendFailure);
        var state = CaptureState(0, clipIndex);
        Assert.True(NativeCaptureAdmission.TryAdapt(document, state, out var scene, out var reason, token), reason);
        Assert.Equal(2, scene.Animations.Count);
        Assert.Null(NativeCaptureAdmission.ValidateState(scene, state));
    }

    /// <summary>Copied scene and animation indices are checked against the actual reconstructed source.</summary>
    [Fact]
    public void CopiedStateRejectsMissingSourceIdentities()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.False(NativeCaptureAdmission.TryAdapt(Fixture(1), CaptureState(1, null), out _, out var sceneError, token));
        Assert.Contains("scene index 1", sceneError);
        Assert.False(NativeCaptureAdmission.TryAdapt(Fixture(1), CaptureState(0, 1), out _, out var clipError, token));
        Assert.Contains("clip index 1", clipError);
        Assert.Contains("--animation", clipError);
    }

    /// <summary>Layered replay checks every original clip before native resources are acquired and retains the explicit sampled pose.</summary>
    [Fact]
    public void CopiedLayeredStateChecksEveryOriginalClipBeforeRendering()
    {
        var token = TestContext.Current.CancellationToken;
        var document = Fixture(2);
        var state = CaptureState(0, null, [new(0, .5f, .25f), new(1, 1.5f, .75f)]);
        Assert.True(NativeCaptureAdmission.TryAdapt(document, state, out var scene, out var reason, token), reason);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, cancellationToken: token);
        evaluator.EvaluateLayers(pose, state.AnimationLayers!, state.PresentationTimeSeconds, token);
        Assert.Equal(state.AnimationLayers, pose.AnimationLayers);
        Assert.Equal(new Vector3(50.5f, 0, 0), pose.GetWorldPositions(0).Span[1]);

        var stale = CaptureState(0, null, [new(0, .5f), new(2, 1.5f)]);
        Assert.False(NativeCaptureAdmission.TryAdapt(document, stale, out _, out var error, token));
        Assert.Contains("animation layer 1", error);
        Assert.Contains("clip index 2", error);
        Assert.Contains("scenario", error);
        Assert.Null(NativeCaptureAdmission.ValidateState(scene, CaptureState(0, null, [])));
    }

    /// <summary>Explicit viewport replay keeps the selected authored roots while automatic capture retains its union fallback.</summary>
    [Fact]
    public void CopiedStateSelectsOriginalSceneWithoutChangingAutomaticCapturePolicy()
    {
        var document = Fixture(1);
        document.Nodes.Add(new ModelNode
        {
            Name = "alternate",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(20, 0, 0)
        });
        document.Scenes.Add(new ModelScene { Name = "world", RootNodeIndices = { 1 } });
        var token = TestContext.Current.CancellationToken;
        Assert.False(NativeCaptureAdmission.TryAdapt(document, out _, out var automaticReason, token));
        Assert.NotNull(automaticReason);

        var state = CaptureState(1, 0);
        Assert.True(NativeCaptureAdmission.TryAdapt(document, state, out var scene, out var reason, token), reason);
        Assert.Equal(2, scene.Scenes.Count);
        Assert.Equal(0, scene.DefaultSceneIndex);
        Assert.Equal(0, Assert.Single(scene.Scenes[0].RootNodeIndices));
        Assert.Equal(1, Assert.Single(scene.Scenes[1].RootNodeIndices));
        Assert.Null(NativeCaptureAdmission.ValidateState(scene, state));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(state.SceneIndex, cancellationToken: token);
        evaluator.EvaluateClip(pose, state.ClipIndex!.Value, state.ClipTimeSeconds, token);
        var bounds = new CaptureSceneBounds(scene, state.SceneIndex, token).Measure(pose, token);
        Assert.NotNull(bounds);
        Assert.Equal(new Vector3(20, 0, 0), bounds.Minimum);
        Assert.Equal(new Vector3(21, 1, 0), bounds.Maximum);
    }

    /// <summary>Copied state cannot use drawable sibling roots to admit an empty scene.</summary>
    [Fact]
    public void CopiedStateChecksRequestedGeometryInsteadOfDefaultScene()
    {
        var document = Fixture(0);
        document.Scenes.Insert(0, new ModelScene { Name = "empty" });
        var token = TestContext.Current.CancellationToken;
        Assert.False(NativeCaptureAdmission.TryAdapt(document, CaptureState(0, null), out _, out var reason, token));
        Assert.Contains("geometry", reason);
        Assert.True(NativeCaptureAdmission.TryAdapt(document, CaptureState(1, null), out var scene, out reason, token), reason);
        Assert.Empty(scene.Scenes[0].RootNodeIndices);
        Assert.Equal(0, Assert.Single(scene.Scenes[1].RootNodeIndices));
    }

    /// <summary>A static scene or a single clip preserves the existing native path.</summary>
    /// <param name="clipCount">The number of independently authored clips.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void StaticAndSingleClipCapturesRemainAdmitted(int clipCount)
    {
        Assert.True(NativeCaptureAdmission.TryAdapt(Fixture(clipCount), out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal(clipCount, scene.Animations.Count);
    }

    /// <summary>Capture retains simultaneous clips and samples their shared blend without affecting interactive selection.</summary>
    [Fact]
    public void MultipleClipsUseTheSharedCaptureBlend()
    {
        var document = Fixture(2);
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var interactive, out var reason, token), reason);
        Assert.Equal(2, interactive.Animations.Count);
        Assert.True(NativeCaptureAdmission.TryAdapt(document, out var capture, out reason, token), reason);
        Assert.Equal(2, capture.Animations.Count);
        var evaluator = new ScenePoseEvaluator(capture, token);
        var pose = evaluator.CreateWorkspace(0, cancellationToken: token);
        evaluator.EvaluateLayers(pose, CaptureAnimationPolicy.CreateLayers(capture, 1, token), 1, token);
        Assert.True(pose.IsLayeredPose);
        Assert.Equal(2, pose.AnimationLayers.Count);
        Assert.Equal(new Vector3(100, 0, 0), pose.GetWorldPositions(0).Span[1]);
    }

    /// <summary>Capture retains distant sprites and hidden flipbook members while inherited sky remains excluded.</summary>
    [Fact]
    public void CaptureBoundsIncludeSpritesAndEveryFlipbookFrameWithoutChangingGuiBounds()
    {
        var document = Fixture(0);
        document.Nodes.Add(new ModelNode
        {
            Name = "sprite",
            MeshIndex = 0,
            Billboard = ModelBillboard.Axial,
            Transform = Matrix4x4.CreateTranslation(20, 0, 0)
        });
        for (var frame = 0; frame < 2; frame++)
            document.Nodes.Add(new ModelNode
            {
                Name = "frame",
                MeshIndex = 0,
                Flipbook = new ModelFlipbook(7, frame, 2, 100),
                Transform = Matrix4x4.CreateTranslation(40 * (frame + 1), 0, 0)
            });
        document.Nodes.Add(new ModelNode { Name = "sky parent", Sky = true, ChildNodeIndices = { 5 } });
        document.Nodes.Add(new ModelNode
        {
            Name = "sky geometry",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(1000, 0, 0)
        });
        document.Scenes[0].RootNodeIndices.AddRange([1, 2, 3, 4]);

        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeCaptureAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, token);
        evaluator.EvaluateClip(pose, 0, 0, token);
        var bounds = new CaptureSceneBounds(scene, 0, token).Measure(pose, token);
        Assert.NotNull(bounds);
        Assert.Equal(Vector3.Zero, bounds.Minimum);
        Assert.Equal(new Vector3(81, 1, 0), bounds.Maximum);
        Assert.Equal(new Vector3(1, 1, 0), NativeModelPreviewAdmission.Measure(scene, token).Maximum);
    }

    /// <summary>Bounds follow animated geometry, while a copied camera keeps the lens established at load time.</summary>
    [Fact]
    public void ExplicitCameraRetainsRestClippingWhileAutomaticCameraUsesTheSampledGeometry()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeCaptureAdmission.TryAdapt(Fixture(1), out var scene, out var reason, token), reason);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, token);
        var boundsPolicy = new CaptureSceneBounds(scene, 0, token);
        evaluator.EvaluateRest(pose, token);
        var restBounds = boundsPolicy.Measure(pose, token);
        var explicitFrame = CaptureCameraPolicy.Explicit(0, 0, -10, 180, 0, 50, restBounds, 1);
        evaluator.EvaluateClip(pose, 0, 1, token);
        var animatedBounds = boundsPolicy.Measure(pose, token);
        Assert.NotNull(animatedBounds);
        Assert.Equal(new Vector3(100, 100, 0), animatedBounds.Maximum);
        var automaticFrame = CaptureCameraPolicy.Framed(animatedBounds, false, 1);
        Assert.Equal((float)(restBounds!.Radius * 100), explicitFrame.Lens.Far);
        Assert.Equal((float)(animatedBounds.Radius * 100), automaticFrame.Lens.Far);
        Assert.True(automaticFrame.Lens.Far > explicitFrame.Lens.Far * 90);
    }

    /// <summary>Creates frameable OMT geometry with complete independent matrix clips.</summary>
    /// <param name="clipCount">The number of clips to construct.</param>
    /// <returns>A model accepted by the ordinary native preview adapter.</returns>
    private static LegacyModelDocument Fixture(int clipCount)
    {
        var document = new LegacyModelDocument { Name = "capture fixture", SourceKind = ModelSourceKind.Omt };
        document.Materials.Add(new RenderMaterial { Name = "unlit", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "face",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "world", MeshIndex = 0 });
        document.Scenes.Add(new ModelScene { Name = "world", RootNodeIndices = { 0 } });
        for (var clipIndex = 0; clipIndex < clipCount; clipIndex++)
        {
            var clip = new ModelSkeletalAnimation { Name = "motion", Duration = 2 };
            clip.MatrixTracks.Add(new ModelMatrixTrack(0, [0, 1, 2],
                [Matrix4x4.Identity, Matrix4x4.CreateScale(100), Matrix4x4.Identity], ModelKeyframeInterpolation.Linear));
            document.SkeletalAnimations.Add(clip);
        }
        return document;
    }

    /// <summary>Creates a valid copied camera carrying the selected source identities.</summary>
    /// <param name="sceneIndex">The original scene index being checked.</param>
    /// <param name="clipIndex">The selected clip, or null for authored rest.</param>
    /// <param name="layers">Explicit sampled layers, or null for the original single-clip state.</param>
    /// <returns>A portable native capture specification.</returns>
    private static SceneCaptureState CaptureState(int sceneIndex, int? clipIndex,
        IReadOnlyList<SceneAnimationLayer>? layers = null) => new(sceneIndex, 320, 200,
        CameraPose.LookAt(new Vector3(0, 0, -10), Vector3.Zero, Vector3.UnitY),
        CameraLens.Orthographic(8, 0.1f, 100), Vector3.Zero, Vector3.UnitY, Vector3.One, 1, false,
        clipIndex, clipIndex.HasValue ? 1 : 0, 7, animationLayers: layers);
}

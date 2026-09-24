// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks production model/thumbnail preparation against two existing Granny 2 source fixtures.</summary>
public sealed class Gr2ModelAppearanceCorpusTests(TestPaths paths)
{
    /// <summary>Explicit idle pairing retains authored pose and metadata with its managed embedded texture.</summary>
    [CorpusFact]
    public void BiologistPreviewAndThumbnailRetainIdlePoseAndEmbeddedTexture()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("Models/biologist/biologist_model.GR2");
        var animation = build.File("Models/biologist/biologist_idle1.GR2");
        Assert.SkipUnless(model is not null && animation is not null, "The biologist body and idle sources are not staged.");
        var token = TestContext.Current.CancellationToken;
        var textures = new GrannyTextureLibrary(build.InstalledDir);
        var legacy = Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(model, textures,
            animationPath: animation, cancellationToken: token));
        Assert.Equal(28, Assert.Single(legacy.SkeletalAnimations).Tracks.Count);
        Assert.Equal(33, Assert.Single(legacy.Skins).JointNodeIndices.Length);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(legacy, out var expected, out var reason, token), reason);
        var request = new ModelPreviewRequest(ModelSource.Granny2, model, "biologist", AnimationPath: animation);
        var preview = ModelPreviewBuilder.Prepare(request, cancellationToken: token);
        Assert.Null(preview.Document);
        var scene = Assert.IsType<ModelDocument>(preview.SharedScene);
        Assert.Equal(Path.GetFullPath(model), scene.SourceIdentity);
        Assert.Equal(Path.GetFullPath(animation), JsonNode.Parse(scene.ExtrasJson!)!["aweAnimationSource"]!.GetValue<string>());
        Assert.Equal(121, preview.Frames);
        Assert.Equal(legacy.TriangleCount, preview.Triangles);
        Assert.Equal(33, Assert.Single(scene.Skins).JointNodeIndices.Count);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(54, clip.TransformTracks.Count);
        Assert.Equal(28, clip.TransformTracks.Select(track => track.NodeIndex).Distinct().Count());
        var retainedRoles = scene.NativeStates.Where(state => state.Kind == "awt.gr2.appearance-container")
            .Select(state => JsonNode.Parse(state.PayloadJson)!["role"]!.GetValue<string>()).ToArray();
        Assert.Equal(["model", "animation"], retainedRoles);
        AssertBiologistTexture(scene);
        AssertImages(expected!, scene);
        AssertPoseReplay(expected!, scene);

        var thumbnail = ModelPreviewBuilder.PrepareThumbnail(request, build.InstalledDir, token);
        Assert.Null(thumbnail.Model.Document);
        var thumbnailAnimation = Assert.IsType<ModelThumbnailAnimation>(thumbnail.Animation);
        Assert.Equal(0, thumbnailAnimation.ClipIndex);
        Assert.Equal(1, thumbnailAnimation.ClipCount);
        Assert.Equal(clip.Name, thumbnailAnimation.Name);
        Assert.Null(thumbnail.IdleBinding);
        Assert.Equal(preview.Frames, thumbnail.Model.Frames);
        var thumbnailScene = Assert.IsType<ModelDocument>(thumbnail.Model.SharedScene);
        Assert.Equal(scene.SourceIdentity, thumbnailScene.SourceIdentity);
        AssertBiologistTexture(thumbnailScene);
        AssertPoseReplay(scene, thumbnailScene);
        var still = ModelPreviewBuilder.Prepare(request with { AnimationPath = null }, cancellationToken: token);
        var stillScene = Assert.IsType<ModelDocument>(still.SharedScene);
        Assert.Empty(stillScene.Animations);
        AssertBiologistTexture(stillScene);
    }

    /// <summary>A rigid attachment retains its bind cancellation and authored managed DXT image through production preparation.</summary>
    [CorpusFact]
    public void TrashcanPreviewRetainsRigidBindingAndTexture()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("scenes/L00_Minigames/Javver/models/trashcan_model.GR2");
        Assert.SkipUnless(model is not null, "The existing trashcan fixture is not staged.");
        var token = TestContext.Current.CancellationToken;
        var legacy = Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(model,
            new GrannyTextureLibrary(build.InstalledDir), cancellationToken: token));
        Assert.True(NativeModelPreviewAdmission.TryAdapt(legacy, out var expected, out var reason, token), reason);
        var preview = ModelPreviewBuilder.Prepare(new(ModelSource.Granny2, model, "trashcan"), cancellationToken: token);
        Assert.Null(preview.Document);
        var scene = Assert.IsType<ModelDocument>(preview.SharedScene);
        Assert.Equal(324, preview.Triangles);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(240, primitive.Vertices.Count);
        Assert.Null(primitive.SkinInfluences);
        // Existing Gr2ModelCorpusTests fixes this source at one 256-square managed DXT3 image.
        var image = Assert.Single(scene.Images);
        Assert.Equal("barreloNuts", image.Name);
        var material = Assert.Single(scene.Materials);
        Assert.Equal(0, primitive.MaterialIndex);
        Assert.Equal(0, Assert.IsType<SceneTextureBinding>(material.Texture).ImageIndex);
        Assert.DoesNotContain(scene.Diagnostics, diagnostic => diagnostic.Code == "granny.texture.unsupported-encoding");
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(image.CopyContent());
        Assert.Equal((256, 256), (pixels.Width, pixels.Height));
        AssertImages(expected!, scene);
        AssertPoseReplay(expected!, scene);
    }

    /// <summary>Requires the authored embedded texture instead of accepting empty-image appearance parity.</summary>
    /// <param name="scene">The production model, thumbnail or rest-pose result.</param>
    private static void AssertBiologistTexture(ModelDocument scene)
    {
        var image = Assert.Single(scene.Images);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(image.CopyContent());
        Assert.Equal((256, 256), (pixels.Width, pixels.Height));
        var material = Assert.Single(scene.Materials);
        Assert.Equal(0, Assert.IsType<SceneTextureBinding>(material.Texture).ImageIndex);
        Assert.Null(material.Source?.RequiredPreparation);
        Assert.Equal(Vector4.One, material.BaseColor);
        Assert.True(material.Unlit);
        Assert.Equal(SceneAlphaMode.Opaque, material.AlphaMode);
        Assert.DoesNotContain(scene.Diagnostics, diagnostic => diagnostic.Code == "granny.texture.unsupported-encoding");
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(ModelPreviewPreparation.FromScene(scene, 1, TestContext.Current.CancellationToken),
            out var admitted, out var sceneIndex, out var reason, TestContext.Current.CancellationToken), reason);
        Assert.Same(scene, admitted);
        Assert.Equal(scene.DefaultSceneIndex, sceneIndex);
    }

    /// <summary>Compares all prepared image bytes, lower mips and sampler policies without encoding another file.</summary>
    private static void AssertImages(ModelDocument expected, ModelDocument actual)
    {
        Assert.Equal(expected.Images.Count, actual.Images.Count);
        Assert.Equal(expected.Samplers, actual.Samplers);
        for (var index = 0; index < expected.Images.Count; index++)
        {
            Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());
            Assert.Equal(expected.Images[index].MipLevels.Count, actual.Images[index].MipLevels.Count);
        }
    }

    /// <summary>Checks complete deformed world geometry and replay using independent persistent pose workspaces.</summary>
    private static void AssertPoseReplay(ModelDocument expected, ModelDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        var beforeEvaluator = new ScenePoseEvaluator(expected, token);
        var afterEvaluator = new ScenePoseEvaluator(actual, token);
        var before = beforeEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var after = afterEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        foreach (var time in new[] { 0f, .5f, 1f, 0f })
        {
            if (expected.Animations.Count > 0)
            {
                beforeEvaluator.EvaluateClip(before, 0, time, token);
                afterEvaluator.EvaluateClip(after, 0, time, token);
            }
            else
            {
                beforeEvaluator.EvaluateRest(before, token);
                afterEvaluator.EvaluateRest(after, token);
            }
            Assert.Equal(before.Instances.Count, after.Instances.Count);
            for (var instance = 0; instance < before.Instances.Count; instance++)
            {
                var left = before.GetWorldPositions(instance).Span;
                var right = after.GetWorldPositions(instance).Span;
                Assert.Equal(left.Length, right.Length);
                for (var vertex = 0; vertex < left.Length; vertex++)
                    Assert.InRange(Vector3.Distance(left[vertex], right[vertex]), 0, .0001f);
            }
        }
    }
}

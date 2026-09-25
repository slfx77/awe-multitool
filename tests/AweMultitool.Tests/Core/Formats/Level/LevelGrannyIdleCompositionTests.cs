// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks registered character idles through the actual level preparation used by native Levels.</summary>
public sealed class LevelGrannyIdleCompositionTests(TestPaths paths)
{
    /// <summary>Placed actors retain their model art and indexed rig while joining the level's shared looping clock.</summary>
    [CorpusFact]
    public void NativeLevelPlaysVerifiedIdlesAndPreservesLegacyAssembly()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs. Negatron is not staged.");
        var path = build.File("omt/level3c.omt");
        Assert.SkipUnless(path is not null, "The sequel level with placed Granny actors is not staged.");
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSprites = false, IncludeSky = false };
        var prepared = LevelPreviewBuilder.PrepareComposed(path, null, null, options, cancellationToken: token);
        var scene = Assert.IsType<ModelDocument>(prepared.Preparation.SharedScene);
        Assert.Null(prepared.Preparation.Document);
        Assert.NotNull(prepared.Composition);
        var actors = prepared.Composition.Placements.Where(static placement =>
            placement.Placement.Model.SourceFormat == "Granny1").ToArray();
        Assert.NotEmpty(actors);
        var animatedActors = actors.Where(static placement => placement.Placement.Model.Animations.Count > 0).ToArray();
        Assert.NotEmpty(animatedActors);
        Assert.Empty(prepared.Warnings);
        var timeline = Assert.IsType<SceneAnimationTimeline>(prepared.Timeline);
        var layers = new SceneAnimationLayer[timeline.Clips.Count];
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        timeline.Sample(0, layers, token);
        evaluator.EvaluateLayers(pose, layers, 0, token);
        var initial = pose.WorldMatrices.ToArray();
        timeline.Sample(.5, layers, token);
        evaluator.EvaluateLayers(pose, layers, .5, token);

        foreach (var placement in animatedActors)
        {
            var model = placement.Placement.Model;
            var modelPath = Assert.IsType<string>(model.SourceIdentity);
            var registration = GamClassTable.FindVerifiedIdleForModel(modelPath, cancellationToken: token);
            Assert.NotNull(registration);
            var expectedClip = Path.Combine(Path.GetDirectoryName(modelPath)!, registration.Registration.File);
            Assert.Equal(expectedClip, JsonNode.Parse(model.ExtrasJson!)!["aweAnimationSource"]!.GetValue<string>());
            Assert.Equal(Path.GetFileNameWithoutExtension(expectedClip), Assert.Single(model.Animations).Name);
            Assert.NotEmpty(model.Images);
            var sourceSkin = Assert.Single(model.Skins);
            var retainedSkin = scene.Skins[placement.SkinOffset];
            Assert.Equal(sourceSkin.JointNodeIndices.Select(node => placement.NodeOffset + node), retainedSkin.JointNodeIndices);
            Assert.Equal(sourceSkin.InverseBindMatrices, retainedSkin.InverseBindMatrices);
            Assert.Contains(timeline.Clips, clip => clip.ClipIndex == placement.AnimationOffset && clip.Loop);
            Assert.True(retainedSkin.JointNodeIndices.Any(node => initial[node] != pose.WorldMatrices.Span[node]),
                $"The shared level clock did not change the posed rig for {Path.GetFileName(modelPath)}.");
        }

        // The public assembly/export route keeps its existing static selection and population.
        var legacy = LevelAssembler.Build(path, options, token);
        Assert.Equal(legacy.EntityCount, prepared.EntityCount);
        Assert.Equal(legacy.MeshCount, prepared.MeshCount);
        Assert.Equal(legacy.Document.Skins.Count, scene.Skins.Count);
        Assert.Empty(legacy.Document.SkeletalAnimations);
        Assert.Empty(legacy.Warnings);
    }
}

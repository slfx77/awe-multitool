// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Exercises independent group placements through the production reader, scene adapter and pose evaluator.</summary>
public sealed class Gr2NativePlacementBindingTests
{
    /// <summary>Group placement is retained as source data while complete local playback and backward seeking stay unchanged.</summary>
    [Fact]
    public void IndependentGroupPlacementDoesNotAlterNativePose()
    {
        var token = TestContext.Current.CancellationToken;
        var placement = Matrix4x4.CreateScale(2, 3, 4) * Matrix4x4.CreateRotationY(.7f) *
            Matrix4x4.CreateTranslation(13, -17, 19);
        var baseline = Build(Matrix4x4.Identity);
        var changed = Build(placement);
        Assert.Equal(2, changed.Nodes.Count(static node => node.Granny2Transform is not null));
        Assert.Single(changed.Animations);
        Assert.Empty(changed.Animations[0].TransformBases);
        var firstEvaluator = ScenePoseEvaluator.CreateSourceSpace(baseline, token);
        var secondEvaluator = ScenePoseEvaluator.CreateSourceSpace(changed, token);
        var first = firstEvaluator.CreateWorkspace(baseline.DefaultSceneIndex, token);
        var second = secondEvaluator.CreateWorkspace(changed.DefaultSceneIndex, token);
        foreach (var time in new[] { 0d, .5d, 2d, .25d, 0d })
        {
            firstEvaluator.EvaluateClip(first, 0, time, token);
            secondEvaluator.EvaluateClip(second, 0, time, token);
            for (var node = 0; node < baseline.Nodes.Count; node++)
                Gr2RetainedRigFixture.AssertMatrixBits(first.WorldMatrices.Span[node], second.WorldMatrices.Span[node]);
        }
    }

    /// <summary>Builds the actual native scene from encoded group data and an independently sheared model placement.</summary>
    /// <param name="placement">The authored group placement, preserved by the production animation reader.</param>
    /// <returns>An owned native model with one complete selected source clip.</returns>
    private static ModelDocument Build(Matrix4x4 placement)
    {
        var model = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, shearedPlacement: true);
        var animation = Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(placement), "binding.gr2"));
        var clips = Gr2AnimationReader.Read(animation);
        Assert.Equal(placement, Assert.Single(Assert.Single(clips).TrackGroups).InitialPlacement);
        return Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(model, "binding", animations: clips,
            sourceIdentity: "model.gr2", animationSourceIdentity: "binding.gr2",
            cancellationToken: TestContext.Current.CancellationToken));
    }
}

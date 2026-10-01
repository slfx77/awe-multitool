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
        foreach (var time in new[] { 0f, .5f, 2f, .25f, 0f })
        {
            firstEvaluator.EvaluateClip(first, 0, time, token);
            secondEvaluator.EvaluateClip(second, 0, time, token);
            for (var node = 0; node < baseline.Nodes.Count; node++)
                Gr2RetainedRigFixture.AssertMatrixBits(first.WorldMatrices.Span[node], second.WorldMatrices.Span[node]);
        }
    }

    /// <summary>Original rigid bindings select their exact palette through the reader, adapter and animated pose.</summary>
    [Fact]
    public void RigidReaderBindingPublishesTheSelectedCompositeWithoutVertexWeights()
    {
        var token = TestContext.Current.CancellationToken;
        var document = Build(Matrix4x4.Identity, skinned: false);
        var rigid = Assert.Single(document.Nodes, static node => node.RigidSkinBinding is not null);
        var binding = Assert.IsType<SceneRigidSkinBinding>(rigid.RigidSkinBinding);
        Assert.Equal(new SceneRigidSkinBinding(0, 1), binding);
        Assert.Null(rigid.SkinIndex);
        Assert.True(rigid.LocalTransform.IsIdentity);
        var meshIndex = Assert.IsType<int>(rigid.MeshIndex);
        Assert.All(document.Meshes[meshIndex].Primitives, static primitive => Assert.Null(primitive.SkinInfluences));
        var rigidIndex = document.Nodes.ToList().IndexOf(rigid);
        var joint = document.Skins[binding.SkinIndex].JointNodeIndices[binding.JointIndex];
        Assert.Contains(rigidIndex, document.Nodes[joint].Children);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(document, token);
        var pose = evaluator.CreateWorkspace(document.DefaultSceneIndex, token);
        foreach (var time in new[] { 0f, .5f, 2f, .25f, 0f })
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            Gr2RetainedRigFixture.AssertMatrixBits(pose.GetSkinMatrices(binding.SkinIndex).Span[binding.JointIndex],
                pose.WorldMatrices.Span[rigidIndex]);
        }
        evaluator.EvaluateRest(pose, token);
        Gr2RetainedRigFixture.AssertMatrixBits(pose.GetSkinMatrices(binding.SkinIndex).Span[binding.JointIndex],
            pose.WorldMatrices.Span[rigidIndex]);
    }

    /// <summary>Builds the actual native scene from encoded group data and an independently sheared model placement.</summary>
    /// <param name="placement">The authored group placement, preserved by the production animation reader.</param>
    /// <param name="skinned">Whether the reflected mesh uses byte influences instead of a single rigid bone binding.</param>
    /// <returns>An owned native model with one complete selected source clip.</returns>
    private static ModelDocument Build(Matrix4x4 placement, bool skinned = true)
    {
        var model = Gr2BindShearFixture.Create(skinned, Matrix4x4.Identity, shearedPlacement: true);
        var animation = Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(placement), "binding.gr2"));
        var clips = Gr2AnimationReader.Read(animation);
        Assert.Equal(placement, Assert.Single(Assert.Single(clips).TrackGroups).InitialPlacement);
        return Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(model, "binding", animations: clips,
            sourceIdentity: "model.gr2", animationSourceIdentity: "binding.gr2",
            cancellationToken: TestContext.Current.CancellationToken));
    }
}

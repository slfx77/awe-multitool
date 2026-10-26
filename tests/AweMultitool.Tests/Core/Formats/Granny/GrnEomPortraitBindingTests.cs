// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks source-specific head-region admission and actual indexed geometry, independently of native pixel acceptance.</summary>
public sealed class GrnEomPortraitBindingTests(TestPaths paths)
{
    private const string OriginalDigest = "a1be9efc1424332c27e4631019fed61006f6bfc058e755f5afa21d20b3cb0877";

    /// <summary>Only the qualified source with unique authored head ancestry can select descendants; labels alone are insufficient.</summary>
    [Fact]
    public void HeadRegionRequiresSourceIdentityAndAuthoredHierarchy()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.Equal<int>([2, 3], GrnEomPortraitBinding.ResolveNodes(Source(), token));
        Assert.Equal<int>([6, 7], GrnEomPortraitBinding.ResolveNodes(Source(split: true), token));
        Assert.Null(GrnEomPortraitBinding.ResolveNodes(Source(digest: new string('0', 64)), token));
        Assert.Null(GrnEomPortraitBinding.ResolveNodes(Source(headName: "unlabelled"), token));
        Assert.Throws<InvalidDataException>(() => GrnEomPortraitBinding.ResolveNodes(Source(headName: "Bip01 Neck"), token));
        Assert.Throws<InvalidDataException>(() => GrnEomPortraitBinding.ResolveNodes(Source(wrongParent: true), token));
        Assert.Throws<InvalidDataException>(() => GrnEomPortraitBinding.ResolveNodes(Source(split: true, wrongParent: true), token));
        Assert.Throws<InvalidDataException>(() => GrnEomPortraitBinding.ResolveNodes(Source(split: true, branchedCarrier: true), token));
        // The arbitrary child label is selected by ancestry, never interpreted as an eye or mouth.
        Assert.Equal("Models.Thumbnail.HeadFraming", ModelPortraitBinding.FramingCaption(Source(), false, token));
    }

    /// <summary>The real rest and idle crops contain indexed head weights while retaining every actor vertex and full depth.</summary>
    [CorpusFact]
    public void OriginalIndexedHeadCropRetainsFullActorAndSelectedIdle()
    {
        var build = paths.Build(AweGame.EmployeeOfTheMonth);
        var model = build?.File(GrnEomIdleBinding.ModelPath);
        Assert.SkipUnless(model is not null, "The original EOM model is not staged.");
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewBuilder.PrepareThumbnail(new(ModelSource.Granny1, model, "SpongeBob"), build!.InstalledDir, token);
        var scene = Assert.IsType<ModelDocument>(prepared.Model.SharedScene);
        Assert.Equal(OriginalDigest, scene.SourceProvenance?.Sha256);
        var nodes = Assert.IsType<int[]>(GrnEomPortraitBinding.ResolveNodes(scene, token));
        Assert.Equal(8, nodes.Length);
        Assert.Null(ModelPortraitBinding.TryCreate(scene, token));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        var rest = GrnEomPortraitBinding.MeasureFrame(pose, nodes, token);
        // Independent original 0901 position topology +0702 positive weights through0C0A palette,
        // then the reader's existing Z-up→Y-up basis:315 indexed source positions, no unreferenced points.
        Assert.InRange(rest.Region.HeadAndShouldersBounds.Minimum.Y, 65.186f, 65.188f);
        Assert.InRange(rest.Region.HeadAndShouldersBounds.Maximum.Y, 135.475f, 135.477f);
        AssertFrame(pose, nodes, rest);
        Assert.Single(scene.Animations);
        evaluator.EvaluateClip(pose, 0, .5f, token);
        var idle = GrnEomPortraitBinding.MeasureFrame(pose, nodes, token);
        AssertFrame(pose, nodes, idle);
        Assert.NotEqual((rest.Region.HeadAndShouldersBounds.Minimum, rest.Region.HeadAndShouldersBounds.Maximum),
            (idle.Region.HeadAndShouldersBounds.Minimum, idle.Region.HeadAndShouldersBounds.Maximum));
    }

    /// <summary>Projects each original indexed position independently, checking crop membership and all-body clipping.</summary>
    private static void AssertFrame(ScenePoseWorkspace pose, int[] nodes,
        (PortraitRegion Region, Vector3 Facing, Vector3 Up) measured)
    {
        var token = TestContext.Current.CancellationToken;
        var full = new ScenePresentationWorkspace(pose.Document, pose.SceneIndex, token).MeasurePreviewBounds(pose, token)!;
        var camera = PortraitFraming.Create(full, measured.Facing, measured.Up, 1, .01, measured.Region);
        var whole = PortraitFraming.Create(full, measured.Facing, measured.Up, 1, .01);
        Assert.True(camera.Lens.VerticalExtent < whole.Lens.VerticalExtent);
        Assert.Equal(Vector3.UnitZ, measured.Facing);
        Assert.Equal(Vector3.UnitY, measured.Up);
        var outside = false;
        var occupied = 0f;
        for (var instanceIndex = 0; instanceIndex < pose.Instances.Count; instanceIndex++)
        {
            var instance = pose.Instances[instanceIndex];
            var primitive = pose.Document.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
            var skin = pose.Document.Skins[instance.SkinIndex!.Value];
            var influences = primitive.SkinInfluences!;
            var positions = pose.GetWorldPositions(instanceIndex).ToArray();
            foreach (var vertex in primitive.Indices)
            {
                var clip = Vector4.Transform(new Vector4(positions[vertex], 1), camera.ViewProjection);
                Assert.InRange(clip.Z, 0, 1);
                var extent = MathF.Max(MathF.Abs(clip.X), MathF.Abs(clip.Y));
                outside |= extent > 1;
                var offset = vertex * influences.InfluencesPerVertex;
                for (var slot = 0; slot < influences.InfluencesPerVertex; slot++)
                {
                    if (influences.Weights[offset + slot] <= 0 ||
                        !nodes.Contains(skin.JointNodeIndices[influences.JointIndices[offset + slot]])) continue;
                    Assert.InRange(extent, 0, 1);
                    occupied = MathF.Max(occupied, extent);
                    break;
                }
            }
            Assert.Equal(positions, pose.GetWorldPositions(instanceIndex).ToArray());
        }
        Assert.InRange(occupied, 1 / 1.1f - .0001f, 1 / 1.1f + .0001f);
        Assert.True(outside, "The full body must remain present outside the closer head crop.");
    }

    /// <summary>Creates only anatomy metadata, with an arbitrary child name and independently controlled source identity.</summary>
    private static ModelDocument Source(string digest = OriginalDigest, string headName = "Bip01 Head", bool wrongParent = false,
        bool split = false, bool branchedCarrier = false)
    {
        SceneNode[] nodes =
        [
            new("Spine", Matrix4x4.Identity, wrongParent ? [1, 2] : [1]),
            new("Neck", Matrix4x4.Identity, wrongParent ? Array.Empty<int>() : [2]),
            new("Head", Matrix4x4.Identity, [3]), new("Uninterpreted authored child", Matrix4x4.Identity)
        ];
        int[] palette = [0, 1, 2, 3];
        if (split)
        {
            // Mirror PrepareSkeleton's RT[0..B) / weighted[B..2B) layout independently of the resolver.
            nodes =
            [
                new("Spine RT", Matrix4x4.Identity, [4]), new("Neck RT", Matrix4x4.Identity, [5]),
                new("Head RT", Matrix4x4.Identity, branchedCarrier ? [6, 8] : [6]),
                new("Child RT", Matrix4x4.Identity, [7]),
                new("Spine weighted", Matrix4x4.Identity, wrongParent ? [1, 2] : [1]),
                new("Neck weighted", Matrix4x4.Identity, wrongParent ? Array.Empty<int>() : [2]),
                new("Head weighted", Matrix4x4.Identity, [3]), new("Child weighted", Matrix4x4.Identity),
                new("Unweighted attachment", Matrix4x4.Identity)
            ];
            palette = [4, 5, 6, 7];
        }
        var names = "{\"aweJointNames\":[\"Bip01 Spine\",\"Bip01 Neck\",\"" + headName + "\",\"arbitrary child\"]}";
        return new ModelDocument("Granny1", "not a filename authority", [new SceneDefinition("main", [0])], nodes, [],
            skins: [new SceneSkin("authored", palette, Enumerable.Repeat(Matrix4x4.Identity, 4), 0, names)],
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, normalizedByReader: true))
        { SourceProvenance = new SceneSourceProvenance("different display path", digest) };
    }
}

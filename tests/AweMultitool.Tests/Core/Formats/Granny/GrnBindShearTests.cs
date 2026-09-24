using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Preserves original Granny 1 bind shear independently of the historical portable export projection.</summary>
public sealed class GrnBindShearTests
{
    private static readonly Vector3[] Triangle = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];

    /// <summary>A child before its sheared parent receives the exact inverse bind, with a separate consistent legacy palette.</summary>
    [Fact]
    public void ForwardParentBindShearRetainsBothConsistentPalettes()
    {
        var child = GrnModelBuilderTests.BonePayload(1);
        BinaryPrimitives.WriteSingleLittleEndian(child.AsSpan(8), 2);
        var parent = ShearedBone(parent: 1, .5f);
        var original = (byte[])parent.Clone();
        var source = GrnModelBuilderTests.BoneModel([child, parent]);
        var document = Assert.IsType<LegacyModelDocument>(GrnModelBuilder.Build(source, "parent shear"));
        var skin = Assert.Single(document.Skins);
        var expectedParent = Matrix4x4.Identity;
        expectedParent.M21 = .5f;
        Assert.Equal(expectedParent, document.Nodes[skin.JointNodeIndices[1]].Transform);
        Assert.Equal(Matrix4x4.Identity, document.Nodes[skin.JointNodeIndices[1]].LegacyExportTransform);
        Assert.Null(document.Nodes[skin.JointNodeIndices[0]].LegacyExportTransform);
        var expectedInverse = Matrix4x4.Identity;
        expectedInverse.M21 = -.5f;
        Assert.Equal(expectedInverse, skin.InverseBindMatrices[1]);
        expectedInverse.M42 = -2;
        Assert.Equal(expectedInverse, skin.InverseBindMatrices[0]);
        Assert.Equal(Matrix4x4.Identity, skin.LegacyExportInverseBindMatrices![1]);
        Assert.Equal(Matrix4x4.CreateTranslation(0, -2, 0), skin.LegacyExportInverseBindMatrices[0]);
        var scene = Native(document);
        Assert.Equal(expectedParent, scene.Nodes[skin.JointNodeIndices[1]].LocalTransform);
        AssertPose(scene, time: null, additionalShear: 0);
        Assert.Equal(original, parent);
    }

    /// <summary>Actual bone and curve records reach generated file output without replacing native binds with their legacy approximation.</summary>
    [Fact]
    public async Task AuthoredBindShearAndAnimationReachNativeFileWhileLegacyExportsRemainAvailable()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bone = ShearedBone(parent: 0, .5f);
        var first = Matrix4x4.Identity;
        first.M21 = .5f;
        var last = first;
        last.M21 = 1.5f;
        var animation = GrnScaleShearAnimationTests.Source(1, first, last);
        var source = GrnModelBuilderTests.BoneModel([bone], animation);
        var originalBone = (byte[])bone.Clone();
        var document = Assert.IsType<LegacyModelDocument>(GrnModelBuilder.Build(source, "animated shear", animate: true));
        var skin = Assert.Single(document.Skins);
        var joint = Assert.Single(skin.JointNodeIndices);
        var inverse = Assert.Single(skin.InverseBindMatrices);
        Assert.Equal(-.5f, inverse.M21);
        Assert.Equal(first, document.Nodes[joint].Transform);
        Assert.Equal(Matrix4x4.Identity, document.Nodes[joint].LegacyExportTransform);
        Assert.Equal(Matrix4x4.Identity, Assert.Single(skin.LegacyExportInverseBindMatrices!));
        var track = Assert.Single(Assert.Single(document.SkeletalAnimations).MatrixTracks);
        Assert.Equal(first, track.Matrices[0]);
        Assert.Equal(last, track.Matrices[1]);
        var native = Native(document);
        AssertPose(native, time: null, additionalShear: 0);
        foreach (var time in SampleTimes) AssertPose(native, time, additionalShear: time);

        var prepared = new ModelPreviewPreparation(document, 1);
        var browser = prepared.GetGlb(token);
        Assert.NotNull(browser.Glb);
        var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "native"), token);
        var bytes = await File.ReadAllBytesAsync(saved.OutputPath!, token);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolNodeMatrices"]);
        Assert.Equal(inverse, Assert.Single(Assert.Single(graph.LogicalSkins).InverseBindMatrices));
        var reopened = Reopen(bytes);
        Assert.Equal(first, reopened.Nodes[joint].LocalTransform);
        AssertPose(reopened, time: null, additionalShear: 0);
        foreach (var time in SampleTimes) AssertPose(reopened, time, additionalShear: time);

        var legacy = GltfModelExporter.Save(document, output.Root, "legacy", token);
        foreach (var legacyBytes in new[] { browser.Glb!, await File.ReadAllBytesAsync(legacy.OutputPath!, token) })
        {
            var legacyGraph = ModelRoot.ParseGLB(legacyBytes);
            Assert.Equal(Matrix4x4.Identity, Assert.Single(Assert.Single(legacyGraph.LogicalSkins).InverseBindMatrices));
            Assert.Null(legacyGraph.Extras?["multitoolNodeMatrices"]);
            var legacyScene = Reopen(legacyBytes);
            AssertPose(legacyScene, time: null, additionalShear: 0);
            // The historical bind approximation is identity, while its absolute matrix keys remain unchanged.
            AssertPose(legacyScene, time: .5f, additionalShear: 1);
        }
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(document, prepared.Document);
        Assert.Equal(first, document.Nodes[joint].Transform);
        Assert.Equal(inverse, Assert.Single(skin.InverseBindMatrices));
        Assert.Same(track, document.SkeletalAnimations[0].MatrixTracks[0]);
        Assert.Equal(originalBone, bone);
    }

    /// <summary>Preserving source matrices does not change the reader's existing identity fallback for noninvertible binds.</summary>
    [Fact]
    public void SingularBindRetainsOriginalMatrixAndExistingInverseFallback()
    {
        var bone = GrnModelBuilderTests.BonePayload(0);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(32), 0);
        var document = Assert.IsType<LegacyModelDocument>(GrnModelBuilder.Build(GrnModelBuilderTests.BoneModel([bone]), "singular"));
        var skin = Assert.Single(document.Skins);
        var joint = document.Nodes[Assert.Single(skin.JointNodeIndices)];
        Assert.Equal(Matrix4x4.CreateScale(0, 1, 1), joint.Transform);
        Assert.Equal(Matrix4x4.Identity, Assert.Single(skin.InverseBindMatrices));
        Assert.Null(joint.LegacyExportTransform);
        Assert.Null(skin.LegacyExportInverseBindMatrices);
    }

    /// <summary>Changes only the real bone record's row-major scale/shear field.</summary>
    /// <param name="parent">The authored parent identity.</param>
    /// <param name="shear">The X contribution from the source Y component.</param>
    /// <returns>An owned 0506 payload preserving the remaining fixture fields.</returns>
    private static byte[] ShearedBone(uint parent, float shear)
    {
        var bone = GrnModelBuilderTests.BonePayload(parent);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(44), shear);
        return bone;
    }

    /// <summary>Requires direct source admission without invoking either export projection.</summary>
    /// <param name="document">The exact production-reader document.</param>
    /// <returns>The native scene retaining authored raw transforms and inverse binds.</returns>
    private static ModelDocument Native(LegacyModelDocument document)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return Assert.IsType<ModelDocument>(scene);
    }

    /// <summary>Imports actual browser, CLI or generated-file output through the native production reader.</summary>
    /// <param name="bytes">The encoded output to inspect.</param>
    /// <returns>The successfully admitted native scene.</returns>
    private static ModelDocument Reopen(byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "bind shear", null, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Checks independently calculated skin points including Granny's Z-up to Y-up rotation.</summary>
    /// <param name="scene">The source-adapted or reopened scene.</param>
    /// <param name="time">An animation sample or null for the authored rest pose.</param>
    /// <param name="additionalShear">The net shear after applying the selected representation's inverse bind.</param>
    private static void AssertPose(ModelDocument scene, float? time, float additionalShear)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (time is { } sample) evaluator.EvaluateClip(pose, 0, sample, token);
        else evaluator.EvaluateRest(pose, token);
        Assert.Single(pose.Instances);
        var positions = pose.GetWorldPositions(0).ToArray();
        Assert.Equal(Triangle.Length, positions.Length);
        foreach (var point in Triangle)
        {
            var expected = new Vector3(point.X + additionalShear * point.Y, 0, -point.Y);
            Assert.Contains(positions, actual => Vector3.Distance(actual, expected) < .0001f);
        }
    }
}

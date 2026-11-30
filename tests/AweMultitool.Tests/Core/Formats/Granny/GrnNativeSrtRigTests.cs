// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks native SRT rig placement, bind ownership and hierarchy independently of presentation transforms.</summary>
public sealed class GrnNativeSrtRigTests
{
    private static readonly int[] ExpectedJointIndices = [3, 4, 5];
    private static readonly int[] ExpectedRootIndices = [2];

    /// <summary>Forward parents and raw nonunit/sheared binds occupy the existing palette without applying scale twice.</summary>
    [Fact]
    public void RawRigPreservesPaletteHierarchyAndLegacyPreparation()
    {
        var prepared = Prepared();
        var oldLocal = prepared.Skeleton.Nodes.Select(node => node.Transform).ToArray();
        var oldTrs = prepared.Skeleton.Nodes.Select(node => node.LocalTrs).ToArray();
        var oldChildren = prepared.Skeleton.Nodes.Select(node => node.ChildNodeIndices.ToArray()).ToArray();
        var oldInverse = prepared.Skeleton.Skin.InverseBindMatrices.ToArray();
        var (nodes, skin, animations) = GrnNativeSrtRig.Prepare(prepared, TestContext.Current.CancellationToken);
        Assert.Equal(6, nodes.Count);
        Assert.Equal(ExpectedJointIndices, skin.JointNodeIndices);
        Assert.Equal(2, skin.SkeletonRootNodeIndex);
        Assert.Equal(ExpectedRootIndices, GrnNativeSrtRig.Roots(nodes, TestContext.Current.CancellationToken));
        for (var bone = 0; bone < 3; bone++)
        {
            Assert.Equal(Matrix4x4.Identity, nodes[bone].LocalTransform);
            Assert.Equal(oldChildren[bone], nodes[bone].Children);
            Assert.Equal(oldChildren[bone + 3], nodes[bone + 3].Children);
            Assert.Equal(SceneWorldComposition.Granny1Pc53, nodes[bone + 3].WorldComposition);
        }
        Assert.Contains(0, nodes[5].Children);
        Assert.Contains(1, nodes[5].Children);

        var raw = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(prepared.Skeleton.RawBindFrames);
        // For these dyadic quaternions the native polynomial factor is exactly 1.25, not unit normalization.
        var expectedChild = Matrix4x4.Transpose(raw[0].ScaleShear) *
            Matrix4x4.CreateFromQuaternion(new Quaternion(0, 0, .625f, .625f)) * Matrix4x4.CreateTranslation(raw[0].Position);
        var expectedParent = Matrix4x4.Transpose(raw[2].ScaleShear) *
            Matrix4x4.CreateFromQuaternion(new Quaternion(0, .625f, 0, .625f)) * Matrix4x4.CreateTranslation(raw[2].Position);
        Assert.Equal(expectedChild, nodes[3].LocalTransform);
        Assert.Equal(expectedParent, nodes[5].LocalTransform);
        var expectedChildWorld = SceneGrannySrtMath.ComposeWorld(expectedChild, expectedParent);
        AssertNearIdentity(skin.InverseBindMatrices[0] * expectedChildWorld);
        AssertNearIdentity(skin.InverseBindMatrices[2] * expectedParent);
        Assert.NotEqual(oldInverse[0], skin.InverseBindMatrices[0]);

        var clip = Assert.Single(animations);
        Assert.Equal("external-idle", clip.Name);
        Assert.Equal(7.5f, clip.DurationSeconds);
        Assert.Null(clip.Clock);
        Assert.Empty(clip.TransformTracks);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Equal(3, track.NodeIndex);
        Assert.Same(prepared.Animation.SrtSources![0], track.GrannySrt);
        Assert.Equal(SceneMatrixInterpolation.Granny1Srt, track.Interpolation);
        Assert.Empty(track.Times);
        Assert.Empty(track.Matrices);

        Assert.Equal(oldLocal, prepared.Skeleton.Nodes.Select(node => node.Transform));
        Assert.Equal(oldTrs, prepared.Skeleton.Nodes.Select(node => node.LocalTrs));
        Assert.Equal(oldInverse, prepared.Skeleton.Skin.InverseBindMatrices);
        for (var index = 0; index < oldChildren.Length; index++)
            Assert.Equal(oldChildren[index], prepared.Skeleton.Nodes[index].ChildNodeIndices);
        Assert.Empty(prepared.ToLegacyDocument(TestContext.Current.CancellationToken).SkeletalAnimations);
    }

    /// <summary>The actual pose evaluator samples the retained source at its existing joint and keeps undriven raw joints at rest.</summary>
    [Fact]
    public void TypedJointPoseUsesNativeParentCompositionAndDeterministicSeek()
    {
        var prepared = Prepared();
        var rig = GrnNativeSrtRig.Prepare(prepared, TestContext.Current.CancellationToken);
        var document = new ModelDocument("Granny1", "rig", [new SceneDefinition("rig", [2])], rig.Nodes, [],
            animations: rig.Animations, skins: [rig.Skin]);
        var evaluator = new ScenePoseEvaluator(document, TestContext.Current.CancellationToken);
        var workspace = evaluator.CreateWorkspace(0, TestContext.Current.CancellationToken);
        var source = Assert.IsType<SceneGranny1SrtCurve>(prepared.Animation.SrtSources![0]);
        evaluator.EvaluateClip(workspace, 0, .25f, TestContext.Current.CancellationToken);
        var expected = SceneGrannySrtMath.ComposeWorld(source.Sample(.25, TestContext.Current.CancellationToken),
            rig.Nodes[5].LocalTransform);
        Assert.Equal(expected, workspace.WorldMatrices.Span[3]);
        var unchanged = SceneGrannySrtMath.ComposeWorld(rig.Nodes[4].LocalTransform, rig.Nodes[5].LocalTransform);
        Assert.Equal(unchanged, workspace.WorldMatrices.Span[4]);
        evaluator.EvaluateClip(workspace, 0, .75f, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(workspace, 0, .25f, TestContext.Current.CancellationToken);
        Assert.Equal(expected, workspace.WorldMatrices.Span[3]);
        Assert.Equal(unchanged, workspace.WorldMatrices.Span[4]);
    }

    /// <summary>A selected clip containing only absent markers preserves its duration using a timing-only clamp clock.</summary>
    [Fact]
    public void AllAbsentSourcesRetainTimingWithoutInventedChannels()
    {
        var prepared = Prepared(allAbsent: true);
        var rig = GrnNativeSrtRig.Prepare(prepared, TestContext.Current.CancellationToken);
        var clip = Assert.Single(rig.Animations);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Empty(clip.MorphTracks);
        Assert.Equal("external-idle", clip.Name);
        Assert.Equal(7.5f, clip.DurationSeconds);
        var clock = Assert.IsType<SceneAnimationClock>(clip.Clock);
        Assert.Equal(1f, clock.Frequency);
        Assert.Equal(0f, clock.PhaseSeconds);
        Assert.Equal(0f, clock.StartSeconds);
        Assert.Equal(7.5f, clock.StopSeconds);
        Assert.Equal(SceneAnimationCycle.Clamp, clock.Cycle);
        var document = new ModelDocument("Granny1", "rig", [new SceneDefinition("rig", [2])], rig.Nodes, [],
            animations: rig.Animations, skins: [rig.Skin]);
        var evaluator = new ScenePoseEvaluator(document, TestContext.Current.CancellationToken);
        var workspace = evaluator.CreateWorkspace(0, TestContext.Current.CancellationToken);
        evaluator.EvaluateRest(workspace, TestContext.Current.CancellationToken);
        var rest = workspace.WorldMatrices.ToArray();
        evaluator.EvaluateClip(workspace, 0, 7.5f, TestContext.Current.CancellationToken);
        Assert.Equal(rest, workspace.WorldMatrices.ToArray());
    }

    /// <summary>Cancellation cannot mutate the owned source rig or replace its existing inverse palette.</summary>
    [Fact]
    public void CanceledNativePreparationLeavesLegacyRigUntouched()
    {
        var prepared = Prepared();
        var oldLocal = prepared.Skeleton.Nodes.Select(node => node.Transform).ToArray();
        var oldInverse = prepared.Skeleton.Skin.InverseBindMatrices.ToArray();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => GrnNativeSrtRig.Prepare(prepared, canceled.Token));
        Assert.Equal(oldLocal, prepared.Skeleton.Nodes.Select(node => node.Transform));
        Assert.Equal(oldInverse, prepared.Skeleton.Skin.InverseBindMatrices);
    }

    /// <summary>A singular raw bind refuses native skin construction rather than substituting an identity inverse.</summary>
    [Fact]
    public void SingularNativeBindHasNoIdentityFallback()
    {
        var prepared = Prepared(singularChild: true);
        var original = prepared.Skeleton.Skin.InverseBindMatrices.ToArray();
        var exception = Assert.Throws<NotSupportedException>(() => GrnNativeSrtRig.Prepare(prepared,
            TestContext.Current.CancellationToken));
        Assert.Contains("singular native bind", exception.Message, StringComparison.Ordinal);
        Assert.Equal(original, prepared.Skeleton.Skin.InverseBindMatrices);
    }

    /// <summary>Creates owned raw binds with a forward parent and one typed external child source using real bone decoding.</summary>
    /// <param name="allAbsent">Whether every selected external source is absent or unmatched.</param>
    /// <param name="singularChild">Whether the source child's raw scale has an exactly singular axis.</param>
    /// <returns>Existing prepared geometry/materials and an immutable selected-source snapshot.</returns>
    private static GrnPreparedModel Prepared(bool allAbsent = false, bool singularChild = false)
    {
        var childScale = singularChild ? Matrix4x4.CreateScale(0, 3, 4)
            : Matrix4x4.CreateScale(-2, 3, 4) with { M12 = .25f, M21 = -.5f };
        var parentScale = Matrix4x4.CreateScale(1, 2, 3) with { M13 = .25f };
        var source = GrnModelBuilderTests.BoneModel(
        [
            Bone(2, new Vector3(1, 2, 3), new Quaternion(0, 0, .5f, .5f), childScale),
            Bone(2, new Vector3(4, 5, 6), Quaternion.Identity, Matrix4x4.Identity),
            Bone(2, new Vector3(10, 20, 30), new Quaternion(0, .5f, 0, .5f), parentScale)
        ]);
        var original = Assert.IsType<GrnPreparedModel>(GrnModelBuilder.PrepareModel(source, "rig",
            cancellationToken: TestContext.Current.CancellationToken));
        var raw = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(original.Skeleton.RawBindFrames)[0];
        var curve = new SceneGranny1SrtCurve(new SceneGrannySrt(raw.Position, raw.Orientation,
            Matrix4x4.Transpose(raw.ScaleShear)), new SceneGrannyCurve(1, 3, [0, .5f], [10, 2, 3, 20, 3, 4]),
            null, cancellationToken: TestContext.Current.CancellationToken);
        var animation = original.Animation with
        {
            SrtSources = new SceneGranny1SrtCurve?[] { allAbsent ? null : curve, null, null },
            SrtClipName = "external-idle",
            SrtClipDurationSeconds = 7.5f
        };
        return new GrnPreparedModel(original.Name, "fixture:model", "fixture:idle", original.Skeleton,
            original.Geometry.ToArray(), original.Materials, animation);
    }

    /// <summary>Writes original raw 0506 SRT values without reproducing the preparation's normalization.</summary>
    /// <param name="parent">Original zero-based parent index.</param><param name="position">Original position.</param>
    /// <param name="rotation">Raw XYZW values.</param><param name="scale">Raw row-packed native column-vector scale/shear.</param>
    /// <returns>An owned source bone payload.</returns>
    private static byte[] Bone(uint parent, Vector3 position, Quaternion rotation, Matrix4x4 scale)
    {
        var bytes = GrnModelBuilderTests.BonePayload(parent);
        ReadOnlySpan<float> values =
        [
            position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z, rotation.W,
            scale.M11, scale.M12, scale.M13, scale.M21, scale.M22, scale.M23, scale.M31, scale.M32, scale.M33
        ];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 + index * 4), values[index]);
        return bytes;
    }

    /// <summary>Checks the computed affine inverse by composition, allowing only Float32 inversion roundoff.</summary>
    /// <param name="actual">A prepared inverse multiplied by its independently composed raw bind world.</param>
    private static void AssertNearIdentity(Matrix4x4 actual)
    {
        ReadOnlySpan<float> error =
        [
            actual.M11 - 1, actual.M12, actual.M13, actual.M14,
            actual.M21, actual.M22 - 1, actual.M23, actual.M24,
            actual.M31, actual.M32, actual.M33 - 1, actual.M34,
            actual.M41, actual.M42, actual.M43, actual.M44 - 1
        ];
        foreach (var value in error) Assert.InRange(MathF.Abs(value), 0, .0001f);
    }
}

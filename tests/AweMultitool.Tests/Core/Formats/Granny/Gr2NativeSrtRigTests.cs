// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original GR2 frames through node collapse without changing legacy prepared data.</summary>
public sealed class Gr2NativeSrtRigTests
{
    /// <summary>Bone and clip metadata retain their exact property names, nesting and numeric forms in a reflection-disabled host.</summary>
    [Fact]
    public void RetainedMetadataKeepsItsJsonSchema()
    {
        var rig = Gr2NativeSrtRig.Prepare(Gr2RetainedRigFixture.Create(), TestContext.Current.CancellationToken);
        Assert.Equal("{\"aweGr2Bone\":{\"model\":3,\"bone\":0,\"sourceParent\":1,\"preparedAnimated\":0,\"preparedJoint\":2}}",
            rig.Nodes[Index(rig.Nodes, "child")].ExtrasJson);
        Assert.Equal("{\"aweGr2Bone\":{\"model\":3,\"bone\":1,\"sourceParent\":-1,\"preparedAnimated\":1,\"preparedJoint\":3}}",
            rig.Nodes[Index(rig.Nodes, "parent")].ExtrasJson);
        Assert.Equal("{\"aweGr2SourceClip\":2,\"source\":\"fixture-animation.gr2\",\"timeStep\":0.25,\"sampling\":\"single-unit-noncycling\"}",
            rig.Animations[0].ExtrasJson);
        Assert.Equal("{\"aweGr2SourceClip\":4,\"source\":\"fixture-animation.gr2\",\"timeStep\":0.125,\"sampling\":\"single-unit-noncycling\"}",
            rig.Animations[1].ExtrasJson);
    }

    /// <summary>Each source bone replaces its pair while instances, roots, palette order and authored inverses survive.</summary>
    [Fact]
    public void CombinedBonesPreserveGraphInstancesAndOriginalInverseBits()
    {
        var parts = Gr2RetainedRigFixture.Create();
        var beforeMatrices = parts.Nodes.Select(static node => node.Transform).ToArray();
        var beforeChildren = parts.Nodes.Select(static node => node.ChildNodeIndices.ToArray()).ToArray();
        var beforeInverse = parts.Skins[0].InverseBindMatrices.ToArray();
        var source = Assert.Single(parts.RetainedRigs);
        var rig = Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken);
        Assert.Equal(8, rig.Nodes.Count);
        var child = Index(rig.Nodes, "child");
        var parent = Index(rig.Nodes, "parent");
        var rigid = Index(rig.Nodes, "rigid-mesh");
        var skinned = Index(rig.Nodes, "skinned-mesh");
        var second = Index(rig.Nodes, "second-instance");
        var placement = Index(rig.Nodes, "placement");
        var basis = Index(rig.Nodes, "basis");
        Assert.Equal(2, rig.Nodes.Count(static node => node.Granny2Transform is not null));
        Assert.DoesNotContain(rig.Nodes, static node => node.Name.EndsWith("_scaleShear", StringComparison.Ordinal));
        Assert.Equal(child, Assert.Single(rig.Nodes[parent].Children));
        Assert.Equal(rigid, Assert.Single(rig.Nodes[child].Children));
        Assert.Equal(new[] { parent, skinned, second }, rig.Nodes[placement].Children);
        Assert.Equal(placement, Assert.Single(rig.Nodes[basis].Children));
        Assert.Equal(basis, Assert.Single(rig.Scenes[0].RootNodeIndices));
        Assert.Equal(Index(rig.Nodes, "other-root"), Assert.Single(rig.Scenes[1].RootNodeIndices));
        Assert.Equal("main", rig.Scenes[0].Name);
        Assert.Equal("other", rig.Scenes[1].Name);
        Assert.Equal(0, rig.Nodes[rigid].MeshIndex);
        Assert.Null(rig.Nodes[rigid].SkinIndex);
        Assert.Equal(1, rig.Nodes[skinned].MeshIndex);
        Assert.Equal(rig.Nodes[skinned].MeshIndex, rig.Nodes[second].MeshIndex);
        Assert.Equal(0, rig.Nodes[skinned].SkinIndex);
        Assert.Equal(rig.Nodes[skinned].SkinIndex, rig.Nodes[second].SkinIndex);
        var skin = Assert.Single(rig.Skins);
        Assert.Equal(new[] { child, parent }, skin.JointNodeIndices);
        Assert.Equal(parent, skin.SkeletonRootNodeIndex);
        for (var bone = 0; bone < source.Bones.Count; bone++)
        {
            var frame = Assert.IsType<SceneGranny2Frame>(rig.Nodes[skin.JointNodeIndices[bone]].Granny2Transform);
            Assert.Equal(source.Bones[bone].BindTransform, frame.Transform);
            Assert.Equal(source.Bones[bone].Components, frame.Components);
            Assert.Equal(source.RestPrecision, frame.Precision);
            Assert.Null(rig.Nodes[skin.JointNodeIndices[bone]].LocalTrs);
            Gr2RetainedRigFixture.AssertMatrixBits(source.Bones[bone].StoredInverse, skin.InverseBindMatrices[bone]);
        }
        Gr2RetainedRigFixture.AssertMatrixBits(Matrix4x4.Identity, rig.Nodes[rigid].LocalTransform);
        Assert.Equal(new SceneRigidSkinBinding(0, 0), rig.Nodes[rigid].RigidSkinBinding);
        Gr2RetainedRigFixture.AssertMatrixBits(Gr2RetainedRigFixture.Placement, rig.Nodes[placement].LocalTransform);
        Gr2RetainedRigFixture.AssertMatrixBits(Gr2RetainedRigFixture.Basis, rig.Nodes[basis].LocalTransform);
        using var names = JsonDocument.Parse(Assert.IsType<string>(skin.ExtrasJson));
        Assert.Equal("source-child", names.RootElement.GetProperty("aweJointNames")[0].GetString());
        Assert.Equal("source-parent", names.RootElement.GetProperty("aweJointNames")[1].GetString());
        Assert.Equal(beforeMatrices, parts.Nodes.Select(static node => node.Transform));
        Assert.Equal(beforeInverse, parts.Skins[0].InverseBindMatrices);
        for (var node = 0; node < beforeChildren.Length; node++)
            Assert.Equal(beforeChildren[node], parts.Nodes[node].ChildNodeIndices);
    }

    /// <summary>Repeated clip names retain ordinal order and matched empty tracks remain distinct from omitted bones.</summary>
    [Fact]
    public void DuplicateNamesAndEmptyBindingsPreserveSourceIdentity()
    {
        var parts = Gr2RetainedRigFixture.Create();
        var source = Assert.Single(parts.RetainedRigs);
        var rig = Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken);
        Assert.Equal(2, rig.Animations.Count);
        Assert.Equal("same-name", rig.Animations[0].Name);
        Assert.Equal(rig.Animations[0].Name, rig.Animations[1].Name);
        Assert.Equal(1f, rig.Animations[0].DurationSeconds);
        Assert.Equal(2f, rig.Animations[1].DurationSeconds);
        var empty = Assert.Single(rig.Animations[0].MatrixTracks);
        var moving = Assert.Single(rig.Animations[1].MatrixTracks);
        Assert.Equal(Index(rig.Nodes, "child"), empty.NodeIndex);
        Assert.Equal(Index(rig.Nodes, "parent"), moving.NodeIndex);
        Assert.Same(source.Clips[1].Tracks[0].Curve, empty.Granny2Srt);
        Assert.Same(source.Clips[0].Tracks[0].Curve, moving.Granny2Srt);
        Assert.Equal(SceneMatrixInterpolation.Granny2Srt, empty.Interpolation);
        Assert.Empty(empty.Times);
        Assert.Empty(empty.Matrices);
        Assert.Empty(rig.Animations[0].TransformTracks);
        Assert.Empty(rig.Animations[0].TransformBases);
        Assert.Null(rig.Animations[0].Clock);
        var sampled = Assert.IsType<SceneGranny2SrtCurve>(empty.Granny2Srt)
            .SampleFrame(.5, TestContext.Current.CancellationToken);
        Assert.Equal(SceneGranny2TransformComponents.None, sampled.Components);
        Assert.Equal(SceneGrannySrt.Identity, sampled.Transform);
        Assert.NotEqual(source.Bones[0].BindTransform, sampled.Transform);
        using var first = JsonDocument.Parse(Assert.IsType<string>(rig.Animations[0].ExtrasJson));
        using var second = JsonDocument.Parse(Assert.IsType<string>(rig.Animations[1].ExtrasJson));
        Assert.Equal(2, first.RootElement.GetProperty("aweGr2SourceClip").GetInt32());
        Assert.Equal(4, second.RootElement.GetProperty("aweGr2SourceClip").GetInt32());
    }

    /// <summary>Two source tracks for one bone are refused without modifying their retained records.</summary>
    [Fact]
    public void DuplicateBindingIsRefusedExplicitly()
    {
        var parts = Gr2RetainedRigFixture.Create(duplicateBinding: true);
        var before = parts.Nodes.Select(static node => node.Transform).ToArray();
        var exception = Assert.Throws<NotSupportedException>(() =>
            Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
        Assert.Contains("multiple source tracks", exception.Message, StringComparison.Ordinal);
        Assert.Equal(2, parts.RetainedRigs[0].Clips[1].Tracks.Count);
        Assert.Equal(before, parts.Nodes.Select(static node => node.Transform));
    }

    /// <summary>Missing source placement frames and malformed authored inverses cannot silently use compatibility data.</summary>
    /// <param name="missingGroupFrame">Selects missing original group data instead of a malformed inverse.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnsupportedSourceHasNoCompatibilitySubstitution(bool missingGroupFrame)
    {
        var parts = Gr2RetainedRigFixture.Create(missingGroupFrame: missingGroupFrame, invalidInverse: !missingGroupFrame);
        Assert.Throws<NotSupportedException>(() => Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
        Assert.Equal(Matrix4x4.Identity, parts.Skins[0].InverseBindMatrices[0]);
    }

    /// <summary>The qualified local sampler ignores group/model placement differences without modifying retained source bits.</summary>
    /// <param name="rawMismatch">Selects different inactive quaternion bits instead of a different active placement.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OriginalPlacementDifferencesDoNotRebaseLocalTracks(bool rawMismatch)
    {
        var parts = Gr2RetainedRigFixture.Create(rawPlacementMismatch: rawMismatch, differentPlacement: !rawMismatch);
        var rig = Assert.Single(parts.RetainedRigs);
        var track = Assert.Single(rig.Clips[1].Tracks);
        if (rawMismatch)
        {
            Assert.Equal(rig.ModelInitialPlacement, track.GroupInitialPlacement);
            var model = Assert.IsType<SceneGranny2Frame>(rig.ModelInitialFrame);
            var group = Assert.IsType<SceneGranny2Frame>(track.GroupInitialFrame);
            Assert.NotEqual(model.Transform.Rotation, group.Transform.Rotation);
            Gr2RetainedRigFixture.AssertMatrixBits(model.ToLocalMatrix(TestContext.Current.CancellationToken),
                group.ToLocalMatrix(TestContext.Current.CancellationToken));
        }
        else
            Assert.NotEqual(rig.ModelInitialPlacement, track.GroupInitialPlacement);
        var prepared = Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken);
        var bound = Assert.Single(prepared.Animations[0].MatrixTracks);
        Assert.Same(track.Curve, bound.Granny2Srt);
        Assert.Empty(prepared.Animations[0].TransformBases);
        Gr2RetainedRigFixture.AssertMatrixBits(rig.ModelInitialPlacement,
            prepared.Nodes[Index(prepared.Nodes, "placement")].LocalTransform);
        Assert.Same(track, rig.Clips[1].Tracks[0]);
    }

    /// <summary>Admission still requires every varying channel to cover the full noncycling source duration.</summary>
    [Fact]
    public void IncompleteSourceDomainIsNotExtrapolated()
    {
        var parts = Gr2RetainedRigFixture.Create(narrowDomain: true);
        var error = Assert.Throws<NotSupportedException>(() =>
            Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
        Assert.Contains("complete noncycling clip", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Only qualified nonaccumulating source flags reach local sampling; extraction and unknown bits remain explicit.</summary>
    /// <param name="flags">The original group bitfield.</param><param name="supported">Whether the native mode is qualified.</param>
    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(int.MinValue, false)]
    public void GroupFlagsSelectAdmissionIndependentlyOfPlacement(int flags, bool supported)
    {
        var parts = Gr2RetainedRigFixture.Create(differentPlacement: true, accumulationFlags: flags);
        if (supported)
            Assert.Equal(2, Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken).Animations.Count);
        else
        {
            var error = Assert.Throws<NotSupportedException>(() =>
                Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
            Assert.Contains($"0x{unchecked((uint)flags):X8}", error.Message, StringComparison.Ordinal);
            Assert.Contains("root-motion", error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(flags, Assert.Single(parts.RetainedRigs[0].Clips[1].Groups).AccumulationFlags);
    }

    /// <summary>Pre-cancellation leaves the original split hierarchy and inverse palette available for later use.</summary>
    [Fact]
    public void CancellationDoesNotMutatePreparedInput()
    {
        var parts = Gr2RetainedRigFixture.Create();
        var before = parts.Nodes.Select(static node => node.Transform).ToArray();
        Assert.Throws<OperationCanceledException>(() => Gr2NativeSrtRig.Prepare(parts, new CancellationToken(true)));
        Assert.Equal(before, parts.Nodes.Select(static node => node.Transform));
        Assert.Equal(10, parts.Nodes.Count);
        Assert.Equal(Matrix4x4.Identity, parts.Skins[0].InverseBindMatrices[0]);
    }

    /// <summary>Resolves a unique synthetic node label without assuming the adapter's chosen dense output order.</summary>
    /// <param name="nodes">The complete adapted node domain.</param><param name="name">A unique fixture label.</param>
    /// <returns>The exact new node index.</returns>
    private static int Index(IReadOnlyList<SceneNode> nodes, string name)
    {
        var node = Assert.Single(nodes, value => StringComparer.Ordinal.Equals(value.Name, name));
        for (var index = 0; index < nodes.Count; index++)
            if (ReferenceEquals(node, nodes[index])) return index;
        throw new InvalidOperationException("The selected fixture node was not in its own source list.");
    }
}

// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Creates a bounded owned split rig with forward ancestry and independently retained original records.</summary>
internal static class Gr2RetainedRigFixture
{
    /// <summary>The original nonidentity model placement shared by the matched source groups.</summary>
    internal static readonly Matrix4x4 Placement = Matrix4x4.CreateTranslation(10, 20, 30);

    /// <summary>The separate application presentation basis, never folded into bone controls.</summary>
    internal static readonly Matrix4x4 Basis = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    /// <summary>Creates two source bones, two clips with the same name, and ordinary placement and instance nodes.</summary>
    /// <param name="duplicateBinding">Whether the first clip repeats one exact bone binding.</param>
    /// <param name="differentPlacement">Whether the first source group has an independent identity placement.</param>
    /// <param name="invalidInverse">Whether one original inverse has a nonaffine homogeneous lane.</param>
    /// <param name="rawPlacementMismatch">Whether equal legacy matrices conceal different original placement quaternions.</param>
    /// <param name="narrowDomain">Whether a varying original channel fails to cover the complete clip.</param>
    /// <param name="accumulationFlags">The unchanged first group's controller flags.</param>
    /// <param name="missingGroupFrame">Whether the first track lacks its original group placement.</param>
    /// <param name="rootMotion">Optional original motion metadata for the first source group.</param>
    /// <param name="firstDuration">The first clip's authored interval, including explicit invalid admission controls.</param>
    /// <returns>Owned compatibility data and separate original records, without game corpus bytes.</returns>
    internal static Gr2PreparedModel Create(bool duplicateBinding = false, bool differentPlacement = false,
        bool invalidInverse = false, bool rawPlacementMismatch = false, bool narrowDomain = false,
        int accumulationFlags = 2, bool missingGroupFrame = false,
        Gr2RootMotionMetadata? rootMotion = null, float firstDuration = 1)
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        var childBind = new SceneGrannySrt(new Vector3(2, 3, 4), new Quaternion(negativeZero, 0, 0, .95f),
            new Matrix4x4(2, 1, 0, 0, 0, 4, 0, 0, 0, 0, 8, 0, 0, 0, 0, 1));
        var parentBind = new SceneGrannySrt(new Vector3(5, 7, 11), Quaternion.Identity, Matrix4x4.Identity);
        var childInverse = new Matrix4x4(.5f, -.125f, negativeZero, 0, 0, .25f, 0, 0,
            0, 0, .125f, 0, -3.5f, -1.625f, -1.875f, invalidInverse ? 2 : 1);
        Gr2RetainedBone[] bones =
        [
            new(0, "child", "source-child", 1, 1, 0, 2, childBind,
                (SceneGranny2TransformComponents)7, childInverse),
            new(1, "parent", "source-parent", -1, -1, 1, 3, parentBind,
                SceneGranny2TransformComponents.Translation, Matrix4x4.CreateTranslation(-5, -7, -11))
        ];
        var position = narrowDomain ? new SceneGrannyCurve(1, 3, [0, .25f], [0, 0, 0, 1, 0, 0]) : null;
        var empty = new SceneGranny2SrtCurve(childBind, position, null, null,
            SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
        var moving = new SceneGranny2SrtCurve(parentBind,
            new SceneGrannyCurve(0, 3, [0], [13, 17, 19]), null, null,
            SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
        var placementFrame = new SceneGranny2Frame(new SceneGrannySrt(Placement.Translation,
            Quaternion.Identity, Matrix4x4.Identity), SceneGranny2TransformComponents.Translation,
            SceneGranny2Precision.Pc24);
        var groupFrame = rawPlacementMismatch
            ? new SceneGranny2Frame(new SceneGrannySrt(Placement.Translation, new Quaternion(0, 0, 0, .95f),
                Matrix4x4.Identity), placementFrame.Components, placementFrame.Precision)
            : placementFrame;
        if (differentPlacement)
            groupFrame = new SceneGranny2Frame(SceneGrannySrt.Identity, SceneGranny2TransformComponents.None,
                SceneGranny2Precision.Pc24);
        var first = new Gr2RetainedTrack(0, 0, 0, "skeleton", "source-child",
            differentPlacement ? Matrix4x4.Identity : Placement, empty, null, missingGroupFrame ? null : groupFrame);
        var firstTracks = new List<Gr2RetainedTrack> { first };
        if (duplicateBinding) firstTracks.Add(first with { SourceTrackIndex = 1 });
        Gr2RetainedClip[] clips =
        [
            new(4, "fixture-animation.gr2", "same-name", 2, .125f,
                [new Gr2RetainedTrack(1, 0, 0, "skeleton", "source-parent", Placement, moving, null, placementFrame)],
                [new Gr2RetainedGroup(0, 2)]),
            new(2, "fixture-animation.gr2", "same-name", firstDuration, .25f, firstTracks,
                [new Gr2RetainedGroup(0, accumulationFlags) { RootMotion = rootMotion }])
        ];
        var retained = new Gr2RetainedRig(3, "skeleton", 0, 6, Placement, SceneGranny2Precision.Pc24,
            bones, clips, placementFrame);
        ModelNode[] nodes =
        [
            Node("child", Matrix4x4.Identity, [2]),
            Node("parent", Matrix4x4.Identity, [3]),
            Node("child_scaleShear", Matrix4x4.Identity, [4]),
            Node("parent_scaleShear", Matrix4x4.Identity, [0]),
            Node("rigid-mesh", Matrix4x4.CreateTranslation(99, 98, 97), [], mesh: 0),
            Node("skinned-mesh", Matrix4x4.Identity, [], mesh: 1, skin: 0),
            Node("placement", Placement, [1, 5, 8]),
            Node("basis", Basis, [6]),
            Node("second-instance", Matrix4x4.Identity, [], mesh: 1, skin: 0),
            Node("other-root", Matrix4x4.CreateTranslation(100, 0, 0), [])
        ];
        var skin = new ModelSkin
        {
            Name = "palette",
            JointNodeIndices = [2, 3],
            JointNames = ["source-child", "source-parent"],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.Identity],
            SkeletonRootNodeIndex = 1
        };
        var main = new ModelScene { Name = "main" };
        main.RootNodeIndices.Add(7);
        var other = new ModelScene { Name = "other" };
        other.RootNodeIndices.Add(9);
        return new Gr2PreparedModel("fixture", "fixture-model.gr2", "fixture-animation.gr2", nodes, [skin],
            [new ModelMesh { Name = "rigid" }, new ModelMesh { Name = "skinned" }], [], [], [main, other], [],
            null, [], false, [], retainedRigs: [retained]);
    }

    /// <summary>Creates one independent prepared node and snapshots its ordered child identities.</summary>
    /// <param name="name">The unique fixture label.</param><param name="transform">The prepared local matrix.</param>
    /// <param name="children">Existing split-node or instance identities.</param>
    /// <param name="mesh">Optional unchanged mesh ordinal.</param><param name="skin">Optional unchanged skin ordinal.</param>
    /// <returns>The prepared node used only as adapter input.</returns>
    private static ModelNode Node(string name, Matrix4x4 transform, int[] children, int? mesh = null, int? skin = null)
    {
        var node = new ModelNode { Name = name, Transform = transform, MeshIndex = mesh, SkinIndex = skin };
        node.ChildNodeIndices.AddRange(children);
        return node;
    }

    /// <summary>Reads an absent parsed channel without substituting an identity control.</summary>
    /// <param name="width">The original channel width.</param><returns>A parsed empty source curve.</returns>
    internal static Gr2AnimationCurve Empty(int width) => Gr2AnimationCurveFixture.ReadCurve(0, [], [], width);

    /// <summary>Compares every matrix lane by its original Float32 encoding, including signed zero.</summary>
    /// <param name="expected">The independently retained source matrix.</param><param name="actual">The produced matrix.</param>
    internal static void AssertMatrixBits(Matrix4x4 expected, Matrix4x4 actual)
    {
        ReadOnlySpan<float> first = [expected.M11, expected.M12, expected.M13, expected.M14,
            expected.M21, expected.M22, expected.M23, expected.M24, expected.M31, expected.M32, expected.M33,
            expected.M34, expected.M41, expected.M42, expected.M43, expected.M44];
        ReadOnlySpan<float> second = [actual.M11, actual.M12, actual.M13, actual.M14,
            actual.M21, actual.M22, actual.M23, actual.M24, actual.M31, actual.M32, actual.M33,
            actual.M34, actual.M41, actual.M42, actual.M43, actual.M44];
        for (var lane = 0; lane < first.Length; lane++)
            Assert.Equal(BitConverter.SingleToInt32Bits(first[lane]), BitConverter.SingleToInt32Bits(second[lane]));
    }
}

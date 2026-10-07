// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original GR2 frame and curve retention independently of compatibility normalization.</summary>
public sealed class Gr2RetainedRigTests
{
    /// <summary>Inactive source components, signed zero and nonunit quaternions survive the one required scale transpose.</summary>
    /// <param name="precision">The explicit retained matrix operation precision.</param>
    [Theory]
    [InlineData(SceneGranny2Precision.Pc24)]
    [InlineData(SceneGranny2Precision.Pc53)]
    public void RawFramePreservesAllStoredComponents(SceneGranny2Precision precision)
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        float[] lanes = [negativeZero, 2, -3, negativeZero, .25f, -.5f, .75f,
            2, 3, 5, 7, 11, 13, 17, 19, 23];
        var bytes = new byte[68];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)SceneGranny2TransformComponents.None);
        for (var index = 0; index < lanes.Length; index++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 + index * sizeof(float)), lanes[index]);
        var before = (byte[])bytes.Clone();
        var frame = Gr2SrtCurvePreparation.ReadFrame(bytes, precision);
        Assert.Equal(SceneGranny2TransformComponents.None, frame.Components);
        Assert.Equal(precision, frame.Precision);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(frame.Transform.Translation.X));
        Assert.Equal(new Vector3(negativeZero, 2, -3), frame.Transform.Translation);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(frame.Transform.Rotation.X));
        Assert.Equal(new Quaternion(negativeZero, .25f, -.5f, .75f), frame.Transform.Rotation);
        var expectedScale = new Matrix4x4(2, 7, 17, 0, 3, 11, 19, 0, 5, 13, 23, 0, 0, 0, 0, 1);
        Gr2RetainedRigFixture.AssertMatrixBits(expectedScale, frame.Transform.ScaleShear);
        Assert.Equal(before, bytes);
        bytes.AsSpan().Clear();
        Assert.Equal(.75f, frame.Transform.Rotation.W);
        Gr2RetainedRigFixture.AssertMatrixBits(expectedScale, frame.Transform.ScaleShear);
    }

    /// <summary>Independent curve degrees, knots and raw control bits remain intact instead of becoming timestep keys.</summary>
    [Fact]
    public void RawCurvesPreserveIndependentDomainsAndTransposeScaleOnlyOnce()
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        var translation = Gr2AnimationCurveFixture.ReadCurve(1, [0, .25f, 2], [1, 2, 3, 5, 7, 11, 13, 17, 19], 3);
        var rotation = Gr2AnimationCurveFixture.ReadCurve(0, [negativeZero], [negativeZero, .25f, -.5f, .75f], 4);
        var scale = Gr2AnimationCurveFixture.ReadCurve(2, [0, .5f, 2],
            [2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53, 59, 61,
                67, 71, 73, 79, 83, 89, 97, 101, 103], 9);
        var source = new Gr2TransformTrack("bone", translation, rotation, scale);
        var retained = Gr2SrtCurvePreparation.Create(source, SceneGrannySrt.Identity, 4,
            SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
        var position = Assert.IsType<SceneGrannyCurve>(retained.Translation);
        var orientation = Assert.IsType<SceneGrannyCurve>(retained.Rotation);
        Assert.Equal(1, position.Degree);
        Assert.Equal(translation.Knots.ToArray(), position.Times);
        Assert.Equal(translation.Controls.ToArray(), position.ControlPoints);
        Assert.Equal(0, orientation.Degree);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(orientation.Times[0]));
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(orientation.ControlPoints[0]));
        Assert.Equal(rotation.Controls.ToArray(), orientation.ControlPoints);
        Assert.Equal(SceneGranny2Precision.Pc24, retained.BindingPrecision);
        Assert.Equal(SceneGranny2Precision.Pc53, retained.SamplingPrecision);
        Assert.Equal((SceneGranny2TransformComponents)7, retained.Components);
        Assert.Equal(3, retained.ScaleRows.Count);
        float[][] expected =
        [
            [2, 7, 17, 29, 41, 53, 67, 79, 97],
            [3, 11, 19, 31, 43, 59, 71, 83, 101],
            [5, 13, 23, 37, 47, 61, 73, 89, 103]
        ];
        for (var row = 0; row < retained.ScaleRows.Count; row++)
        {
            Assert.Equal(2, retained.ScaleRows[row].Degree);
            Assert.Equal(scale.Knots.ToArray(), retained.ScaleRows[row].Times);
            Assert.Equal(expected[row], retained.ScaleRows[row].ControlPoints);
        }
        Assert.Equal(3, position.ControlPointCount);
        Assert.Equal(1, orientation.ControlPointCount);
    }

    /// <summary>A matched track with no channels still supplies identity components rather than an omitted rest binding.</summary>
    [Fact]
    public void MatchedEmptyTrackRemainsPresent()
    {
        var bind = new SceneGrannySrt(new Vector3(2, 3, 5), Quaternion.Identity, Matrix4x4.CreateScale(2));
        var source = EmptyTrack("bone");
        var retained = Gr2SrtCurvePreparation.Create(source, bind, 2, SceneGranny2Precision.Pc24,
            SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
        Assert.Equal(bind, retained.BindFrame);
        Assert.Null(retained.Translation);
        Assert.Null(retained.Rotation);
        Assert.Empty(retained.ScaleRows);
        var frame = retained.SampleFrame(1, TestContext.Current.CancellationToken);
        Assert.Equal(SceneGranny2TransformComponents.None, frame.Components);
        Assert.Equal(SceneGrannySrt.Identity, frame.Transform);
    }

    /// <summary>The actual builder retains authored inverse candidates and same-named clip ordinals beside its legacy rig.</summary>
    [Fact]
    public void ParsedBuilderRetainsOriginalInverseAndClipIdentity()
    {
        var model = Gr2BindShearFixture.Create(skinned: true, Matrix4x4.Identity);
        var absentPosition = Gr2RetainedRigFixture.Empty(3);
        var absentRotation = Gr2RetainedRigFixture.Empty(4);
        var absentScale = Gr2RetainedRigFixture.Empty(9);
        var translation = Gr2AnimationCurveFixture.ReadCurve(1, [0, 1], [0, 0, 0, 1, 2, 3], 3);
        var placement = new SceneGranny2Frame(SceneGrannySrt.Identity, (SceneGranny2TransformComponents)7,
            SceneGranny2Precision.Pc24);
        Gr2AnimationClip[] clips =
        [
            new("selected.gr2", "same-name", 1, .25f,
                [new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity,
                    [new Gr2TransformTrack("Bone_28", translation, absentRotation, absentScale)])
                    { RawInitialPlacement = placement }]),
            new("selected.gr2", "same-name", 2, .5f,
                [new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity,
                    [new Gr2TransformTrack("Bone_28", absentPosition, absentRotation, absentScale)])
                    { RawInitialPlacement = placement }])
        ];
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(model, "retained",
            sourceAnimations: clips, cancellationToken: TestContext.Current.CancellationToken));
        var rig = Assert.Single(parts.RetainedRigs);
        Assert.Equal(2, rig.Bones.Count);
        Assert.Equal(-1, rig.Bones[0].OriginalParentIndex);
        Assert.Equal(0, rig.Bones[1].ParentIndex);
        Assert.Equal(0f, rig.Bones[0].BindTransform.ScaleShear.M12);
        Assert.Equal(2f, rig.Bones[0].BindTransform.ScaleShear.M21);
        Gr2RetainedRigFixture.AssertMatrixBits(Matrix4x4.Identity, rig.Bones[0].StoredInverse);
        Gr2RetainedRigFixture.AssertMatrixBits(Matrix4x4.Identity, rig.Bones[1].StoredInverse);
        Assert.NotEqual(Matrix4x4.Identity, parts.Skins[rig.SkinIndex].InverseBindMatrices[0]);
        Assert.Equal(2, rig.Clips.Count);
        Assert.Equal(0, rig.Clips[0].SourceClipIndex);
        Assert.Equal(1, rig.Clips[1].SourceClipIndex);
        Assert.Equal("same-name", rig.Clips[0].Name);
        Assert.Equal(rig.Clips[0].Name, rig.Clips[1].Name);
        var first = Assert.Single(rig.Clips[0].Tracks);
        var second = Assert.Single(rig.Clips[1].Tracks);
        Assert.Equal(1, first.BoneIndex);
        Assert.Equal(first.BoneIndex, second.BoneIndex);
        Assert.NotNull(Assert.IsType<SceneGranny2SrtCurve>(first.Curve).Translation);
        Assert.Equal(SceneGranny2TransformComponents.None,
            Assert.IsType<SceneGranny2SrtCurve>(second.Curve).Components);
        Assert.Null(first.Limitation);
        Assert.Null(second.Limitation);
        Assert.DoesNotContain(rig.Clips[0].Tracks, static track => track.BoneIndex == 0);
        var legacy = parts.ToLegacyDocument(TestContext.Current.CancellationToken);
        Assert.Equal(parts.Nodes.Count, legacy.Nodes.Count);
        Assert.Equal(parts.Skins[0].JointNodeIndices, legacy.Skins[0].JointNodeIndices);
        Assert.Equal(parts.Skins[0].InverseBindMatrices, legacy.Skins[0].InverseBindMatrices);
    }

    /// <summary>A matching group retains its controller flags and ordinal even when it contributes no bone track.</summary>
    /// <param name="unmatchedTrack">Whether to include an unbound track instead of an empty track array.</param>
    /// <param name="flags">The exact supported or unsupported group policy.</param>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public void UnboundGroupsRetainControllerAdmission(bool unmatchedTrack, int flags)
    {
        var model = Gr2BindShearFixture.Create(skinned: true, Matrix4x4.Identity);
        var placement = new SceneGranny2Frame(SceneGrannySrt.Identity, SceneGranny2TransformComponents.None,
            SceneGranny2Precision.Pc24);
        Gr2AnimationClip[] clips =
        [
            new("groups.gr2", "unbound", 2, .25f,
            [
                new Gr2AnimationTrackGroup("other-skeleton", Matrix4x4.Identity, []) { AccumulationFlags = 1 },
                new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity,
                    unmatchedTrack ? [EmptyTrack("outside-rig")] : [])
                    { RawInitialPlacement = placement, AccumulationFlags = flags }
            ])
        ];
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(model, "retained",
            sourceAnimations: clips, cancellationToken: TestContext.Current.CancellationToken));
        var clip = Assert.Single(Assert.Single(parts.RetainedRigs).Clips);
        Assert.Equal(new Gr2RetainedGroup(1, flags), Assert.Single(clip.Groups));
        Assert.Empty(clip.Tracks);
        if (flags == 2)
        {
            var native = Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken);
            Assert.Equal(2f, Assert.Single(native.Animations).DurationSeconds);
            Assert.Empty(native.Animations[0].MatrixTracks);
            Assert.NotNull(native.Animations[0].Clock);
        }
        else
        {
            var error = Assert.Throws<NotSupportedException>(() =>
                Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
            Assert.Contains("group 1 accumulation flags 0x00000004", error.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Matching empty groups retain original metadata and unknown state independently of track binding and source names.</summary>
    [Fact]
    public void EmptyGroupsRetainRootMotionMetadataWithoutInventingKnownZero()
    {
        var model = Gr2BindShearFixture.Create(skinned: true, Matrix4x4.Identity);
        var raw = new Gr2RootMotionMetadata(new Vector3(BitConverter.Int32BitsToSingle(int.MinValue), -7.5f,
            BitConverter.Int32BitsToSingle(0x7fc12345)), new Gr2Address(2, 84), true, new Gr2Address(3, 108));
        var knownZero = new Gr2RootMotionMetadata(Vector3.Zero, null, false, null);
        var unknownGroup = new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity, []);
        Gr2AnimationClip[] sources =
        [
            new("exact-source.gr2: clip[0]", "empty", 2, .25f,
            [
                new Gr2AnimationTrackGroup("other-skeleton", Matrix4x4.Identity, []) { RootMotion = knownZero },
                new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity, []) { RootMotion = raw },
                new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity, []) { RootMotion = knownZero },
                unknownGroup
            ])
        ];

        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(model, "retained",
            sourceAnimations: sources, cancellationToken: TestContext.Current.CancellationToken));
        var clip = Assert.Single(Assert.Single(parts.RetainedRigs).Clips);

        Assert.Equal(sources[0].Source, clip.Source);
        Assert.Equal(sources[0].Name, clip.Name);
        Assert.Equal(0, clip.SourceClipIndex);
        Assert.Empty(clip.Tracks);
        Assert.Equal(3, clip.Groups.Count);
        Assert.Equal(1, clip.Groups[0].SourceGroupIndex);
        Assert.Same(raw, clip.Groups[0].RootMotion);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(clip.Groups[0].RootMotion!.LoopTranslation.X));
        Assert.Equal(0x7fc12345, BitConverter.SingleToInt32Bits(clip.Groups[0].RootMotion!.LoopTranslation.Z));
        Assert.Equal(2, clip.Groups[1].SourceGroupIndex);
        Assert.Same(knownZero, clip.Groups[1].RootMotion);
        Assert.Equal(3, clip.Groups[2].SourceGroupIndex);
        Assert.Null(unknownGroup.RootMotion);
        Assert.Null(clip.Groups[2].RootMotion);
    }

    /// <summary>Retained collection ownership does not depend on caller arrays after preparation returns.</summary>
    [Fact]
    public void RetainedCollectionsOwnTheirSourceOrder()
    {
        var original = Assert.Single(Gr2RetainedRigFixture.Create().RetainedRigs);
        var bones = original.Bones.ToArray();
        var tracks = original.Clips[1].Tracks.ToArray();
        var groups = original.Clips[1].Groups.ToArray();
        var clip = new Gr2RetainedClip(9, "owned.gr2", "clip", 1, .1f, tracks, groups);
        Gr2RetainedClip[] clips = [clip];
        var retained = new Gr2RetainedRig(0, "skeleton", 0, 6, original.ModelInitialPlacement,
            original.RestPrecision, bones, clips, original.ModelInitialFrame);
        var firstBone = bones[0];
        var firstTrack = tracks[0];
        bones[0] = bones[1];
        tracks[0] = tracks[0] with { BoneIndex = 1 };
        groups[0] = new Gr2RetainedGroup(99, 4);
        Assert.Equal(new Gr2RetainedGroup(0, 2), Assert.Single(clip.Groups));
        clips[0] = original.Clips[0];
        Assert.Same(firstBone, retained.Bones[0]);
        Assert.Same(clip, Assert.Single(retained.Clips));
        Assert.Same(firstTrack, Assert.Single(clip.Tracks));
        Assert.Equal(9, retained.Clips[0].SourceClipIndex);
    }

    /// <summary>Cancellation and invalid channel dimensions fail before a retained source can be published.</summary>
    [Fact]
    public void CanceledOrMalformedSourceHasNoIdentityFallback()
    {
        var source = EmptyTrack("bone");
        Assert.Throws<OperationCanceledException>(() => Gr2SrtCurvePreparation.Create(source, SceneGrannySrt.Identity,
            1, SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, new CancellationToken(true)));
        Assert.Throws<InvalidDataException>(() => Gr2SrtCurvePreparation.Create(source, SceneGrannySrt.Identity,
            -1, SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken));
        var wrong = source with { PositionCurve = Gr2RetainedRigFixture.Empty(4) };
        Assert.Throws<InvalidDataException>(() => Gr2SrtCurvePreparation.Create(wrong, SceneGrannySrt.Identity,
            1, SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => Gr2SrtCurvePreparation.ReadFrame(new byte[67], SceneGranny2Precision.Pc24));
    }

    /// <summary>Builds a parsed matched track with all three source channels explicitly absent.</summary>
    /// <param name="name">The exact source bone label.</param><returns>The retained empty-track input.</returns>
    private static Gr2TransformTrack EmptyTrack(string name) => new(name, Gr2RetainedRigFixture.Empty(3),
        Gr2RetainedRigFixture.Empty(4), Gr2RetainedRigFixture.Empty(9));
}

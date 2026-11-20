using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using static AweMultitool.Tests.Core.Formats.Granny.Gr2AnimationReaderFixture;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2AnimationReaderTests
{
    [Fact]
    public void ExternalClipBudgetChargesEachReferenceToTheSameClip()
    {
        const int singleClipBudget = 16 * 1024;
        var clip = Assert.Single(Gr2AnimationReader.Read(AnimationTree(false), singleClipBudget, CancellationToken.None));
        var twice = AnimationTree(false, repeatedClip: true);

        Assert.Throws<Gr2AnimationBudgetExceededException>(() =>
            Gr2AnimationReader.Read(twice, singleClipBudget, CancellationToken.None));
        var clips = Gr2AnimationReader.Read(twice, 2 * singleClipBudget, CancellationToken.None);
        Assert.Equal(2, clips.Count);
        Assert.All(clips, copy => Assert.Equal(clip.TrackGroups[0].TransformTracks[0].PositionCurve.Controls.ToArray(),
            copy.TrackGroups[0].TransformTracks[0].PositionCurve.Controls.ToArray()));
        Assert.Equal(2, Gr2AnimationReader.Read(twice).Count);
    }

    [Fact]
    public void CancelledAnimationDoesNotRequestAConservativeRetry()
    {
        var tree = AnimationTree(false);
        Assert.Throws<OperationCanceledException>(() => Gr2AnimationReader.Read(tree, 0, new CancellationToken(true)));
    }

    [Fact]
    public void ExternalClipBudgetIncludesLazilyResolvedTypeDefinitions()
    {
        var original = AnimationTree(false);
        var budget = new Gr2AnimationReadBudget(2048, CancellationToken.None);
        var tree = Gr2TypeTree.Parse(original.File.Container, budget);
        Assert.Equal("Animations", tree.RootType.Members[0].Name);
        Assert.Throws<Gr2AnimationBudgetExceededException>(() => tree.RootObject["Animations"].ReadObjects());
        Assert.Single(original.RootObject["Animations"].ReadObjects());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReaderProjectsTheSemanticAnimationHierarchy(bool oversampling)
    {
        var clips = Gr2AnimationReader.Read(AnimationTree(oversampling));

        var clip = Assert.Single(clips);
        Assert.Equal(@"C:\art\character_idle.max", clip.Name);
        Assert.Equal(2f, clip.Duration);
        Assert.Equal(1f / 30f, clip.TimeStep);

        var group = Assert.Single(clip.TrackGroups);
        Assert.Equal("Skeleton", group.Name);
        Assert.Equal(Matrix4x4.Identity, group.InitialPlacement);
        var track = Assert.Single(group.TransformTracks);
        Assert.Equal("Bone", track.Name);
        Assert.Equal(3, track.PositionCurve.Dimension);
        Assert.Equal(4, track.OrientationCurve.Dimension);
        Assert.Equal(9, track.ScaleShearCurve.Dimension);
        Assert.True(track.ScaleShearCurve.IsEmpty);

        var position = new float[3];
        var orientation = new float[4];
        Assert.True(track.PositionCurve.TryEvaluate(1f, position));
        Assert.True(track.OrientationCurve.TryEvaluate(1f, orientation));
        Assert.Equal(Position, position);
        Assert.Equal(Orientation, orientation);
    }

    /// <summary>Both recognized placement shapes retain every accumulation bit without changing compatibility placement or curves.</summary>
    /// <param name="initialPlacement">Whether the recognized schema includes the independent placement record.</param>
    /// <param name="flags">The exact signed bitfield to preserve without interpretation.</param>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(false, int.MinValue)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    [InlineData(true, int.MinValue)]
    public void ReaderRetainsExactAccumulationFlags(bool initialPlacement, int flags)
    {
        var baseline = Assert.Single(Assert.Single(Gr2AnimationReader.Read(AnimationTree(
            false, activeInitialPlacement: initialPlacement))).TrackGroups);
        var group = Assert.Single(Assert.Single(Gr2AnimationReader.Read(AnimationTree(
            false, activeInitialPlacement: initialPlacement, accumulationFlags: flags))).TrackGroups);

        Assert.Equal(flags, group.AccumulationFlags);
        Assert.Equal(baseline.InitialPlacement, group.InitialPlacement);
        Assert.Equal(baseline.RawInitialPlacement, group.RawInitialPlacement);
        Assert.Equal(baseline.RawInitialPlacementLimitation, group.RawInitialPlacementLimitation);
        var track = Assert.Single(group.TransformTracks);
        var position = new float[3];
        var orientation = new float[4];
        Assert.True(track.PositionCurve.TryEvaluate(1f, position));
        Assert.True(track.OrientationCurve.TryEvaluate(1f, orientation));
        Assert.Equal(Position, position);
        Assert.Equal(Orientation, orientation);
    }

    /// <summary>Original loop scalar bits and optional pointer identities survive without reading the pointed records.</summary>
    /// <param name="hasRootMotionMember">Whether the recognized schema carries an explicit RootMotion slot.</param>
    /// <param name="referencesPresent">Whether pointer slots relocate to deliberately unreadable record extents.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReaderRetainsRawRootMotionMetadata(bool hasRootMotionMember, bool referencesPresent)
    {
        var loop = new Vector3(BitConverter.Int32BitsToSingle(int.MinValue), -13.25f,
            BitConverter.Int32BitsToSingle(0x7fc12345));
        var baseline = Assert.Single(Gr2AnimationReader.Read(AnimationTree(false,
            activeInitialPlacement: hasRootMotionMember, hasRootMotionMember: hasRootMotionMember)));
        var clip = Assert.Single(Gr2AnimationReader.Read(AnimationTree(false,
            activeInitialPlacement: hasRootMotionMember, hasRootMotionMember: hasRootMotionMember,
            loopTranslation: loop, rootMotionReferences: referencesPresent)));
        var group = Assert.Single(clip.TrackGroups);
        var metadata = Assert.IsType<Gr2RootMotionMetadata>(group.RootMotion);

        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(metadata.LoopTranslation.X));
        Assert.Equal(BitConverter.SingleToInt32Bits(loop.Y), BitConverter.SingleToInt32Bits(metadata.LoopTranslation.Y));
        Assert.Equal(0x7fc12345, BitConverter.SingleToInt32Bits(metadata.LoopTranslation.Z));
        Assert.Equal(hasRootMotionMember, metadata.HasRootMotionMember);
        Assert.Equal(referencesPresent ? new Gr2Address(0, 4095) : (Gr2Address?)null, metadata.PeriodicLoop);
        Assert.Equal(referencesPresent && hasRootMotionMember ? new Gr2Address(0, 4094) : (Gr2Address?)null,
            metadata.RootMotion);
        Assert.Equal(baseline.Source, clip.Source);
        Assert.Equal(baseline.Duration, clip.Duration);
        var baselineGroup = Assert.Single(baseline.TrackGroups);
        var baselineMetadata = Assert.IsType<Gr2RootMotionMetadata>(baselineGroup.RootMotion);
        Assert.Equal(0, BitConverter.SingleToInt32Bits(baselineMetadata.LoopTranslation.X));
        Assert.Null(baselineMetadata.PeriodicLoop);
        Assert.Null(baselineMetadata.RootMotion);
        Assert.Equal(baselineGroup.InitialPlacement, group.InitialPlacement);
        Assert.Equal(baselineGroup.RawInitialPlacement, group.RawInitialPlacement);
        var track = Assert.Single(group.TransformTracks);
        var position = new float[3];
        Assert.True(track.PositionCurve.TryEvaluate(1, position));
        Assert.Equal(Position, position);
    }

    /// <summary>Previously ignored unrelocated pointer values remain unknown without rejecting legacy animation decoding.</summary>
    /// <param name="rootMotion">Whether the malformed slot belongs to RootMotion instead of PeriodicLoop.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelocatedRootMotionPointerPreservesCompatibility(bool rootMotion)
    {
        var tree = AnimationTree(false, activeInitialPlacement: true, hasRootMotionMember: true,
            malformedMotionPointer: rootMotion ? "RootMotion" : "PeriodicLoop");
        var group = Assert.Single(Assert.Single(Gr2AnimationReader.Read(tree)).TrackGroups);

        Assert.Null(group.RootMotion);
        Assert.NotNull(group.RawInitialPlacement);
        var orientation = new float[4];
        Assert.True(Assert.Single(group.TransformTracks).OrientationCurve.TryEvaluate(1, orientation));
        Assert.Equal(Orientation, orientation);
    }

    /// <summary>Only the observed complete legacy layout and type tag acquire the independent SDK conversion marker.</summary>
    /// <param name="initialPlacement">Whether the source group contains its placement member.</param>
    /// <param name="rootMotionMember">Whether RootMotion is already present in the source.</param>
    /// <param name="typeTag">The source file's declared type revision.</param>
    /// <param name="qualified">Whether this combination matches the measured SDK conversion.</param>
    [Theory]
    [InlineData(true, false, 0x8000000fu, true)]
    [InlineData(false, false, 0x8000000fu, false)]
    [InlineData(true, false, 0x8000000bu, false)]
    [InlineData(true, false, 0x80000010u, false)]
    [InlineData(true, true, 0x8000000fu, false)]
    public void ReaderMarksOnlyQualifiedLegacyRootMotionConversion(
        bool initialPlacement, bool rootMotionMember, uint typeTag, bool qualified)
    {
        var group = Assert.Single(Assert.Single(Gr2AnimationReader.Read(AnimationTree(false,
            activeInitialPlacement: initialPlacement, hasRootMotionMember: rootMotionMember,
            accumulationFlags: 1, typeTag: typeTag))).TrackGroups);
        var metadata = Assert.IsType<Gr2RootMotionMetadata>(group.RootMotion);

        Assert.Equal(rootMotionMember, metadata.HasRootMotionMember);
        Assert.Null(metadata.RootMotion);
        Assert.Equal(qualified ? Gr2RootMotionConversion.Granny24010Legacy124Null :
            Gr2RootMotionConversion.Unknown, metadata.Conversion);
        Assert.Equal(1, group.AccumulationFlags);
    }

    /// <summary>A recognized legacy schema cannot qualify an unreadable periodic-loop pointer.</summary>
    [Fact]
    public void LegacyConversionDoesNotReplaceUnknownPointerMetadata()
    {
        var group = Assert.Single(Assert.Single(Gr2AnimationReader.Read(AnimationTree(false,
            activeInitialPlacement: true, accumulationFlags: 1, typeTag: 0x8000000f,
            malformedMotionPointer: "PeriodicLoop"))).TrackGroups);

        Assert.Null(group.RootMotion);
        Assert.NotNull(group.RawInitialPlacement);
        Assert.Single(group.TransformTracks);
    }

    [Fact]
    public void ReaderComposesActiveTrackGroupInitialPlacement()
    {
        var group = Assert.Single(Assert.Single(
            Gr2AnimationReader.Read(AnimationTree(
                false,
                activeInitialPlacement: true))).TrackGroups);

        var rotation = Quaternion.Normalize(new Quaternion(0, 0, 1, 1));
        var scaleShear = new Matrix4x4(
            2f, 0.25f, 0f, 0f,
            0f, 3f, 0.5f, 0f,
            0.75f, 0f, 4f, 0f,
            0f, 0f, 0f, 1f);
        var expected = scaleShear * Matrix4x4.CreateFromQuaternion(rotation) *
                       Matrix4x4.CreateTranslation(10f, 20f, 30f);

        Assert.Equal(expected, group.InitialPlacement);
    }

    [Fact]
    public void ReaderRejectsNonFiniteActiveTrackGroupInitialPlacement()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(
                false,
                activeInitialPlacement: true,
                nonFiniteInitialPlacement: true)));

        Assert.Contains("InitialPlacement translation is non-finite", error.Message);
        Assert.Contains("clip[0] 'C:\\art\\character_idle.max'/group[0] 'Skeleton'", error.Message);
        Assert.Contains("X (NaN)", error.Message);
    }

    [Fact]
    public void ReaderRejectsNonFiniteClipTiming()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(false, float.NaN)));

        Assert.Contains("invalid duration", error.Message);
    }

    [Fact]
    public void ReaderRejectsAnUnknownTrackGroupSchema()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(
                false,
                transformTracksName: "TransformTrackz")));

        Assert.Contains("track group does not have a recognized", error.Message);
        Assert.Contains("clip[0] 'C:\\art\\character_idle.max'/group[0]", error.Message);
    }

    [Fact]
    public void ReaderContextualizesMalformedTrackSchemaAndGroupArrayStorage()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(
                false,
                positionCurveName: "PositionCurvez")));
        Assert.Contains(
            "clip[0] 'C:\\art\\character_idle.max'/group[0] 'Skeleton'/track[0]",
            error.Message);
        Assert.Contains("transform track does not have the exact reflected schema", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(
                false,
                relocateGroupArray: false)));
        Assert.Contains(
            "clip[0] 'C:\\art\\character_idle.max'/TrackGroups",
            error.Message);
        Assert.Contains("has 1 elements but no data", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationReader.Read(AnimationTree(
                false,
                relocateGroupEntry: false)));
        Assert.Contains(
            "clip[0] 'C:\\art\\character_idle.max'/TrackGroups[0]",
            error.Message);
        Assert.Contains("pointer slot", error.Message);
    }
}

using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2AnimationReaderTests
{
    private static readonly float[] Position = [1f, 2f, 3f];
    private static readonly float[] Orientation = [0f, 0f, 0f, 1f];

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

    private static Gr2TypeTree AnimationTree(
        bool oversampling,
        float duration = 2f,
        string transformTracksName = "TransformTracks",
        string positionCurveName = "PositionCurve",
        bool activeInitialPlacement = false,
        bool nonFiniteInitialPlacement = false,
        bool relocateGroupArray = true,
        bool relocateGroupEntry = true,
        int accumulationFlags = 0)
    {
        const int rootType = 0;
        const int animationType = 64;
        const int groupType = 256;
        const int trackType = 576;
        const int curveType = 736;
        const int realType = 864;
        const int rootObject = 1024;
        const int animationPointers = 1040;
        const int animationObject = 1056;
        const int groupPointers = 1088;
        const int groupObject = 1104;
        const int trackObject = 1248;
        const int positionKnots = 1344;
        const int positionControls = 1360;
        const int orientationKnots = 1384;
        const int orientationControls = 1400;
        var data = new byte[4096];
        var relocations = new List<Gr2Relocation>();
        var nextString = 2048;

        WriteTypeMember(0, Gr2MemberType.ArrayOfReferences, "Animations", animationType);
        EndType(32);

        WriteTypeMember(64, Gr2MemberType.String, "Name");
        WriteTypeMember(96, Gr2MemberType.Real32, "Duration");
        WriteTypeMember(128, Gr2MemberType.Real32, "TimeStep");
        if (oversampling)
        {
            WriteTypeMember(160, Gr2MemberType.Real32, "Oversampling");
            WriteTypeMember(
                192,
                Gr2MemberType.ArrayOfReferences,
                "TrackGroups",
                groupType);
            EndType(224);
        }
        else
        {
            WriteTypeMember(
                160,
                Gr2MemberType.ArrayOfReferences,
                "TrackGroups",
                groupType);
            EndType(192);
        }

        WriteTypeMember(256, Gr2MemberType.String, "Name");
        WriteTypeMember(288, Gr2MemberType.ReferenceToArray, "ScalarTracks", realType);
        WriteTypeMember(
            320,
            Gr2MemberType.ReferenceToArray,
            transformTracksName,
            trackType);
        WriteTypeMember(352, Gr2MemberType.ReferenceToArray, "TextTracks", realType);
        var groupTailType = 384;
        if (activeInitialPlacement)
        {
            WriteTypeMember(384, Gr2MemberType.Transform, "InitialPlacement");
            groupTailType = 416;
        }

        WriteTypeMember(groupTailType, Gr2MemberType.Int32, "AccumulationFlags");
        WriteTypeMember(
            groupTailType + 32,
            Gr2MemberType.Real32,
            "LoopTranslation",
            arrayWidth: 3);
        WriteTypeMember(
            groupTailType + 64,
            Gr2MemberType.Reference,
            "PeriodicLoop",
            realType);
        WriteTypeMember(groupTailType + 96, Gr2MemberType.VariantReference, "ExtendedData");
        EndType(groupTailType + 128);

        WriteTypeMember(576, Gr2MemberType.String, "Name");
        WriteTypeMember(608, Gr2MemberType.Inline, positionCurveName, curveType);
        WriteTypeMember(640, Gr2MemberType.Inline, "OrientationCurve", curveType);
        WriteTypeMember(672, Gr2MemberType.Inline, "ScaleShearCurve", curveType);
        EndType(704);

        WriteTypeMember(736, Gr2MemberType.Int32, "Degree");
        WriteTypeMember(768, Gr2MemberType.ReferenceToArray, "Knots", realType);
        WriteTypeMember(800, Gr2MemberType.ReferenceToArray, "Controls", realType);
        EndType(832);

        WriteTypeMember(864, Gr2MemberType.Real32, "Real32");
        EndType(896);

        Write(data, rootObject, 1);
        Relocate(rootObject + 4, animationPointers);
        Relocate(animationPointers, animationObject);

        Relocate(animationObject, WriteObjectString(@"C:\art\character_idle.max"));
        WriteSingle(data, animationObject + 4, duration);
        WriteSingle(data, animationObject + 8, 1f / 30f);
        var groupsOffset = 12;
        if (oversampling)
        {
            WriteSingle(data, animationObject + 12, 1f);
            groupsOffset = 16;
        }

        Write(data, animationObject + groupsOffset, 1);
        if (relocateGroupArray)
        {
            Relocate(animationObject + groupsOffset + 4, groupPointers);
        }

        if (relocateGroupEntry)
        {
            Relocate(groupPointers, groupObject);
        }
        else
        {
            Write(data, groupPointers, 0xbaadf00d);
        }

        Relocate(groupObject, WriteObjectString("Skeleton"));
        Write(data, groupObject + 12, 1);
        Relocate(groupObject + 16, trackObject);
        if (activeInitialPlacement)
        {
            WriteTransform(groupObject + 28, nonFiniteInitialPlacement);
        }
        Write(data, groupObject + (activeInitialPlacement ? 96 : 28), unchecked((uint)accumulationFlags));

        Relocate(trackObject, WriteObjectString("Bone"));
        WriteCurve(trackObject + 4, 0, positionKnots, positionControls, Position);
        WriteCurve(trackObject + 24, 0, orientationKnots, orientationControls, Orientation);
        WriteCurve(trackObject + 44, 0, 0, 0, []);

        var container = new Gr2Container
        {
            Name = "animation.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, rootType),
            RootObject = new Gr2Address(0, rootObject),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections =
            [
                new Gr2Section
                {
                    Index = 0,
                    Compression = Gr2Compression.None,
                    DataOffset = 0,
                    DataSize = data.Length,
                    ExpandedDataSize = data.Length,
                    Alignment = 4,
                    First16Bit = data.Length,
                    First8Bit = data.Length,
                    RelocationsOffset = 0,
                    Relocations = relocations,
                    MarshallingOffset = 0,
                    Marshalling = [],
                    Data = data
                }
            ]
        };
        return Gr2TypeTree.Parse(container);

        void WriteTypeMember(
            int offset,
            Gr2MemberType type,
            string name,
            int? referenceTypeAddress = null,
            int arrayWidth = 0)
        {
            Write(data, offset, (uint)type);
            Write(data, offset + 12, (uint)arrayWidth);
            var nameOffset = nextString;
            nextString += WriteAscii(data, nextString, name);
            Relocate(offset + 4, nameOffset);
            if (referenceTypeAddress is { } target)
            {
                Relocate(offset + 8, target);
            }
        }

        void EndType(int offset)
        {
            Write(data, offset, (uint)Gr2MemberType.End);
        }

        int WriteObjectString(string value)
        {
            var offset = nextString;
            nextString += WriteAscii(data, nextString, value);
            return offset;
        }

        void WriteCurve(
            int offset,
            int degree,
            int knotsAddress,
            int controlsAddress,
            float[] values)
        {
            Write(data, offset, unchecked((uint)degree));
            if (values.Length == 0)
            {
                return;
            }

            Write(data, offset + 4, 1);
            Relocate(offset + 8, knotsAddress);
            Write(data, offset + 12, (uint)values.Length);
            Relocate(offset + 16, controlsAddress);
            WriteSingle(data, knotsAddress, 0f);
            for (var index = 0; index < values.Length; index++)
            {
                WriteSingle(data, controlsAddress + index * sizeof(float), values[index]);
            }
        }

        void WriteTransform(int offset, bool nonFinite)
        {
            Write(data, offset, 7);
            WriteSingle(data, offset + 4, nonFinite ? float.NaN : 10f);
            WriteSingle(data, offset + 8, 20f);
            WriteSingle(data, offset + 12, 30f);
            WriteSingle(data, offset + 16, 0f);
            WriteSingle(data, offset + 20, 0f);
            WriteSingle(data, offset + 24, 1f);
            WriteSingle(data, offset + 28, 1f);
            var scaleShear = new[]
            {
                2f, 0.25f, 0f,
                0f, 3f, 0.5f,
                0.75f, 0f, 4f
            };
            for (var index = 0; index < scaleShear.Length; index++)
            {
                WriteSingle(data, offset + 32 + index * sizeof(float), scaleShear[index]);
            }
        }

        void Relocate(int source, int target)
        {
            Write(data, source, 0xbaadf00d);
            relocations.Add(new Gr2Relocation(source, new Gr2Address(0, target)));
        }
    }

    private static int WriteAscii(byte[] data, int offset, string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            data[offset + index] = checked((byte)text[index]);
        }

        data[offset + text.Length] = 0;
        return text.Length + 1;
    }

    private static void WriteSingle(byte[] data, int offset, float value)
    {
        Write(data, offset, BitConverter.SingleToUInt32Bits(value));
    }

    private static void Write(byte[] data, int offset, int value)
    {
        Write(data, offset, unchecked((uint)value));
    }

    private static void Write(byte[] data, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
    }
}

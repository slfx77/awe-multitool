using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Builds original-layout Granny 2 animation records for reader tests.</summary>
internal static class Gr2AnimationReaderFixture
{
    internal static readonly float[] Position = [1f, 2f, 3f];
    internal static readonly float[] Orientation = [0f, 0f, 0f, 1f];

    /// <summary>Authors bounded reflected animation bytes with independent curve, placement and optional root-motion fields.</summary>
    /// <param name="oversampling">Whether the recognized clip includes its oversampling member.</param>
    /// <param name="duration">The exact source duration.</param>
    /// <param name="transformTracksName">The authored group track-array member name.</param>
    /// <param name="positionCurveName">The authored track position member name.</param>
    /// <param name="activeInitialPlacement">Whether to include an active placement transform.</param>
    /// <param name="nonFiniteInitialPlacement">Whether that active transform contains a malformed translation.</param>
    /// <param name="relocateGroupArray">Whether the nonempty group pointer array has a valid relocation.</param>
    /// <param name="relocateGroupEntry">Whether its group element has a valid relocation.</param>
    /// <param name="accumulationFlags">The unchanged source accumulation bits.</param>
    /// <param name="hasRootMotionMember">Whether the placement-bearing group includes the optional root-motion pointer.</param>
    /// <param name="loopTranslation">The exact three stored loop scalars.</param>
    /// <param name="rootMotionReferences">Whether optional pointers target valid addresses with insufficient record extent.</param>
    /// <param name="malformedMotionPointer">An optional pointer field to leave nonzero without relocation.</param>
    /// <param name="typeTag">The source file's type revision, independent of its reflected members.</param>
    /// <returns>The ordinary parsed type tree over the authored source bytes.</returns>
    /// <param name="repeatedClip">Whether a second root entry refers to the same clip.</param>
    internal static Gr2TypeTree AnimationTree(
        bool oversampling,
        float duration = 2f,
        string transformTracksName = "TransformTracks",
        string positionCurveName = "PositionCurve",
        bool activeInitialPlacement = false,
        bool nonFiniteInitialPlacement = false,
        bool relocateGroupArray = true,
        bool relocateGroupEntry = true,
        int accumulationFlags = 0,
        bool hasRootMotionMember = false,
        Vector3 loopTranslation = default,
        bool rootMotionReferences = false,
        string? malformedMotionPointer = null,
        uint typeTag = 0x8000000b,
        bool repeatedClip = false)
    {
        const int rootType = 0;
        const int animationType = 64;
        const int groupType = 256;
        const int trackType = 608;
        const int curveType = 768;
        const int realType = 896;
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
        var extendedType = groupTailType + 96;
        if (hasRootMotionMember)
        {
            WriteTypeMember(extendedType, Gr2MemberType.Reference, "RootMotion", realType);
            extendedType += 32;
        }
        WriteTypeMember(extendedType, Gr2MemberType.VariantReference, "ExtendedData");
        EndType(extendedType + 32);

        WriteTypeMember(trackType, Gr2MemberType.String, "Name");
        WriteTypeMember(trackType + 32, Gr2MemberType.Inline, positionCurveName, curveType);
        WriteTypeMember(trackType + 64, Gr2MemberType.Inline, "OrientationCurve", curveType);
        WriteTypeMember(trackType + 96, Gr2MemberType.Inline, "ScaleShearCurve", curveType);
        EndType(trackType + 128);

        WriteTypeMember(curveType, Gr2MemberType.Int32, "Degree");
        WriteTypeMember(curveType + 32, Gr2MemberType.ReferenceToArray, "Knots", realType);
        WriteTypeMember(curveType + 64, Gr2MemberType.ReferenceToArray, "Controls", realType);
        EndType(curveType + 96);

        WriteTypeMember(realType, Gr2MemberType.Real32, "Real32");
        EndType(realType + 32);

        Write(data, rootObject, repeatedClip ? 2u : 1u);
        Relocate(rootObject + 4, animationPointers);
        Relocate(animationPointers, animationObject);
        if (repeatedClip) Relocate(animationPointers + 4, animationObject);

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
        var groupTail = groupObject + (activeInitialPlacement ? 96 : 28);
        Write(data, groupTail, unchecked((uint)accumulationFlags));
        WriteSingle(data, groupTail + 4, loopTranslation.X);
        WriteSingle(data, groupTail + 8, loopTranslation.Y);
        WriteSingle(data, groupTail + 12, loopTranslation.Z);
        if (rootMotionReferences)
        {
            Relocate(groupTail + 16, data.Length - 1);
            if (hasRootMotionMember) Relocate(groupTail + 20, data.Length - 2);
        }
        if (malformedMotionPointer is not null)
            Write(data, groupTail + (malformedMotionPointer == "RootMotion" ? 20 : 16), 0xbaadf00d);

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
            TypeTag = typeTag,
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

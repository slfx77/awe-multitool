namespace AweMultitool.Core.Formats.Granny;

/// <summary>Identifies the clip and track group layouts supported by the Granny 2 animation reader.</summary>
internal static class Gr2AnimationSchema
{
    internal static bool IsClipSchema(
        IReadOnlyList<Gr2TypeMember> members, int size, bool oversampling)
    {
        var expectedCount = oversampling ? 5 : 4;
        if (size != (oversampling ? 24 : 20) || members.Count != expectedCount ||
            !IsMember(members[0], "Name", Gr2MemberType.String, 0, 4) ||
            !IsMember(members[1], "Duration", Gr2MemberType.Real32, 4, 4) ||
            !IsMember(members[2], "TimeStep", Gr2MemberType.Real32, 8, 4))
        {
            return false;
        }

        var groups = oversampling ? 4 : 3;
        return (!oversampling ||
                IsMember(members[3], "Oversampling", Gr2MemberType.Real32, 12, 4)) &&
               IsMember(
                   members[groups],
                   "TrackGroups",
                   Gr2MemberType.ArrayOfReferences,
                   oversampling ? 16 : 12,
                   8);
    }

    internal static bool IsTrackGroupSchema(Gr2TypeDefinition type)
    {
        var members = type.Members;
        if (members.Count < 8 ||
            !IsMember(members[0], "Name", Gr2MemberType.String, 0, 4))
        {
            return false;
        }

        return members.Count switch
        {
            8 => type.Size == 56 &&
                 IsScalarTrackPrefix(members) &&
                 IsMember(members[3], "TextTracks", Gr2MemberType.ReferenceToArray, 20, 8) &&
                 IsTrackGroupTail(members, 4, 28, false),
            9 => type.Size == 124 &&
                 IsScalarTrackPrefix(members) &&
                 IsMember(members[3], "TextTracks", Gr2MemberType.ReferenceToArray, 20, 8) &&
                 IsMember(members[4], "InitialPlacement", Gr2MemberType.Transform, 28, 68) &&
                 IsTrackGroupTail(members, 5, 96, false),
            10 => type.Size == 128 &&
                  IsScalarTrackPrefix(members) &&
                  IsMember(members[3], "TextTracks", Gr2MemberType.ReferenceToArray, 20, 8) &&
                  IsMember(members[4], "InitialPlacement", Gr2MemberType.Transform, 28, 68) &&
                  IsTrackGroupTail(members, 5, 96, true),
            11 => type.Size == 136 &&
                  IsMember(members[1], "VectorTracks", Gr2MemberType.ReferenceToArray, 4, 8) &&
                  IsMember(members[2], "TransformTracks", Gr2MemberType.ReferenceToArray, 12, 8) &&
                  IsMember(
                      members[3], "TransformLODErrors", Gr2MemberType.ReferenceToArray, 20, 8) &&
                  IsMember(members[4], "TextTracks", Gr2MemberType.ReferenceToArray, 28, 8) &&
                  IsMember(members[5], "InitialPlacement", Gr2MemberType.Transform, 36, 68) &&
                  IsTrackGroupTail(members, 6, 104, true),
            _ => false
        };
    }

    private static bool IsScalarTrackPrefix(IReadOnlyList<Gr2TypeMember> members)
    {
        return IsMember(members[1], "ScalarTracks", Gr2MemberType.ReferenceToArray, 4, 8) &&
               IsMember(members[2], "TransformTracks", Gr2MemberType.ReferenceToArray, 12, 8);
    }

    private static bool IsTrackGroupTail(
        IReadOnlyList<Gr2TypeMember> members, int start, int offset, bool rootMotion)
    {
        if (!IsMember(
                members[start], "AccumulationFlags", Gr2MemberType.Int32, offset, 4) ||
            !IsMember(
                members[start + 1],
                "LoopTranslation",
                Gr2MemberType.Real32,
                offset + 4,
                12,
                3) ||
            !IsMember(
                members[start + 2], "PeriodicLoop", Gr2MemberType.Reference, offset + 16, 4))
        {
            return false;
        }

        var extendedData = start + 3;
        if (rootMotion)
        {
            if (!IsMember(
                    members[extendedData],
                    "RootMotion",
                    Gr2MemberType.Reference,
                    offset + 20,
                    4))
            {
                return false;
            }

            extendedData++;
        }

        return IsMember(
            members[extendedData],
            "ExtendedData",
            Gr2MemberType.VariantReference,
            offset + (rootMotion ? 24 : 20),
            8);
    }

    internal static bool IsMember(
        Gr2TypeMember member,
        string name,
        Gr2MemberType type,
        int objectOffset,
        int size,
        int arrayWidth = 0)
    {
        return string.Equals(member.Name, name, StringComparison.Ordinal) &&
               member.Type == type &&
               member.ArrayWidth == arrayWidth &&
               member.ElementCount == (arrayWidth == 0 ? 1 : arrayWidth) &&
               member.ObjectOffset == objectOffset &&
               member.Size == size;
    }
}

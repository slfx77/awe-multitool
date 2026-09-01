using System.Buffers.Binary;
using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Reads the reflected semantic animation records carried by a Granny 2 file.</summary>
internal static class Gr2AnimationReader
{
    /// <summary>Reads every root animation, or an empty list when the root has none.</summary>
    public static IReadOnlyList<Gr2AnimationClip> Read(Gr2TypeTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var animationsMember = FindMember(tree.RootObject, "Animations");
        if (animationsMember is null)
        {
            return [];
        }

        if (!IsMember(
                animationsMember.Definition,
                "Animations",
                Gr2MemberType.ArrayOfReferences,
                animationsMember.Definition.ObjectOffset,
                8))
        {
            throw tree.Invalid("root member 'Animations' is not an array of references");
        }

        return ReadObjects(animationsMember, "Animations", ReadClip);
    }

    private static Gr2AnimationClip ReadClip(Gr2Object value)
    {
        var members = value.Type.Members;
        var hasOversampling = IsClipSchema(members, value.Type.Size, oversampling: true);
        if (!hasOversampling && !IsClipSchema(members, value.Type.Size, oversampling: false))
        {
            throw Invalid(value, "animation does not have a recognized reflected schema");
        }

        var duration = value["Duration"].ReadSingle();
        var timeStep = value["TimeStep"].ReadSingle();
        if (!float.IsFinite(duration) || duration < 0)
        {
            throw Invalid(value, $"animation has invalid duration {duration}");
        }

        if (!float.IsFinite(timeStep) || timeStep <= 0)
        {
            throw Invalid(value, $"animation has invalid time step {timeStep}");
        }

        if (hasOversampling)
        {
            var oversampling = value["Oversampling"].ReadSingle();
            if (!float.IsFinite(oversampling) || oversampling < 0)
            {
                throw Invalid(value, $"animation has invalid oversampling {oversampling}");
            }
        }

        return new Gr2AnimationClip(
            value["Name"].ReadString(),
            duration,
            timeStep,
            ReadObjects(value["TrackGroups"], "TrackGroups", ReadTrackGroup));
    }

    private static Gr2AnimationTrackGroup ReadTrackGroup(Gr2Object value)
    {
        if (!IsTrackGroupSchema(value.Type))
        {
            throw Invalid(value, "track group does not have a recognized reflected schema");
        }

        return new Gr2AnimationTrackGroup(
            value["Name"].ReadString(),
            ReadInitialPlacement(value),
            ReadObjects(value["TransformTracks"], "TransformTracks", ReadTransformTrack));
    }

    private static Matrix4x4 ReadInitialPlacement(Gr2Object value)
    {
        var member = FindMember(value, "InitialPlacement");
        if (member is null || member.Definition.Type != Gr2MemberType.Transform ||
            member.Definition.Size != 68)
        {
            return Matrix4x4.Identity;
        }

        var bytes = member.ReadRaw().Span;
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var translation = Vector3.Zero;
        var rotation = Quaternion.Identity;
        var scaleShear = Matrix4x4.Identity;

        if ((flags & 1) != 0)
        {
            translation = new Vector3(F32(bytes, 4), F32(bytes, 8), F32(bytes, 12));
            if (!IsFinite(translation))
            {
                throw Invalid(value, "InitialPlacement translation is non-finite");
            }
        }

        if ((flags & 2) != 0)
        {
            var raw = new Quaternion(
                F32(bytes, 16), F32(bytes, 20), F32(bytes, 24), F32(bytes, 28));
            if (!IsFinite(raw))
            {
                throw Invalid(value, "InitialPlacement orientation is non-finite");
            }

            rotation = raw.LengthSquared() > 1e-12f
                ? Quaternion.Normalize(raw)
                : Quaternion.Identity;
        }

        if ((flags & 4) != 0)
        {
            scaleShear = new Matrix4x4(
                F32(bytes, 32), F32(bytes, 36), F32(bytes, 40), 0,
                F32(bytes, 44), F32(bytes, 48), F32(bytes, 52), 0,
                F32(bytes, 56), F32(bytes, 60), F32(bytes, 64), 0,
                0, 0, 0, 1);
            if (!IsFinite(scaleShear))
            {
                throw Invalid(value, "InitialPlacement scale/shear is non-finite");
            }
        }

        var result = scaleShear * Matrix4x4.CreateFromQuaternion(rotation) *
            Matrix4x4.CreateTranslation(translation);
        if (!IsFinite(result))
        {
            throw Invalid(value, "InitialPlacement transform is non-finite");
        }

        return result;
    }

    private static Gr2TransformTrack ReadTransformTrack(Gr2Object value)
    {
        var members = value.Type.Members;
        if (value.Type.Size != 64 || members.Count != 4 ||
            !IsMember(members[0], "Name", Gr2MemberType.String, 0, 4) ||
            !IsMember(members[1], "PositionCurve", Gr2MemberType.Inline, 4, 20) ||
            !IsMember(members[2], "OrientationCurve", Gr2MemberType.Inline, 24, 20) ||
            !IsMember(members[3], "ScaleShearCurve", Gr2MemberType.Inline, 44, 20))
        {
            throw Invalid(value, "transform track does not have the exact reflected schema");
        }

        return new Gr2TransformTrack(
            value["Name"].ReadString(),
            Gr2AnimationCurve.Read(value["PositionCurve"].ReadObject()!, 3),
            Gr2AnimationCurve.Read(value["OrientationCurve"].ReadObject()!, 4),
            Gr2AnimationCurve.Read(value["ScaleShearCurve"].ReadObject()!, 9));
    }

    private static bool IsClipSchema(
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

    private static bool IsTrackGroupSchema(Gr2TypeDefinition type)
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
                IsTrackGroupTail(members, 4, 28, rootMotion: false),
            9 => type.Size == 124 &&
                IsScalarTrackPrefix(members) &&
                IsMember(members[3], "TextTracks", Gr2MemberType.ReferenceToArray, 20, 8) &&
                IsMember(members[4], "InitialPlacement", Gr2MemberType.Transform, 28, 68) &&
                IsTrackGroupTail(members, 5, 96, rootMotion: false),
            10 => type.Size == 128 &&
                IsScalarTrackPrefix(members) &&
                IsMember(members[3], "TextTracks", Gr2MemberType.ReferenceToArray, 20, 8) &&
                IsMember(members[4], "InitialPlacement", Gr2MemberType.Transform, 28, 68) &&
                IsTrackGroupTail(members, 5, 96, rootMotion: true),
            11 => type.Size == 136 &&
                IsMember(members[1], "VectorTracks", Gr2MemberType.ReferenceToArray, 4, 8) &&
                IsMember(members[2], "TransformTracks", Gr2MemberType.ReferenceToArray, 12, 8) &&
                IsMember(
                    members[3], "TransformLODErrors", Gr2MemberType.ReferenceToArray, 20, 8) &&
                IsMember(members[4], "TextTracks", Gr2MemberType.ReferenceToArray, 28, 8) &&
                IsMember(members[5], "InitialPlacement", Gr2MemberType.Transform, 36, 68) &&
                IsTrackGroupTail(members, 6, 104, rootMotion: true),
            _ => false,
        };
    }

    private static bool IsScalarTrackPrefix(IReadOnlyList<Gr2TypeMember> members) =>
        IsMember(members[1], "ScalarTracks", Gr2MemberType.ReferenceToArray, 4, 8) &&
        IsMember(members[2], "TransformTracks", Gr2MemberType.ReferenceToArray, 12, 8);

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
                arrayWidth: 3) ||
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

    private static T[] ReadObjects<T>(
        Gr2ObjectMember member, string description, Func<Gr2Object, T> read)
    {
        var values = member.ReadObjects();
        var result = new T[values.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var value = values[index] ?? throw member.Owner.Tree.Invalid(
                $"{description} at {member.Address} contains a null entry at index {index}");
            result[index] = read(value);
        }

        return result;
    }

    private static Gr2ObjectMember? FindMember(Gr2Object value, string name)
    {
        for (var index = 0; index < value.Type.Members.Count; index++)
        {
            if (string.Equals(value.Type.Members[index].Name, name, StringComparison.Ordinal))
            {
                return value.Members[index];
            }
        }

        return null;
    }

    private static bool IsMember(
        Gr2TypeMember member,
        string name,
        Gr2MemberType type,
        int objectOffset,
        int size,
        int arrayWidth = 0) =>
        string.Equals(member.Name, name, StringComparison.Ordinal) &&
        member.Type == type &&
        member.ArrayWidth == arrayWidth &&
        member.ElementCount == (arrayWidth == 0 ? 1 : arrayWidth) &&
        member.ObjectOffset == objectOffset &&
        member.Size == size;

    private static float F32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsFinite(Quaternion value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) &&
        float.IsFinite(value.Z) && float.IsFinite(value.W);

    private static bool IsFinite(Matrix4x4 value) =>
        float.IsFinite(value.M11) && float.IsFinite(value.M12) &&
        float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
        float.IsFinite(value.M21) && float.IsFinite(value.M22) &&
        float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
        float.IsFinite(value.M31) && float.IsFinite(value.M32) &&
        float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
        float.IsFinite(value.M41) && float.IsFinite(value.M42) &&
        float.IsFinite(value.M43) && float.IsFinite(value.M44);

    private static InvalidDataException Invalid(Gr2Object value, string detail) =>
        value.Tree.Invalid($"object at {value.Address}: {detail}");
}

/// <summary>One reflected Granny 2 animation and its transform track groups.</summary>
internal sealed record Gr2AnimationClip(
    string? Name,
    float Duration,
    float TimeStep,
    IReadOnlyList<Gr2AnimationTrackGroup> TrackGroups);

/// <summary>A named target skeleton and its transform tracks.</summary>
internal sealed record Gr2AnimationTrackGroup(
    string? Name,
    Matrix4x4 InitialPlacement,
    IReadOnlyList<Gr2TransformTrack> TransformTracks);

/// <summary>The three independently timed transform curves for one named bone.</summary>
internal sealed record Gr2TransformTrack(
    string? Name,
    Gr2AnimationCurve PositionCurve,
    Gr2AnimationCurve OrientationCurve,
    Gr2AnimationCurve ScaleShearCurve);

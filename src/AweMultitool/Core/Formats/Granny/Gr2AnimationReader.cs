using System.Buffers.Binary;
using System.Numerics;
using Slfx77.Multitool.Core.Models;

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

        return ReadObjects(
            animationsMember,
            "Animations",
            static (value, index) => ReadClip(value, index));
    }

    private static Gr2AnimationClip ReadClip(Gr2Object value, int clipIndex)
    {
        var indexedPath = $"clip[{clipIndex}]";
        var members = value.Type.Members;
        var hasOversampling = IsClipSchema(members, value.Type.Size, true);
        if (!hasOversampling && !IsClipSchema(members, value.Type.Size, false))
        {
            throw Invalid(
                value,
                $"{indexedPath}: animation does not have a recognized reflected schema");
        }

        var name = ReadString(value["Name"], indexedPath);
        var clipPath = PathSegment("clip", clipIndex, name);
        var duration = value["Duration"].ReadSingle();
        var timeStep = value["TimeStep"].ReadSingle();
        if (!float.IsFinite(duration) || duration < 0)
        {
            throw Invalid(value, $"{clipPath}: animation has invalid duration {duration}");
        }

        if (!float.IsFinite(timeStep) || timeStep <= 0)
        {
            throw Invalid(value, $"{clipPath}: animation has invalid time step {timeStep}");
        }

        if (hasOversampling)
        {
            var oversampling = value["Oversampling"].ReadSingle();
            if (!float.IsFinite(oversampling) || oversampling < 0)
            {
                throw Invalid(
                    value,
                    $"{clipPath}: animation has invalid oversampling {oversampling}");
            }
        }

        return new Gr2AnimationClip(
            SourceLocation(value, clipPath),
            name,
            duration,
            timeStep,
            ReadObjects(
                value["TrackGroups"],
                $"{clipPath}/TrackGroups",
                (group, index) => ReadTrackGroup(group, index, clipPath)));
    }

    private static Gr2AnimationTrackGroup ReadTrackGroup(
        Gr2Object value, int groupIndex, string clipPath)
    {
        var indexedPath = $"{clipPath}/group[{groupIndex}]";
        if (!IsTrackGroupSchema(value.Type))
        {
            throw Invalid(
                value,
                $"{indexedPath}: track group does not have a recognized reflected schema");
        }

        var name = ReadString(value["Name"], indexedPath);
        var groupPath = $"{clipPath}/{PathSegment("group", groupIndex, name)}";
        var placement = ReadInitialPlacement(value, groupPath, out var rawPlacement, out var rawLimitation);
        return new Gr2AnimationTrackGroup(
            name,
            placement,
            ReadObjects(
                value["TransformTracks"],
                $"{groupPath}/TransformTracks",
                (track, index) => ReadTransformTrack(track, index, groupPath)))
        {
            AccumulationFlags = value["AccumulationFlags"].ReadInt32(),
            RootMotion = ReadRootMotionMetadata(value),
            RawInitialPlacement = rawPlacement,
            RawInitialPlacementLimitation = rawLimitation
        };
    }

    /// <summary>Copies stored loop fields and separately records qualified SDK conversion behavior.</summary>
    /// <param name="value">A group whose complete reflected schema has already been recognized.</param>
    /// <returns>Original scalar and pointer metadata, or unknown when a previously ignored pointer has no relocation.</returns>
    private static Gr2RootMotionMetadata? ReadRootMotionMetadata(Gr2Object value)
    {
        var translation = value["LoopTranslation"];
        var loopTranslation = new Vector3(translation.ReadSingle(0), translation.ReadSingle(1), translation.ReadSingle(2));
        var rootMotion = FindMember(value, "RootMotion");
        try
        {
            return new Gr2RootMotionMetadata(loopTranslation,
                value.Tree.File.ReadPointer(value["PeriodicLoop"].Address), rootMotion is not null,
                rootMotion is null ? null : value.Tree.File.ReadPointer(rootMotion.Address))
            {
                // The measured SDK 2.4 converter initializes a missing Reference member to null.
                // Keep the absent source member explicit; only this complete legacy schema and tag
                // are qualified here. See docs/granny2-idle-evidence.md for the two-SDK comparison.
                Conversion = rootMotion is null && value.Type.Members.Count == 9 && value.Type.Size == 124 &&
                             value.Tree.File.Container.TypeTag == 0x8000000f
                    ? Gr2RootMotionConversion.Granny24010Legacy124Null
                    : Gr2RootMotionConversion.Unknown
            };
        }
        catch (InvalidDataException)
        {
            // These pointer slots were not needed by compatibility decoding. A stale native value
            // must remain unknown metadata rather than rejecting that path or inventing a null pointer.
            return null;
        }
    }

    /// <summary>Preserves the compatibility placement and separately retains original native components when qualified.</summary>
    /// <param name="value">The existing reflected track group.</param>
    /// <param name="groupPath">The original diagnostic identity.</param>
    /// <param name="rawPlacement">Original components, or null on explicit native retention refusal.</param>
    /// <param name="rawLimitation">The native retention refusal, without changing legacy acceptance.</param>
    /// <returns>The unchanged compatibility placement matrix.</returns>
    private static Matrix4x4 ReadInitialPlacement(Gr2Object value, string groupPath,
        out SceneGranny2Frame? rawPlacement, out string? rawLimitation)
    {
        rawPlacement = null;
        rawLimitation = null;
        var member = FindMember(value, "InitialPlacement");
        if (member is null)
        {
            rawPlacement = new SceneGranny2Frame(SceneGrannySrt.Identity, SceneGranny2TransformComponents.None,
                SceneGranny2Precision.Pc24);
            return Matrix4x4.Identity;
        }
        if (member.Definition.Type != Gr2MemberType.Transform || member.Definition.Size != 68)
        {
            rawLimitation = $"{groupPath}: original group placement has an unsupported reflected layout.";
            return Matrix4x4.Identity;
        }

        var bytes = member.ReadRaw().Span;
        try
        {
            rawPlacement = Gr2SrtCurvePreparation.ReadFrame(bytes, SceneGranny2Precision.Pc24);
        }
        catch (ArgumentException exception)
        {
            rawLimitation = $"{groupPath}: original group placement cannot form a native frame: {exception.Message}";
        }
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var translation = Vector3.Zero;
        var rotation = Quaternion.Identity;
        var scaleShear = Matrix4x4.Identity;

        if ((flags & 1) != 0)
        {
            translation = new Vector3(F32(bytes, 4), F32(bytes, 8), F32(bytes, 12));
            if (!IsFinite(translation))
            {
                throw Invalid(
                    value,
                    $"{groupPath}: InitialPlacement translation is non-finite at " +
                    NonFiniteComponent(translation));
            }
        }

        if ((flags & 2) != 0)
        {
            var raw = new Quaternion(
                F32(bytes, 16), F32(bytes, 20), F32(bytes, 24), F32(bytes, 28));
            if (!IsFinite(raw))
            {
                throw Invalid(
                    value,
                    $"{groupPath}: InitialPlacement orientation is non-finite at " +
                    NonFiniteComponent(raw));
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
                throw Invalid(
                    value,
                    $"{groupPath}: InitialPlacement scale/shear is non-finite at " +
                    NonFiniteComponent(scaleShear));
            }
        }

        var result = scaleShear * Matrix4x4.CreateFromQuaternion(rotation) *
                     Matrix4x4.CreateTranslation(translation);
        if (!IsFinite(result))
        {
            throw Invalid(
                value,
                $"{groupPath}: InitialPlacement transform is non-finite at " +
                NonFiniteComponent(result));
        }

        return result;
    }

    private static Gr2TransformTrack ReadTransformTrack(
        Gr2Object value, int trackIndex, string groupPath)
    {
        var indexedPath = $"{groupPath}/track[{trackIndex}]";
        var members = value.Type.Members;
        if (value.Type.Size != 64 || members.Count != 4 ||
            !IsMember(members[0], "Name", Gr2MemberType.String, 0, 4) ||
            !IsMember(members[1], "PositionCurve", Gr2MemberType.Inline, 4, 20) ||
            !IsMember(members[2], "OrientationCurve", Gr2MemberType.Inline, 24, 20) ||
            !IsMember(members[3], "ScaleShearCurve", Gr2MemberType.Inline, 44, 20))
        {
            throw Invalid(
                value,
                $"{indexedPath}: transform track does not have the exact reflected schema");
        }

        var name = ReadString(value["Name"], indexedPath);
        var trackPath = $"{groupPath}/{PathSegment("track", trackIndex, name)}";
        return new Gr2TransformTrack(
            name,
            Gr2AnimationCurve.Read(
                value["PositionCurve"].ReadObject()!, 3, $"{trackPath}/PositionCurve"),
            Gr2AnimationCurve.Read(
                value["OrientationCurve"].ReadObject()!, 4, $"{trackPath}/OrientationCurve"),
            Gr2AnimationCurve.Read(
                value["ScaleShearCurve"].ReadObject()!, 9, $"{trackPath}/ScaleShearCurve"));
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

    private static T[] ReadObjects<T>(
        Gr2ObjectMember member, string description, Func<Gr2Object, int, T> read)
    {
        Gr2ObjectList values;
        try
        {
            values = member.ReadObjects();
        }
        catch (InvalidDataException error)
        {
            throw Contextualize(
                member.Owner.Tree,
                $"{description} at {member.Address}",
                error);
        }

        var result = new T[values.Count];
        for (var index = 0; index < result.Length; index++)
        {
            Gr2Object? value;
            try
            {
                value = values[index];
            }
            catch (InvalidDataException error)
            {
                throw Contextualize(
                    member.Owner.Tree,
                    $"{description}[{index}] at {member.Address}",
                    error);
            }

            if (value is null)
            {
                throw member.Owner.Tree.Invalid(
                    $"{description} at {member.Address} contains a null entry at index {index}");
            }

            result[index] = read(value, index);
        }

        return result;
    }

    private static string? ReadString(Gr2ObjectMember member, string semanticPath)
    {
        try
        {
            return member.ReadString();
        }
        catch (InvalidDataException error)
        {
            throw Contextualize(
                member.Owner.Tree,
                $"{semanticPath}/Name at {member.Address}",
                error);
        }
    }

    private static string PathSegment(string kind, int index, string? name)
    {
        return name is null
            ? $"{kind}[{index}] <unnamed>"
            : $"{kind}[{index}] '{name.Replace("'", "''")}'";
    }

    private static string SourceLocation(Gr2Object value, string semanticPath)
    {
        return $"{value.Tree.File.Container.Name}: {semanticPath} at section " +
               $"{value.Address.Section}, offset 0x{value.Address.Offset:x}";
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
        int arrayWidth = 0)
    {
        return string.Equals(member.Name, name, StringComparison.Ordinal) &&
               member.Type == type &&
               member.ArrayWidth == arrayWidth &&
               member.ElementCount == (arrayWidth == 0 ? 1 : arrayWidth) &&
               member.ObjectOffset == objectOffset &&
               member.Size == size;
    }

    private static float F32(ReadOnlySpan<byte> bytes, int offset)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);
    }

    private static bool IsFinite(Vector3 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }

    private static bool IsFinite(Quaternion value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) &&
               float.IsFinite(value.Z) && float.IsFinite(value.W);
    }

    private static bool IsFinite(Matrix4x4 value)
    {
        return float.IsFinite(value.M11) && float.IsFinite(value.M12) &&
               float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
               float.IsFinite(value.M21) && float.IsFinite(value.M22) &&
               float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
               float.IsFinite(value.M31) && float.IsFinite(value.M32) &&
               float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
               float.IsFinite(value.M41) && float.IsFinite(value.M42) &&
               float.IsFinite(value.M43) && float.IsFinite(value.M44);
    }

    private static string NonFiniteComponent(Vector3 value)
    {
        if (!float.IsFinite(value.X))
        {
            return $"X ({NonFiniteKind(value.X)})";
        }

        if (!float.IsFinite(value.Y))
        {
            return $"Y ({NonFiniteKind(value.Y)})";
        }

        return $"Z ({NonFiniteKind(value.Z)})";
    }

    private static string NonFiniteComponent(Quaternion value)
    {
        if (!float.IsFinite(value.X))
        {
            return $"X ({NonFiniteKind(value.X)})";
        }

        if (!float.IsFinite(value.Y))
        {
            return $"Y ({NonFiniteKind(value.Y)})";
        }

        if (!float.IsFinite(value.Z))
        {
            return $"Z ({NonFiniteKind(value.Z)})";
        }

        return $"W ({NonFiniteKind(value.W)})";
    }

    private static string NonFiniteComponent(Matrix4x4 value)
    {
        var components = new (string Name, float Value)[]
        {
            ("M11", value.M11), ("M12", value.M12), ("M13", value.M13), ("M14", value.M14),
            ("M21", value.M21), ("M22", value.M22), ("M23", value.M23), ("M24", value.M24),
            ("M31", value.M31), ("M32", value.M32), ("M33", value.M33), ("M34", value.M34),
            ("M41", value.M41), ("M42", value.M42), ("M43", value.M43), ("M44", value.M44)
        };
        var component = components.FirstOrDefault(static component =>
            !float.IsFinite(component.Value));
        if (component.Name is not null)
        {
            return $"{component.Name} ({NonFiniteKind(component.Value)})";
        }

        return "an unknown component";
    }

    private static string NonFiniteKind(float value)
    {
        if (float.IsNaN(value))
        {
            return "NaN";
        }

        return float.IsPositiveInfinity(value) ? "+Infinity" : "-Infinity";
    }

    private static InvalidDataException Contextualize(
        Gr2TypeTree tree, string semanticPath, InvalidDataException error)
    {
        var fileName = tree.File.Container.Name;
        var detail = error.Message;
        var prefix = fileName + ": ";
        if (detail.StartsWith(prefix, StringComparison.Ordinal))
        {
            detail = detail[prefix.Length..];
        }

        return new InvalidDataException($"{fileName}: {semanticPath}: {detail}", error);
    }

    private static InvalidDataException Invalid(Gr2Object value, string detail)
    {
        return value.Tree.Invalid($"object at {value.Address}: {detail}");
    }
}

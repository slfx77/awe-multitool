using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Serializes one root-motion clip with exact group placement and two authored source samples.</summary>
internal sealed class Gr2RootPlacementFixture
{
    private static readonly float[] Position = [0, 0, 0, 4, 0, 0];
    private static readonly float[] Orientation = [0, 0, 0, 1, 0, 0, MathF.Sqrt(.5f), MathF.Sqrt(.5f)];
    private static readonly byte[] Magic =
        [0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f, 0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0x00, 0x1e];
    private readonly byte[] _section = new byte[4096];
    private readonly List<(int Source, int Target)> _relocations = [];
    private int _nextString = 2048;

    /// <summary>Creates a complete uncompressed GR2 with a two-second clip sampled only at zero and two seconds.</summary>
    /// <param name="groupPlacement">Exact group placement, or identity when omitted.</param>
    /// <param name="placementFlags">Authored active-component mask; suppressed components remain stored.</param>
    /// <param name="emptyRootTrack">Whether all position, orientation and scale/shear curves are empty.</param>
    /// <param name="childTrackOnly">Whether to target Bone_28 instead of the Bone_00 root.</param>
    /// <param name="splitRootTracks">Whether separate same-name records supply position and orientation.</param>
    /// <param name="accumulationFlags">The exact group controller policy, independent of transform component flags.</param>
    /// <returns>Owned file bytes accepted by the production container and animation readers.</returns>
    internal static byte[] Create(Matrix4x4? groupPlacement = null, uint placementFlags = 7,
        bool emptyRootTrack = false, bool childTrackOnly = false, bool splitRootTracks = false, int accumulationFlags = 0)
    {
        var fixture = new Gr2RootPlacementFixture();
        fixture.WriteTypes();
        fixture.WriteObjects(groupPlacement ?? Matrix4x4.Identity, placementFlags,
            emptyRootTrack, childTrackOnly, splitRootTracks, accumulationFlags);
        return fixture.Serialize();
    }

    /// <summary>Writes the supported 124-byte track-group schema with InitialPlacement at object offset twenty-eight.</summary>
    private void WriteTypes()
    {
        Member(0, Gr2MemberType.ArrayOfReferences, "Animations", 64);
        Member(64, Gr2MemberType.String, "Name");
        Member(96, Gr2MemberType.Real32, "Duration");
        Member(128, Gr2MemberType.Real32, "TimeStep");
        Member(160, Gr2MemberType.ArrayOfReferences, "TrackGroups", 256);
        Member(256, Gr2MemberType.String, "Name");
        Member(288, Gr2MemberType.ReferenceToArray, "ScalarTracks", 864);
        Member(320, Gr2MemberType.ReferenceToArray, "TransformTracks", 576);
        Member(352, Gr2MemberType.ReferenceToArray, "TextTracks", 864);
        Member(384, Gr2MemberType.Transform, "InitialPlacement");
        Member(416, Gr2MemberType.Int32, "AccumulationFlags");
        Member(448, Gr2MemberType.Real32, "LoopTranslation", arrayWidth: 3);
        Member(480, Gr2MemberType.Reference, "PeriodicLoop", 864);
        Member(512, Gr2MemberType.VariantReference, "ExtendedData");
        Member(576, Gr2MemberType.String, "Name");
        Member(608, Gr2MemberType.Inline, "PositionCurve", 736);
        Member(640, Gr2MemberType.Inline, "OrientationCurve", 736);
        Member(672, Gr2MemberType.Inline, "ScaleShearCurve", 736);
        Member(736, Gr2MemberType.Int32, "Degree");
        Member(768, Gr2MemberType.ReferenceToArray, "Knots", 864);
        Member(800, Gr2MemberType.ReferenceToArray, "Controls", 864);
        Member(864, Gr2MemberType.Real32, "Real32");
        // Every schema ends at its next zero-filled thirty-two-byte member record.
    }

    /// <summary>Writes one clip, one group and one or two complete sixty-four-byte transform-track records.</summary>
    /// <param name="placement">The exact group matrix before component flags are applied by the reader.</param>
    /// <param name="flags">The authored transform component mask.</param>
    /// <param name="empty">Whether to leave all curve records empty.</param>
    /// <param name="childOnly">Whether the single target name is Bone_28.</param>
    /// <param name="split">Whether to store position and orientation in separate same-name tracks.</param>
    /// <param name="accumulationFlags">The original controller flags serialized without interpretation.</param>
    private void WriteObjects(Matrix4x4 placement, uint flags, bool empty, bool childOnly, bool split, int accumulationFlags)
    {
        UInt32(_section, 1024, 1);
        Relocate(1028, 1040);
        Relocate(1040, 1056);
        Relocate(1056, String("root-placement"));
        Single(_section, 1060, 2);
        Single(_section, 1064, 2);
        UInt32(_section, 1068, 1);
        Relocate(1072, 1088);
        Relocate(1088, 1120);
        Relocate(1120, String("Bone_00"));
        UInt32(_section, 1132, split ? 2u : 1u);
        Relocate(1136, 1280);
        Transform(1148, placement, flags);
        UInt32(_section, 1216, unchecked((uint)accumulationFlags));
        Single(_section, 1444, 2);
        for (var index = 0; index < Position.Length; index++) Single(_section, 1456 + index * 4, Position[index]);
        for (var index = 0; index < Orientation.Length; index++) Single(_section, 1488 + index * 4, Orientation[index]);
        for (var index = 0; index < (split ? 2 : 1); index++)
        {
            var track = 1280 + index * 64;
            Relocate(track, String(childOnly ? "Bone_28" : "Bone_00"));
            if (empty) continue;
            if (index == 0) Curve(track + 4, 1456, Position.Length);
            if (!split || index == 1) Curve(track + 24, 1488, Orientation.Length);
        }
    }

    /// <summary>Writes a degree-one curve sharing the exact zero and two-second knot domain.</summary>
    /// <param name="offset">The inline twenty-byte curve object.</param>
    /// <param name="controls">The first stored scalar control.</param>
    /// <param name="count">The complete scalar control count.</param>
    private void Curve(int offset, int controls, int count)
    {
        UInt32(_section, offset, 1);
        UInt32(_section, offset + 4, 2);
        Relocate(offset + 8, 1440);
        UInt32(_section, offset + 12, (uint)count);
        Relocate(offset + 16, controls);
    }

    /// <summary>Stores translation and a complete scale/shear matrix with identity quaternion, without decomposition.</summary>
    /// <param name="offset">The sixty-eight-byte transform object.</param>
    /// <param name="matrix">The exact authored affine placement.</param>
    /// <param name="flags">The active-component mask retained independently of its values.</param>
    private void Transform(int offset, Matrix4x4 matrix, uint flags)
    {
        UInt32(_section, offset, flags);
        Single(_section, offset + 4, matrix.M41);
        Single(_section, offset + 8, matrix.M42);
        Single(_section, offset + 12, matrix.M43);
        Single(_section, offset + 28, 1);
        ReadOnlySpan<float> linear = [matrix.M11, matrix.M12, matrix.M13,
            matrix.M21, matrix.M22, matrix.M23, matrix.M31, matrix.M32, matrix.M33];
        for (var index = 0; index < linear.Length; index++) Single(_section, offset + 32 + index * 4, linear[index]);
    }

    /// <summary>Writes one reflected member and its owned schema/name pointer relocations.</summary>
    /// <param name="offset">The thirty-two-byte member record.</param>
    /// <param name="type">The canonical Granny field kind.</param>
    /// <param name="name">The exact reflected label.</param>
    /// <param name="referenceType">An optional referenced schema address.</param>
    /// <param name="arrayWidth">The inline scalar width, or zero for one value.</param>
    private void Member(int offset, Gr2MemberType type, string name, int? referenceType = null, int arrayWidth = 0)
    {
        UInt32(_section, offset, (uint)type);
        Relocate(offset + 4, String(name));
        if (referenceType is { } target) Relocate(offset + 8, target);
        UInt32(_section, offset + 12, (uint)arrayWidth);
    }

    /// <summary>Appends one terminated ASCII fixture label.</summary>
    /// <param name="value">The source member or object name.</param>
    /// <returns>The string's section-relative byte address.</returns>
    private int String(string value)
    {
        var offset = _nextString;
        _nextString += Encoding.ASCII.GetBytes(value, _section.AsSpan(offset)) + 1;
        return offset;
    }

    /// <summary>Records one section-relative reference independently from its process-address marker.</summary>
    /// <param name="source">The pointer slot to relocate.</param>
    /// <param name="target">The referenced object or schema offset.</param>
    private void Relocate(int source, int target)
    {
        UInt32(_section, source, 0xbaadf00d);
        _relocations.Add((source, target));
    }

    /// <summary>Wraps the owned section in a strictly tiled version-six file and relocation table.</summary>
    /// <returns>Complete deterministic little-endian GR2 bytes.</returns>
    private byte[] Serialize()
    {
        const int headerSize = 0x84;
        var dataOffset = headerSize + _relocations.Count * 12;
        var file = new byte[dataOffset + _section.Length];
        Magic.CopyTo(file, 0);
        UInt32(file, 0x10, headerSize);
        UInt32(file, 0x20, 6);
        UInt32(file, 0x24, (uint)file.Length);
        UInt32(file, 0x2c, 0x38);
        UInt32(file, 0x30, 1);
        UInt32(file, 0x40, 1024);
        UInt32(file, 0x44, 0x8000000b);
        UInt32(file, 0x5c, (uint)dataOffset);
        UInt32(file, 0x60, (uint)_section.Length);
        UInt32(file, 0x64, (uint)_section.Length);
        UInt32(file, 0x68, 4);
        UInt32(file, 0x6c, (uint)_section.Length);
        UInt32(file, 0x70, (uint)_section.Length);
        UInt32(file, 0x74, headerSize);
        UInt32(file, 0x78, (uint)_relocations.Count);
        UInt32(file, 0x7c, (uint)dataOffset);
        for (var index = 0; index < _relocations.Count; index++)
        {
            var record = headerSize + index * 12;
            UInt32(file, record, (uint)_relocations[index].Source);
            UInt32(file, record + 8, (uint)_relocations[index].Target);
        }
        _section.CopyTo(file, dataOffset);
        return file;
    }

    /// <summary>Writes one exact little-endian header field, count or pointer marker.</summary>
    /// <param name="data">The owned destination buffer.</param>
    /// <param name="offset">The destination byte address.</param>
    /// <param name="value">The unchanged unsigned value.</param>
    private static void UInt32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);

    /// <summary>Writes one unchanged single-precision component.</summary>
    /// <param name="data">The owned destination buffer.</param>
    /// <param name="offset">The destination byte address.</param>
    /// <param name="value">The authored curve or placement value.</param>
    private static void Single(byte[] data, int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
}

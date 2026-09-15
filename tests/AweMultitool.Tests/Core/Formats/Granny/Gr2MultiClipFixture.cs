using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Serializes two independently timed translation clips for explicit attachment to the biologist model.</summary>
/// <remarks>Contains no imported game bytes. The reflected layouts follow the existing Granny reader
/// fixtures. Both clips target Bone_28 in the Bone_00 skeleton: X moves 0–40 over two seconds and Y
/// moves 0–80 over four seconds. Native and retained web capture therefore receive distinguishable,
/// overlapping contributions through their ordinary file-based animation adapters.</remarks>
internal sealed class Gr2MultiClipFixture
{
    private readonly byte[] _section = new byte[4096];
    private readonly List<(int Source, int Target)> _relocations = [];
    private int _nextString = 2048;

    /// <summary>Creates a complete uncompressed version-six GR2 file with owned headers and relocation records.</summary>
    /// <returns>Deterministic file bytes accepted by the production container and animation readers.</returns>
    internal static byte[] Create()
    {
        var fixture = new Gr2MultiClipFixture();
        fixture.WriteTypes();
        fixture.WriteObjects();
        return fixture.Serialize();
    }

    /// <summary>Writes the canonical reflected root, animation, group, track, curve and scalar schemas.</summary>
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
        Member(384, Gr2MemberType.Int32, "AccumulationFlags");
        Member(416, Gr2MemberType.Real32, "LoopTranslation", arrayWidth: 3);
        Member(448, Gr2MemberType.Reference, "PeriodicLoop", 864);
        Member(480, Gr2MemberType.VariantReference, "ExtendedData");

        Member(576, Gr2MemberType.String, "Name");
        Member(608, Gr2MemberType.Inline, "PositionCurve", 736);
        Member(640, Gr2MemberType.Inline, "OrientationCurve", 736);
        Member(672, Gr2MemberType.Inline, "ScaleShearCurve", 736);
        Member(736, Gr2MemberType.Int32, "Degree");
        Member(768, Gr2MemberType.ReferenceToArray, "Knots", 864);
        Member(800, Gr2MemberType.ReferenceToArray, "Controls", 864);
        Member(864, Gr2MemberType.Real32, "Real32");
        // Zero-filled 32-byte records terminate every schema at its next unoccupied slot.
    }

    /// <summary>Writes two clip/group/track instances and nonoverlapping controls in the section's object region.</summary>
    private void WriteObjects()
    {
        UInt32(_section, 1024, 2);
        Relocate(1028, 1040);
        for (var clip = 0; clip < 2; clip++)
        {
            var animation = 1056 + clip * 32;
            var groupPointer = 1120 + clip * 4;
            var group = 1152 + clip * 80;
            var track = 1344 + clip * 80;
            var knots = 1504 + clip * 8;
            var controls = 1520 + clip * 24;
            var duration = clip == 0 ? 2f : 4f;
            Relocate(1040 + clip * 4, animation);
            Relocate(animation, String(clip == 0 ? "capture-x" : "capture-y"));
            Single(_section, animation + 4, duration);
            Single(_section, animation + 8, 1f / 30f);
            UInt32(_section, animation + 12, 1);
            Relocate(animation + 16, groupPointer);
            Relocate(groupPointer, group);

            Relocate(group, String("Bone_00"));
            UInt32(_section, group + 12, 1);
            Relocate(group + 16, track);
            Relocate(track, String("Bone_28"));
            UInt32(_section, track + 4, 1); // Degree-one position curve.
            UInt32(_section, track + 8, 2);
            Relocate(track + 12, knots);
            UInt32(_section, track + 16, 6);
            Relocate(track + 20, controls);
            Single(_section, knots + 4, duration);
            Single(_section, controls + 12 + clip * 4, clip == 0 ? 40f : 80f);
            // The first position key, unused axes and empty orientation/scale curves remain zero.
        }
    }

    /// <summary>Writes a reflected 32-byte member record with explicit pointer relocations.</summary>
    /// <param name="offset">The member's offset in the section's schema region.</param>
    /// <param name="type">The canonical Granny member kind.</param>
    /// <param name="name">The exact reflected field name.</param>
    /// <param name="referenceType">A referenced schema offset, or no reference.</param>
    /// <param name="arrayWidth">The fixed inline element count, or zero for a scalar.</param>
    private void Member(int offset, Gr2MemberType type, string name, int? referenceType = null, int arrayWidth = 0)
    {
        UInt32(_section, offset, (uint)type);
        Relocate(offset + 4, String(name));
        if (referenceType is { } target) Relocate(offset + 8, target);
        UInt32(_section, offset + 12, (uint)arrayWidth);
    }

    /// <summary>Appends a terminated ASCII label to the fixture's reserved string region.</summary>
    /// <param name="value">A fixture-owned schema or object label.</param>
    /// <returns>The section-relative string address.</returns>
    private int String(string value)
    {
        var offset = _nextString;
        _nextString += Encoding.ASCII.GetBytes(value, _section.AsSpan(offset)) + 1;
        return offset;
    }

    /// <summary>Records an owning-section pointer without placing process addresses in the file.</summary>
    /// <param name="source">The aligned four-byte pointer slot.</param>
    /// <param name="target">The referenced offset in the same section.</param>
    private void Relocate(int source, int target)
    {
        UInt32(_section, source, 0xbaadf00d);
        _relocations.Add((source, target));
    }

    /// <summary>Wraps the section in the production parser's strictly tiled file/header/relocation layout.</summary>
    /// <returns>Complete version-six little-endian file bytes with one uncompressed section.</returns>
    private byte[] Serialize()
    {
        const int headerSize = 0x84;
        var dataOffset = headerSize + _relocations.Count * 12;
        var file = new byte[dataOffset + _section.Length];
        ReadOnlySpan<byte> magic =
        [
            0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f,
            0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0x00, 0x1e
        ];
        magic.CopyTo(file);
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

    /// <summary>Writes a four-byte little-endian header, count or pointer marker.</summary>
    /// <param name="data">The owned destination buffer.</param>
    /// <param name="offset">The destination byte offset.</param>
    /// <param name="value">The exact unsigned value.</param>
    private static void UInt32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);

    /// <summary>Writes a finite IEEE single-precision curve or timing component.</summary>
    /// <param name="data">The owned destination buffer.</param>
    /// <param name="offset">The destination byte offset.</param>
    /// <param name="value">The authored fixture value.</param>
    private static void Single(byte[] data, int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
}

using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>Independently encodes generation-4 fixtures shared by stream and portable browser tests.</summary>
internal static class Gen4StreamFixture
{
    /// <summary>The unrelated prefix before the borrowed payload's incoming position.</summary>
    internal const int Origin = 17;
    /// <summary>The independently calculated grid start in the mixed three-object fixture.</summary>
    internal const int GridOffset = 2082;

    /// <summary>Encodes all supported tails, duplicate properties, full-width slots and explicit Windows-1252 bytes.</summary>
    /// <param name="marked">Whether three independently positioned grid cells carry nonzero values.</param>
    /// <returns>A complete three-object level with two animation records.</returns>
    internal static byte[] MixedLevel(bool marked = true)
    {
        var sprite = Object("CGAMEOBJECT_C2DSPRITE_DERIVED", 240,
            [("Caption"u8.ToArray(), new byte[] { 0x43, 0x61, 0x66, 0xe9, 0x20, 0x80 }),
             ("caption"u8.ToArray(), new byte[] { 0x91, 0x71, 0x92 })]);
        "TRPS"u8.CopyTo(sprite);
        WriteSlot(sprite.AsSpan(132, 32), [0x63, 0x61, 0x66, 0xe9]);
        var particles = Object("CGAMEOBJECT_C3DPARTICLES_DERIVED", 0,
            [(Encoding.ASCII.GetBytes(new string('K', 32)), Encoding.ASCII.GetBytes(new string('V', 97)))]);
        "TRAP"u8.CopyTo(particles);
        var entity = Object("CGAMEOBJECT_C3DOBJECT_C3DANIMATEDOBJECT", 892);
        "IA3D"u8.CopyTo(entity);
        BinaryPrimitives.WriteUInt32LittleEndian(entity.AsSpan(174 + 712), 2);
        var bytes = Level(sprite, particles, entity);
        if (marked)
        {
            bytes[GridOffset] = 1;
            bytes[GridOffset + 3 * 512 + 2] = 4;
            bytes[^1] = 255;
        }
        return bytes;
    }

    /// <summary>Encodes a sniffable level that retains its first particle object before an unknown class tail.</summary>
    /// <returns>A two-object declaration with only one traversable object.</returns>
    internal static byte[] IncompleteLevel() => Level(
        Object("CGAMEOBJECT_C3DPARTICLES", 0), Object("CGAMEOBJECT_UNSUPPORTED", 0));

    /// <summary>Encodes a complete header, explicit object records, trailer and empty decoded grid.</summary>
    /// <param name="objects">The exact stored object records in source order.</param>
    /// <returns>The concatenated level payload without an outer container prefix.</returns>
    internal static byte[] Level(params byte[][] objects)
    {
        var bytes = new byte[40 + objects.Sum(static item => item.Length) + 1 + LevelDocument.WalkGridBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, LevelDocument.FormatVersion);
        for (var index = 0; index < 8; index++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 + index * 4), index - 1.5f);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), (uint)objects.Length);
        var offset = 40;
        foreach (var item in objects)
        {
            item.CopyTo(bytes, offset);
            offset += item.Length;
        }
        bytes[offset] = 1;
        return bytes;
    }

    /// <summary>Encodes fixed-width object slots, explicit property pairs and a caller-sized opaque class tail.</summary>
    /// <param name="className">The ASCII inheritance chain used for class-tail dispatch.</param>
    /// <param name="tailLength">The exact stored opaque tail byte count.</param>
    /// <param name="properties">Raw key and value slots, preserving full-width and Windows-1252 cases.</param>
    /// <returns>One object record without a level header or grid.</returns>
    internal static byte[] Object(string className, int tailLength, params (byte[] Key, byte[] Value)[] properties)
    {
        var bytes = new byte[174 + properties.Length * 129 + tailLength];
        "TSET"u8.CopyTo(bytes);
        WriteSlot(bytes.AsSpan(4, 128), Encoding.ASCII.GetBytes(className));
        WriteSlot(bytes.AsSpan(132, 32), "fixture"u8);
        bytes.AsSpan(164, 8).Fill(0xcc);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(172), (ushort)properties.Length);
        for (var index = 0; index < properties.Length; index++)
        {
            WriteSlot(bytes.AsSpan(174 + index * 129, 32), properties[index].Key);
            WriteSlot(bytes.AsSpan(206 + index * 129, 97), properties[index].Value);
        }
        return bytes;
    }

    /// <summary>Adds unrelated bytes before a payload so every borrowed parse starts at a nonzero origin.</summary>
    /// <param name="payload">The complete remaining stream extent.</param>
    /// <returns>The prefixed stream backing bytes.</returns>
    internal static byte[] Prefix(byte[] payload)
    {
        var bytes = new byte[Origin + payload.Length];
        bytes.AsSpan(0, Origin).Fill(0xa5);
        payload.CopyTo(bytes, Origin);
        return bytes;
    }

    /// <summary>Writes either a NUL-terminated slot with nonzero filler or an exactly full unterminated slot.</summary>
    /// <param name="slot">The independently sized serialized slot.</param>
    /// <param name="text">The exact encoded bytes before any terminator.</param>
    private static void WriteSlot(Span<byte> slot, ReadOnlySpan<byte> text)
    {
        slot.Fill(0xcd);
        text.CopyTo(slot);
        if (text.Length < slot.Length) slot[text.Length] = 0;
    }
}

using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Encodes a small independent disc fixture; the existing extraction fixture is private to its own tests.</summary>
internal sealed class DiscImageAssetSourceFixture : IDisposable
{
    private readonly ModelExportTestDirectory _directory = new();

    /// <summary>Writes duplicate root files, an empty file and nested text in independently encoded cooked or raw sectors.</summary>
    /// <param name="mode">Zero for cooked ISO, one for raw Mode 1, or two for raw Mode 2.</param>
    /// <param name="oversized">Declares the first record above the interactive budget without allocating its payload.</param>
    internal DiscImageAssetSourceFixture(int mode, bool oversized = false)
    {
        Directory.CreateDirectory(Root);
        Image = Path.Combine(Root, mode == 0 ? "fixture.iso" : "fixture track.bin");
        Payloads = [Enumerable.Range(0, 2061).Select(index => (byte)(index * 7)).ToArray(), [71, 72, 73], [], "nested text"u8.ToArray()];
        var cooked = new byte[32 * 2048];
        var pvd = cooked.AsSpan(16 * 2048, 2048);
        pvd[0] = 1;
        "CD001"u8.CopyTo(pvd[1..]);
        pvd[6] = 1;
        Record(20, 2048, true, [0]).CopyTo(pvd[156..]);
        var root = cooked.AsSpan(20 * 2048, 2048);
        var cursor = Append(root, 0, Record(20, 2048, true, [0]));
        cursor = Append(root, cursor, Record(20, 2048, true, [1]));
        cursor = Append(root, cursor, Record(25, oversized ? checked((int)ArchiveCatalogEntry.MaximumEntryBytes + 1) : Payloads[0].Length, false, "SAME.BIN;1"u8));
        cursor = Append(root, cursor, Record(27, Payloads[1].Length, false, "SAME.BIN;2"u8));
        cursor = Append(root, cursor, Record(28, 0, false, "EMPTY.BIN;1"u8));
        Append(root, cursor, Record(21, 2048, true, "NEST"u8));
        var nested = cooked.AsSpan(21 * 2048, 2048);
        cursor = Append(nested, 0, Record(21, 2048, true, [0]));
        cursor = Append(nested, cursor, Record(20, 2048, true, [1]));
        Append(nested, cursor, Record(29, Payloads[3].Length, false, "INNER.TXT;1"u8));
        cooked.AsSpan(25 * 2048).Fill(0xEE);
        Payloads[0].CopyTo(cooked, 25 * 2048);
        Payloads[1].CopyTo(cooked, 27 * 2048);
        Payloads[3].CopyTo(cooked, 29 * 2048);
        if (mode == 0) File.WriteAllBytes(Image, cooked);
        else
        {
            var raw = new byte[32 * 2352];
            for (var index = 0; index < 32; index++)
            {
                var sector = raw.AsSpan(index * 2352, 2352);
                sector.Fill(0xA7);
                sector[0] = 0;
                sector.Slice(1, 10).Fill(0xFF);
                sector[11] = 0;
                sector[15] = checked((byte)mode);
                cooked.AsSpan(index * 2048, 2048).CopyTo(sector[(mode == 2 ? 24 : 16)..]);
            }
            File.WriteAllBytes(Image, raw);
        }
    }

    /// <summary>The existing test-directory owner's isolated root.</summary>
    internal string Root => _directory.Root;
    /// <summary>The image file containing the independently authored directory and payload sectors.</summary>
    internal string Image { get; }
    /// <summary>The expected original bytes in catalog order, including the two separately identified duplicate names.</summary>
    internal byte[][] Payloads { get; }

    /// <summary>Appends one independently encoded directory record and returns the next byte offset.</summary>
    private static int Append(Span<byte> destination, int offset, byte[] record)
    {
        record.CopyTo(destination[offset..]);
        return offset + record.Length;
    }

    /// <summary>Encodes both endian forms of an ISO9660 record without using production parsing or sector code.</summary>
    private static byte[] Record(int sector, int length, bool directory, ReadOnlySpan<byte> name)
    {
        var bytes = new byte[(33 + name.Length + 1) & ~1];
        bytes[0] = checked((byte)bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), sector);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(6), sector);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), length);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(14), length);
        bytes[25] = directory ? (byte)2 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(30), 1);
        bytes[32] = checked((byte)name.Length);
        name.CopyTo(bytes.AsSpan(33));
        return bytes;
    }

    /// <summary>Removes only the checked fixture tree after its source and stream owners have retired.</summary>
    public void Dispose() => _directory.Dispose();
}

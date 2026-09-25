using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Writes small independent revision-two directories, including original duplicate names and sparse payload ranges.</summary>
internal sealed class OmtAssetSourceFixture : IDisposable
{
    /// <summary>Creates an isolated container with one original type group per supplied occurrence.</summary>
    /// <param name="entries">Raw four-character types, signed IDs, Latin-1 names and original payload bytes.</param>
    public OmtAssetSourceFixture(params (string Type, int Id, string Name, byte[] Bytes)[] entries)
    {
        Root = Path.Combine(Path.GetTempPath(), "AweOmtBrowse-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        FilePath = Path.Combine(Root, "source.omt");
        using var stream = File.Create(FilePath);
        stream.Write("0MF2"u8);
        Word(stream, 0);
        var offsets = new int[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            offsets[index] = checked((int)stream.Position);
            stream.Write(entries[index].Bytes);
        }
        DirectoryOffset = checked((int)stream.Position);
        Word(stream, entries.Length);
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            WriteEntryGroup(stream, entry.Type, entry.Id, entry.Name, offsets[index], entry.Bytes.Length);
        }
        Word(stream, 0);
        stream.Position = 4;
        Word(stream, DirectoryOffset);
    }

    /// <summary>The unique fixture-owned directory, unrelated to private corpora or application outputs.</summary>
    public string Root { get; }
    /// <summary>The original container path passed to the production source and workspace.</summary>
    public string FilePath { get; }
    /// <summary>The independently known directory offset for malformed-input mutations.</summary>
    public int DirectoryOffset { get; private set; }

    /// <summary>Replaces this unopened fixture with one sparse logical range without allocating its complete payload.</summary>
    /// <param name="length">The original payload length, at least eight bytes and below the strict signed-offset limit.</param>
    public void WriteSparse(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 8);
        using var stream = File.Create(FilePath);
        stream.Write("0MF2"u8);
        DirectoryOffset = checked(8 + length);
        Word(stream, DirectoryOffset);
        stream.Write([0xA1, 0xB2, 0xC3, 0xD4]);
        stream.Position = DirectoryOffset - 2;
        stream.Write([0x55, 0x66]);
        Word(stream, 1);
        WriteEntryGroup(stream, "DATA", 19, "sparse.bin", 8, length);
        Word(stream, 0);
    }

    /// <summary>Writes a complete independently framed type group with its original source identity.</summary>
    /// <param name="stream">The writable container at its next directory record.</param>
    /// <param name="type">Exactly four original Latin-1 type bytes.</param>
    /// <param name="id">The original signed identifier, including duplicates and negative values.</param>
    /// <param name="name">The unmodified authored name, which may be empty or unsafe as a destination.</param>
    /// <param name="offset">The beginning of its raw payload.</param><param name="length">Its exact raw extent.</param>
    private static void WriteEntryGroup(Stream stream, string type, int id, string name, int offset, int length)
    {
        if (type.Length != 4) throw new ArgumentException("A fixture type must contain four characters.", nameof(type));
        stream.Write(Encoding.Latin1.GetBytes(type));
        Word(stream, 1);
        Word(stream, id);
        Word(stream, offset);
        Word(stream, length);
        var encodedName = Encoding.Latin1.GetBytes(name);
        if (encodedName.Length >= 255)
        {
            stream.Write([255, 255]);
            Word(stream, encodedName.Length);
        }
        else stream.WriteByte((byte)encodedName.Length);
        stream.Write(encodedName);
    }

    /// <summary>Writes an original signed bit pattern as one big-endian word.</summary>
    /// <param name="stream">The fixture output.</param><param name="value">The unmodified field value.</param>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Removes only the resolved test-owned directory after all sources and returned streams retire.</summary>
    public void Dispose() => Directory.Delete(ValidatedRoot(), recursive: true);

    /// <summary>Resolves and validates the exact test-owned directory before cleanup can recurse.</summary>
    /// <returns>The absolute temporary fixture root.</returns>
    private string ValidatedRoot()
    {
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var root = Path.GetFullPath(Root);
        if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(root).StartsWith("AweOmtBrowse-", StringComparison.Ordinal))
            throw new InvalidOperationException("The OMT fixture escaped its temporary directory.");
        return root;
    }
}

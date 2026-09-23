using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Tests.CLI;

/// <summary>Encodes independent OMT archive fixtures without allocating their unused payload gaps.</summary>
internal static class ArchiveExtractionFixture
{
    /// <summary>Writes ordered duplicate names, a wave payload, and an empty chunk in the chosen directory revision.</summary>
    /// <param name="root">The test-owned source directory.</param>
    /// <param name="version">OMT revision one, two or three.</param>
    /// <param name="directoryOffset">The directory position, allowing a large unused gap before it.</param>
    /// <returns>The source path, whose payloads are independent of the production parser.</returns>
    internal static string Write(string root, int version, int directoryOffset = 128)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "fixture.omt");
        using var source = File.Create(path);
        source.Write(Encoding.ASCII.GetBytes(version switch { 1 => "0MFS", 2 => "0MF2", _ => "0MF3" }));
        WriteWord(source, directoryOffset);
        source.Position = 16;
        source.Write([11, 22, 33, 44]);
        source.SetLength(directoryOffset);
        source.Position = directoryOffset;
        WriteWord(source, 2);
        source.Write("Canv"u8);
        WriteWord(source, 3);
        WriteEntry(source, version, 9, 16, 1, "face");
        WriteEntry(source, version, 7, 17, 1, "face");
        WriteEntry(source, version, 8, 18, 0, "empty");
        source.Write("Wave"u8);
        WriteWord(source, 1);
        WriteEntry(source, version, 4, 18, 2, "voice");
        WriteWord(source, 0);
        return path;
    }

    /// <summary>Encodes one directory record including its revision-specific name and compression byte.</summary>
    /// <param name="source">The writable fixture stream.</param>
    /// <param name="version">The directory revision.</param>
    /// <param name="id">The authored numeric identity.</param>
    /// <param name="offset">The payload position relative to the file.</param>
    /// <param name="size">The declared payload length.</param>
    /// <param name="name">The short ASCII name, absent in revision one.</param>
    private static void WriteEntry(Stream source, int version, int id, int offset, int size, string name)
    {
        WriteWord(source, id);
        WriteWord(source, offset);
        WriteWord(source, size);
        if (version >= 2)
        {
            var bytes = Encoding.ASCII.GetBytes(name);
            source.WriteByte((byte)bytes.Length);
            source.Write(bytes);
        }
        if (version >= 3) source.WriteByte(0);
    }

    /// <summary>Writes a big-endian fixture word without calling production serialization code.</summary>
    /// <param name="source">The writable fixture stream.</param>
    /// <param name="value">The word to encode.</param>
    private static void WriteWord(Stream source, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        source.Write(bytes);
    }
}

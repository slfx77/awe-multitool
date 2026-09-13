using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Writes an independently authored IS7 header and raw volume with explicit unsigned descriptor lengths.</summary>
internal sealed class Is7CabinetExportFixture : IDisposable
{
    /// <summary>The unique directory owned by this synthetic fixture.</summary>
    internal string Root { get; } = Directory.CreateTempSubdirectory("AweIs7Export-").FullName;

    /// <summary>The real version-7 file-table volume consumed by the application reader.</summary>
    internal string Header => Path.Combine(Root, "data1.hdr");

    /// <summary>The uncompressed data volume whose bytes are independent of the declared lengths.</summary>
    internal string Volume => Path.Combine(Root, "data1.cab");

    /// <summary>Writes fixed-stride version-7 descriptors and Latin-1 names without using a production table writer.</summary>
    /// <param name="records">Ordered names, actual payloads and unsigned lengths, including deliberately malformed values.</param>
    internal Is7CabinetExportFixture(params (string Name, byte[] Bytes, ulong DeclaredLength)[] records)
    {
        const int descriptor = 0x20;
        const int table = 0x80;
        const int stride = 0x57;
        var names = records.Select(record => Encoding.Latin1.GetBytes(record.Name + '\0')).ToArray();
        var header = new byte[table + records.Length * stride + names.Sum(name => name.Length)];
        Write32(header, 0, 0x28635349);
        Write32(header, 4, 0x01007000);
        Write32(header, 0x0C, descriptor);
        Write32(header, descriptor + 0x0C, table - descriptor);
        Write32(header, descriptor + 0x28, (uint)records.Length);
        var nextName = table + records.Length * stride;
        using var volume = new MemoryStream();
        for (var index = 0; index < records.Length; index++)
        {
            var record = records[index];
            var position = table + index * stride;
            Write64(header, position + 0x02, record.DeclaredLength);
            Write64(header, position + 0x0A, (ulong)record.Bytes.Length);
            Write64(header, position + 0x12, (ulong)volume.Length);
            Write32(header, position + 0x3A, (uint)(nextName - table));
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(position + 0x3E), ushort.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(position + 0x55), 1);
            names[index].CopyTo(header, nextName);
            nextName += names[index].Length;
            volume.Write(record.Bytes);
        }
        File.WriteAllBytes(Header, header);
        File.WriteAllBytes(Volume, volume.ToArray());
    }

    /// <summary>Writes a little-endian unsigned fixture field without passing through a production descriptor.</summary>
    /// <param name="bytes">The owned header buffer.</param>
    /// <param name="offset">The first byte of the four-byte field.</param>
    /// <param name="value">The exact unsigned field value.</param>
    private static void Write32(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>Writes all 64 descriptor bits, including values outside the reader's supported signed range.</summary>
    /// <param name="bytes">The owned header buffer.</param>
    /// <param name="offset">The first byte of the eight-byte field.</param>
    /// <param name="value">The exact unsigned field value, including malformed signed-range inputs.</param>
    private static void Write64(byte[] bytes, int offset, ulong value) =>
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>Removes only the unique fixture directory after the test releases application source handles.</summary>
    public void Dispose() => Directory.Delete(Root, recursive: true);
}

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Creates a small independently authored IS5 file table with controllable record identities and payloads.</summary>
internal sealed class CabinetFixture : IDisposable
{
    /// <summary>The unique directory owned by this fixture.</summary>
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "AweCabinetTest-" + Guid.NewGuid().ToString("N"));
    /// <summary>The file-table volume.</summary>
    internal string Header => Path.Combine(Root, "data1.hdr");
    /// <summary>The raw data volume.</summary>
    internal string Volume => Path.Combine(Root, "data1.cab");

    /// <summary>Writes uncompressed or independently DEFLATE-compressed records without the production table writer.</summary>
    internal CabinetFixture(params (string Name, byte[] Bytes, bool Compressed)[] records)
        : this(CompressionLevel.Optimal, records) { }

    /// <summary>Chooses an independent DEFLATE level, allowing deterministic same-size source mutation fixtures.</summary>
    /// <param name="compressionLevel">Compression profile for records marked compressed; raw records remain unchanged.</param>
    /// <param name="records">Original ordered names and independently authored payloads.</param>
    internal CabinetFixture(CompressionLevel compressionLevel, params (string Name, byte[] Bytes, bool Compressed)[] records)
    {
        Directory.CreateDirectory(Root);
        const int descriptor = 0x20;
        const int table = 0x80;
        var names = records.Select(record => Encoding.Latin1.GetBytes(record.Name + '\0')).ToArray();
        var header = new byte[table + records.Length * (4 + 0x2A) + names.Sum(name => name.Length)];
        Write32(header, 0, 0x28635349);
        Write32(header, 4, 0x01005201);
        Write32(header, 0x0C, descriptor);
        Write32(header, descriptor + 0x0C, table - descriptor);
        Write32(header, descriptor + 0x28, (uint)records.Length);
        var nextName = table + records.Length * (4 + 0x2A);
        using var volume = new MemoryStream();
        for (var index = 0; index < records.Length; index++)
        {
            var record = records[index];
            var position = table + records.Length * 4 + index * 0x2A;
            Write32(header, table + index * 4, (uint)(position - table));
            Write32(header, position, (uint)(nextName - table));
            names[index].CopyTo(header, nextName);
            nextName += names[index].Length;
            var stored = record.Compressed ? Compress(record.Bytes, compressionLevel) : record.Bytes;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(position + 8), record.Compressed ? (ushort)4 : (ushort)0);
            Write32(header, position + 0x0A, (uint)record.Bytes.Length);
            Write32(header, position + 0x0E, (uint)stored.Length);
            Write32(header, position + 0x26, (uint)volume.Length);
            volume.Write(stored);
        }
        File.WriteAllBytes(Header, header);
        File.WriteAllBytes(Volume, volume.ToArray());
    }

    /// <summary>Writes one little-endian fixture field.</summary>
    private static void Write32(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>Creates one length-prefixed raw-DEFLATE block.</summary>
    /// <param name="bytes">Original uncompressed record payload.</param>
    /// <param name="compressionLevel">The independently selected DEFLATE compression profile.</param>
    private static byte[] Compress(byte[] bytes, CompressionLevel compressionLevel)
    {
        using var block = new MemoryStream();
        using (var compressor = new DeflateStream(block, compressionLevel, leaveOpen: true)) compressor.Write(bytes);
        var compressed = block.ToArray();
        var result = new byte[compressed.Length + 2];
        BinaryPrimitives.WriteUInt16LittleEndian(result, checked((ushort)compressed.Length));
        compressed.CopyTo(result, 2);
        return result;
    }

    /// <summary>Removes only the unique test directory after source handles have been disposed.</summary>
    public void Dispose() => Directory.Delete(Root, recursive: true);
}

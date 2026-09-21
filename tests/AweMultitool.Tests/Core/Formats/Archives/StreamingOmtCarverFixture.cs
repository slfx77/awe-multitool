using System.Buffers.Binary;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Builds independent bounded OMT fixtures without invoking production serializers.</summary>
internal static class StreamingOmtCarverFixture
{
    /// <summary>The unrelated prefix used to detect accidental absolute seeks.</summary>
    public const int Origin = 17;

    /// <summary>Encodes a version-two container with explicit live extents and optional recorded free blocks.</summary>
    /// <param name="chunks">Payload offsets, bytes and whether the directory still references them.</param>
    /// <param name="freeBlocks">Optional free ranges, including intentionally overlapping ranges.</param>
    /// <returns>A complete source containing only the independently specified directory entries.</returns>
    public static byte[] Container((int Offset, byte[] Bytes, bool Live)[] chunks,
        (int Offset, int Length)[]? freeBlocks = null)
    {
        using var stream = new MemoryStream();
        stream.Write("0MF2"u8);
        Word(stream, 0);
        foreach (var (offset, bytes, _) in chunks)
        {
            stream.Position = offset;
            stream.Write(bytes);
        }
        var directory = checked((int)stream.Length + 16);
        stream.Position = directory;
        var live = chunks.Where(static chunk => chunk.Live).ToArray();
        Word(stream, live.Length == 0 ? 0 : 1);
        if (live.Length > 0)
        {
            stream.Write("Wave"u8);
            Word(stream, live.Length);
            for (var i = 0; i < live.Length; i++)
            {
                Word(stream, i + 1);
                Word(stream, live[i].Offset);
                Word(stream, live[i].Bytes.Length);
                stream.WriteByte(1);
                stream.WriteByte((byte)'a');
            }
        }
        Word(stream, freeBlocks?.Length ?? 0);
        if (freeBlocks is not null)
            foreach (var (offset, length) in freeBlocks)
            {
                Word(stream, offset);
                Word(stream, length);
            }
        var result = stream.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(4), directory);
        return result;
    }

    /// <summary>Encodes a mono 8-bit PCM sound whose sample bytes may contain nested valid payloads.</summary>
    /// <param name="samples">An even number of sample bytes, preserving their exact values.</param>
    /// <returns>A complete RIFF file with independent declared lengths and timing.</returns>
    public static byte[] Wave(ReadOnlySpan<byte> samples)
    {
        var bytes = new byte[44 + samples.Length];
        "RIFF"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        "WAVEfmt "u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), 8000);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 8000);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 8);
        "data"u8.CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), samples.Length);
        samples.CopyTo(bytes.AsSpan(44));
        return bytes;
    }

    /// <summary>Encodes a 16-by-1 RGBA canvas with a complete nested RIFF in its literal pixel data.</summary>
    /// <param name="nestedWave">The independently encoded sound, at most 64 bytes long.</param>
    /// <returns>A 97-byte canvas whose complete extent must be skipped after it decodes.</returns>
    public static byte[] Canvas(ReadOnlySpan<byte> nestedWave)
    {
        var bytes = new byte[97];
        "OmCv"u8.CopyTo(bytes);
        "OmGW"u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(12), 16);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(16), 32);
        bytes[19] = 1;
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(20), 64);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(26), 67);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(30), 65);
        bytes[32] = 63;
        nestedWave.CopyTo(bytes.AsSpan(33));
        return bytes;
    }

    /// <summary>Encodes one triangle with a nested RIFF in otherwise uninterpreted vertex float bits.</summary>
    /// <param name="nestedWave">A complete RIFF whose bytes fit inside six vertices.</param>
    /// <param name="version">Version two for valid geometry or three for the established unsupported-layout failure.</param>
    /// <returns>A shape with one polygon and one normal; the embedded sound is not a separate recovery.</returns>
    public static byte[] Shape(ReadOnlySpan<byte> nestedWave, int version = 2)
    {
        using var stream = new MemoryStream();
        stream.Write("3DSP"u8);
        Word(stream, version);
        stream.Write(new byte[version == 2 ? 38 : 32]);
        Word(stream, 6);
        var vertices = new byte[72];
        nestedWave.CopyTo(vertices);
        stream.Write(vertices);
        Word(stream, 1);
        stream.Write(new byte[20]);
        HalfWord(stream, 3);
        for (var corner = 0; corner < 3; corner++)
        {
            Word(stream, corner);
            stream.Write(new byte[12]);
        }
        stream.Write(new byte[14]);
        Word(stream, 0);
        Word(stream, 1);
        stream.Write(new byte[12]);
        return stream.ToArray();
    }

    /// <summary>Adds unrelated bytes before the borrowed container origin.</summary>
    /// <param name="bytes">The complete container.</param>
    /// <returns>A buffer with an unchanged container beginning at <see cref="Origin"/>.</returns>
    public static byte[] Prefixed(byte[] bytes)
    {
        var result = new byte[Origin + bytes.Length];
        bytes.CopyTo(result, Origin);
        return result;
    }

    /// <summary>Writes a directory field or shape word in its explicit big-endian encoding.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes a shape corner count in its explicit big-endian encoding.</summary>
    private static void HalfWord(Stream stream, short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }
}

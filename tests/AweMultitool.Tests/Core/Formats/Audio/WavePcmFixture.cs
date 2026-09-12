using System.Text;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Writes independent RIFF metadata around supplied PCM bytes without using the application parser.</summary>
internal static class WavePcmFixture
{
    /// <summary>Builds one WAVE with explicit metadata, optional surrounding chunks, and an authored sample loop.</summary>
    /// <param name="samples">The exact data-chunk bytes.</param>
    /// <param name="tag">The format tag, including intentionally unsupported layouts.</param>
    /// <param name="bits">The sample-container width declared in fmt.</param>
    /// <param name="channels">The declared interleaved channel count.</param>
    /// <param name="sampleRate">The declared frame rate.</param>
    /// <param name="blockAlign">An explicit alignment override for malformed metadata tests.</param>
    /// <param name="byteRate">An explicit byte-rate override for malformed metadata tests.</param>
    /// <param name="surroundingChunks">Adds unrelated bytes before and after data, including an odd-size padded chunk.</param>
    /// <param name="loopStart">The inclusive start of the optional authored loop.</param>
    /// <param name="loopEnd">The inclusive end of the optional authored loop.</param>
    /// <param name="duplicateData">Adds a conflicting second data chunk.</param>
    /// <returns>The complete test-owned RIFF bytes.</returns>
    internal static byte[] Create(ReadOnlySpan<byte> samples, WaveFormatTag tag = WaveFormatTag.Pcm,
        ushort bits = 8, ushort channels = 1, int sampleRate = 1000, int? blockAlign = null,
        int? byteRate = null, bool surroundingChunks = false, int? loopStart = null,
        int? loopEnd = null, bool duplicateData = false)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(0u);
        writer.Write("WAVE"u8);
        if (surroundingChunks) WriteChunk(writer, "JUNK"u8, [0x7f, 0x80, 0xff]);
        writer.Write("fmt "u8);
        writer.Write(16u);
        writer.Write((ushort)tag);
        writer.Write(channels);
        writer.Write((uint)sampleRate);
        var align = blockAlign ?? Math.Max(1, bits / 8) * channels;
        writer.Write((uint)(byteRate ?? sampleRate * align));
        writer.Write((ushort)align);
        writer.Write(bits);
        if (loopStart is { } start && loopEnd is { } end)
        {
            writer.Write("smpl"u8);
            writer.Write(60u);
            for (var index = 0; index < 7; index++) writer.Write(0u);
            writer.Write(1u);
            writer.Write(0u);
            writer.Write(0u);
            writer.Write(0u);
            writer.Write((uint)start);
            writer.Write((uint)end);
            writer.Write(0u);
            writer.Write(0u);
        }
        WriteChunk(writer, "data"u8, samples);
        if (duplicateData) WriteChunk(writer, "data"u8, [0x7f]);
        if (surroundingChunks) WriteChunk(writer, "JUNK"u8, [0x55, 0x66, 0x77, 0x88]);
        writer.Flush();
        var length = stream.Length;
        stream.Position = 4;
        writer.Write((uint)(length - 8));
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Writes one word-aligned RIFF chunk while keeping padding outside its declared body.</summary>
    /// <param name="writer">The fixture's existing output writer.</param>
    /// <param name="id">The four-byte chunk identity.</param>
    /// <param name="body">The unpadded chunk contents.</param>
    private static void WriteChunk(BinaryWriter writer, ReadOnlySpan<byte> id, ReadOnlySpan<byte> body)
    {
        writer.Write(id);
        writer.Write((uint)body.Length);
        writer.Write(body);
        if ((body.Length & 1) != 0) writer.Write((byte)0);
    }
}

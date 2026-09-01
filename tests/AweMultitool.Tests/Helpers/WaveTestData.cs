using System.Text;

namespace AweMultitool.Tests.Helpers;

/// <summary>Small readable PCM fixtures for audio routing tests.</summary>
internal static class WaveTestData
{
    public static byte[] Create(byte sample)
    {
        const int dataLength = 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((ushort)1);      // PCM
        writer.Write((ushort)1);      // mono
        writer.Write(8000);           // sample rate
        writer.Write(8000);           // byte rate
        writer.Write((ushort)1);      // block align
        writer.Write((ushort)8);      // bits per sample
        writer.Write("data"u8);
        writer.Write(dataLength);
        writer.Write(new[] { sample, sample, sample, sample });
        writer.Flush();
        return stream.ToArray();
    }
}

using System.Buffers.Binary;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Adds independent RIFF timing declarations to the existing synthetic WAVE fixture.</summary>
internal static class WaveDisplayDurationFixture
{
    /// <summary>Appends a complete little-endian fact declaration while preserving all original chunks.</summary>
    /// <param name="wave">Existing synthetic WAVE bytes.</param>
    /// <param name="frames">Unsigned decoded frames per channel.</param>
    /// <returns>Owned bytes with an updated RIFF extent.</returns>
    internal static byte[] WithFact(byte[] wave, uint frames)
    {
        Span<byte> body = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, frames);
        return WithChunk(wave, "fact"u8, body);
    }

    /// <summary>Appends one word-aligned chunk without calling the application parser or duration helper.</summary>
    /// <param name="wave">Existing synthetic WAVE bytes.</param>
    /// <param name="id">Exactly four chunk-identifier bytes.</param>
    /// <param name="body">Declared chunk bytes, excluding padding.</param>
    /// <returns>A new WAVE containing the complete original payload and the additional chunk.</returns>
    internal static byte[] WithChunk(byte[] wave, ReadOnlySpan<byte> id, ReadOnlySpan<byte> body)
    {
        if (id.Length != 4) throw new ArgumentException("A RIFF chunk identifier has four bytes.", nameof(id));
        var result = new byte[checked(wave.Length + 8 + body.Length + (body.Length & 1))];
        wave.CopyTo(result, 0);
        id.CopyTo(result.AsSpan(wave.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(wave.Length + 4), (uint)body.Length);
        body.CopyTo(result.AsSpan(wave.Length + 8));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)(result.Length - 8));
        return result;
    }
}

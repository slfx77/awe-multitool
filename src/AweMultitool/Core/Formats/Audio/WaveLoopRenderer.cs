using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>
///     Renders a looping sound as one plain RIFF: the lead-in, then the loop region repeated.
/// </summary>
/// <remarks>
///     <para>
///         The obvious way to honour a <c>smpl</c> loop is to watch the playback position and seek back to
///         the loop start on passing its end. That does not work. Setting a media session's position flushes
///         and re-primes the decoder, so the seam is a gap of tens of milliseconds plus a seek that is not
///         sample-accurate — and no timer interval fixes it. On <c>bg arcade</c> the lead-in is 768 frames,
///         70 ms, so the seek error is comparable to the whole lead-in: a stutter rather than a loop.
///     </para>
///     <para>
///         Splicing the bytes instead makes the loop exact, because nothing ever seeks. Every sound in this
///         game that carries a loop is PCM (all 50 of them), so a splice is always available — see
///         <c>docs/formats/omt-wave.md</c>.
///     </para>
/// </remarks>
public static class WaveLoopRenderer
{
    private const int FmtChunkSize = 16;
    private const int PcmFormatTag = 1;

    /// <summary>Bytes of header before the audio: the RIFF/WAVE tags, the <c>fmt </c> and <c>data</c> chunks.</summary>
    private const int HeaderLength = 12 + 8 + FmtChunkSize + 8;

    /// <summary>
    ///     Whether <see cref="Render" /> can splice this sound. False means the caller should play the
    ///     payload as it stands: 825 sounds carry no loop at all, and the corpus's one MPEG payload could
    ///     not be spliced even if it did.
    /// </summary>
    public static bool CanRender(WaveFile wave)
    {
        ArgumentNullException.ThrowIfNull(wave);

        if (!wave.Format.IsPcm || wave.Format.BlockAlign <= 0 || wave.Loops.Count == 0)
        {
            return false;
        }

        var frames = wave.DataLength / wave.Format.BlockAlign;
        var loop = wave.Loops[0];

        return loop.Start >= 0 && loop.End > loop.Start && loop.End < frames;
    }

    /// <summary>
    ///     Builds <c>[0, loopEnd] + repeats × [loopStart, loopEnd]</c> as a self-contained RIFF.
    /// </summary>
    /// <param name="wave">A parsed sound for which <see cref="CanRender" /> is true.</param>
    /// <param name="payload">The bytes <paramref name="wave" /> was read from.</param>
    /// <param name="repeats">Extra passes over the loop region, beyond the one already in the lead-in.</param>
    /// <remarks>
    ///     The rendered copy carries only <c>fmt </c> and <c>data</c>. Keeping <c>smpl</c> would be
    ///     actively wrong — its frame numbers address the original, and a player acting on them would
    ///     loop the wrong region of a file that already repeats.
    /// </remarks>
    public static byte[] Render(WaveFile wave, ReadOnlySpan<byte> payload, int repeats)
    {
        ArgumentNullException.ThrowIfNull(wave);
        ArgumentOutOfRangeException.ThrowIfNegative(repeats);

        if (!CanRender(wave))
        {
            throw new InvalidOperationException(
                "This sound cannot be loop-rendered; check CanRender first.");
        }

        var align = wave.Format.BlockAlign;
        var data = payload.Slice(wave.DataOffset, wave.DataLength);
        var loop = wave.Loops[0];

        // smpl loop bounds name the last frame inside the loop, not one past it.
        var loopStart = loop.Start * align;
        var loopEnd = Math.Min((loop.End + 1) * align, data.Length);
        var body = data[loopStart..loopEnd];

        var audioLength = loopEnd + repeats * body.Length;
        var padded = audioLength + (audioLength & 1);
        var output = new byte[HeaderLength + padded];

        WriteHeader(output, wave.Format, audioLength);

        var position = HeaderLength;
        data[..loopEnd].CopyTo(output.AsSpan(position));
        position += loopEnd;

        for (var i = 0; i < repeats; i++)
        {
            body.CopyTo(output.AsSpan(position));
            position += body.Length;
        }

        return output;
    }

    /// <summary>
    ///     How many repeats give at least <paramref name="minimum" /> of audio, so a preview does not run
    ///     out while someone is listening to it.
    /// </summary>
    public static int RepeatsFor(WaveFile wave, TimeSpan minimum, int cap = 64)
    {
        ArgumentNullException.ThrowIfNull(wave);

        if (!CanRender(wave) || wave.Format.SampleRate <= 0)
        {
            return 0;
        }

        var loop = wave.Loops[0];
        var loopSeconds = (loop.End - loop.Start + 1) / (double)wave.Format.SampleRate;
        if (loopSeconds <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Ceiling(minimum.TotalSeconds / loopSeconds), 1, cap);
    }

    private static void WriteHeader(Span<byte> output, WaveFormat format, int audioLength)
    {
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output[4..], (uint)(output.Length - 8));
        "WAVE"u8.CopyTo(output[8..]);

        "fmt "u8.CopyTo(output[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[16..], FmtChunkSize);
        BinaryPrimitives.WriteUInt16LittleEndian(output[20..], PcmFormatTag);
        BinaryPrimitives.WriteUInt16LittleEndian(output[22..], (ushort)format.Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(output[24..], (uint)format.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(output[28..], (uint)format.ByteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(output[32..], (ushort)format.BlockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(output[34..], (ushort)format.BitsPerSample);

        "data"u8.CopyTo(output[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(output[40..], (uint)audioLength);
    }
}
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
        var layout = GetLayout(wave, repeats);
        var data = payload.Slice(wave.DataOffset, wave.DataLength);
        var loopStart = checked((int)layout.LoopStart);
        var loopEnd = checked((int)layout.LoopEnd);
        var body = data[loopStart..loopEnd];
        var output = new byte[checked((int)layout.RenderedLength)];

        WriteHeader(output, wave.Format, layout.AudioLength, layout.RenderedLength);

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

    /// <summary>Computes the complete padded RIFF size without allocating or reading sample bytes.</summary>
    /// <param name="wave">A parsed PCM sound with a valid first loop.</param>
    /// <param name="repeats">Extra passes beyond the first loop already included in the lead-in.</param>
    /// <returns>The 44-byte header plus repeated audio and its optional word-alignment byte.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The repeat count is negative.</exception>
    /// <exception cref="InvalidOperationException">The sound cannot be loop-rendered.</exception>
    /// <exception cref="InvalidDataException">The data or parent RIFF size cannot be represented by unsigned 32-bit chunk lengths.</exception>
    public static long GetRenderedLength(WaveFile wave, int repeats) => GetLayout(wave, repeats).RenderedLength;

    /// <summary>Writes the same finite loop as <see cref="Render"/> using bounded reads and sequential writes.</summary>
    /// <param name="wave">Metadata parsed from the payload beginning at the source's incoming position.</param>
    /// <param name="borrowedSeekablePayload">A readable, seekable payload retained by the caller until completion.</param>
    /// <param name="borrowedOutput">A distinct writable stream; output is appended at its current position without seeking.</param>
    /// <param name="repeats">Extra passes beyond the loop already present in the lead-in.</param>
    /// <param name="cancellationToken">Cancels before output and between every bounded read and write.</param>
    /// <returns>Completion after the final audio or pad byte is written and the source position is restored.</returns>
    /// <remarks>Neither stream is disposed or flushed. Reads use one buffer of at most 64 KiB. The incoming source
    /// position is restored after success, cancellation or failure. A failure after writing starts leaves partial
    /// output for the caller's staged-file owner to discard; this method never publishes a destination.</remarks>
    /// <exception cref="ArgumentException">Streams lack the required capabilities or are the same object.</exception>
    /// <exception cref="EndOfStreamException">The source is shorter than the captured data extent or becomes truncated while reading.</exception>
    /// <exception cref="InvalidDataException">The requested output exceeds RIFF's unsigned 32-bit length fields.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was observed; no borrowed stream is released.</exception>
    public static async Task WriteAsync(WaveFile wave, Stream borrowedSeekablePayload, Stream borrowedOutput,
        int repeats, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(borrowedSeekablePayload);
        ArgumentNullException.ThrowIfNull(borrowedOutput);
        cancellationToken.ThrowIfCancellationRequested();
        var layout = GetLayout(wave, repeats);
        if (!borrowedSeekablePayload.CanRead || !borrowedSeekablePayload.CanSeek)
            throw new ArgumentException("Loop input must be readable and seekable.", nameof(borrowedSeekablePayload));
        if (!borrowedOutput.CanWrite || ReferenceEquals(borrowedSeekablePayload, borrowedOutput))
            throw new ArgumentException("Loop output must be a distinct writable stream.", nameof(borrowedOutput));

        var incomingPosition = borrowedSeekablePayload.Position;
        try
        {
            var dataStart = checked(incomingPosition + wave.DataOffset);
            if (incomingPosition < 0 || wave.DataOffset < 0 || wave.DataLength < 0 ||
                checked(dataStart + wave.DataLength) > borrowedSeekablePayload.Length)
                throw new EndOfStreamException("The captured WAVE data extent exceeds its source.");
            cancellationToken.ThrowIfCancellationRequested();
            var buffer = new byte[64 * 1024];
            WriteHeader(buffer.AsSpan(0, HeaderLength), wave.Format, layout.AudioLength, layout.RenderedLength);
            await borrowedOutput.WriteAsync(buffer.AsMemory(0, HeaderLength), cancellationToken).ConfigureAwait(false);
            await CopyRangeAsync(borrowedSeekablePayload, borrowedOutput, dataStart, layout.LoopEnd,
                buffer, cancellationToken).ConfigureAwait(false);
            for (var index = 0; index < repeats; index++)
                await CopyRangeAsync(borrowedSeekablePayload, borrowedOutput, checked(dataStart + layout.LoopStart),
                    layout.LoopEnd - layout.LoopStart, buffer, cancellationToken).ConfigureAwait(false);
            if ((layout.AudioLength & 1) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                buffer[0] = 0;
                await borrowedOutput.WriteAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            borrowedSeekablePayload.Position = incomingPosition;
        }
    }

    /// <summary>Checks loop byte offsets and both RIFF length fields before any size-dependent output allocation.</summary>
    /// <param name="wave">The retained source metadata.</param>
    /// <param name="repeats">Additional loop passes.</param>
    /// <returns>Data-relative half-open loop bounds and exact unpadded/padded output sizes.</returns>
    private static (long LoopStart, long LoopEnd, long AudioLength, long RenderedLength) GetLayout(WaveFile wave, int repeats)
    {
        ArgumentNullException.ThrowIfNull(wave);
        ArgumentOutOfRangeException.ThrowIfNegative(repeats);
        if (!CanRender(wave))
            throw new InvalidOperationException("This sound cannot be loop-rendered; check CanRender first.");

        var loop = wave.Loops[0];
        var loopStart = checked((long)loop.Start * wave.Format.BlockAlign);
        // smpl bounds include their last sample frame; the rendered prefix already contains the first pass.
        var loopEnd = checked(((long)loop.End + 1) * wave.Format.BlockAlign);
        var audioLength = checked(loopEnd + repeats * (loopEnd - loopStart));
        var renderedLength = checked(HeaderLength + audioLength + (audioLength & 1));
        if (audioLength > uint.MaxValue || renderedLength - 8 > uint.MaxValue)
            throw new InvalidDataException("The rendered loop exceeds the RIFF unsigned 32-bit chunk size limit.");
        return (loopStart, loopEnd, audioLength, renderedLength);
    }

    /// <summary>Copies one exact source range with backpressure, rejecting an early EOF instead of padding missing samples.</summary>
    /// <param name="source">The borrowed seekable input.</param>
    /// <param name="output">The borrowed sequential destination.</param>
    /// <param name="offset">Absolute source offset of the next range.</param>
    /// <param name="length">Exact bytes to copy, independent of short reads.</param>
    /// <param name="buffer">The one bounded buffer reused across prefix and loop passes.</param>
    /// <param name="cancellationToken">Cancellation checked before seeking and each read/write boundary.</param>
    /// <returns>Completion after exactly the captured range has been copied.</returns>
    private static async Task CopyRangeAsync(Stream source, Stream output, long offset, long length,
        byte[] buffer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        source.Position = offset;
        while (length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)),
                cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("The WAVE source ended before the captured loop range.");
            cancellationToken.ThrowIfCancellationRequested();
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            length -= read;
        }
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

    /// <summary>Writes the shared PCM header using prevalidated lengths without depending on the destination buffer size.</summary>
    /// <param name="output">At least 44 writable bytes.</param>
    /// <param name="format">The original PCM format fields.</param>
    /// <param name="audioLength">Unpadded data-chunk length.</param>
    /// <param name="renderedLength">Complete RIFF file length including any final pad byte.</param>
    private static void WriteHeader(Span<byte> output, WaveFormat format, long audioLength, long renderedLength)
    {
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output[4..], checked((uint)(renderedLength - 8)));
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
        BinaryPrimitives.WriteUInt32LittleEndian(output[40..], checked((uint)audioLength));
    }
}

using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>
///     Renders a looping sound as one plain RIFF: the lead-in, then the loop region repeated.
/// </summary>
/// <remarks>
///     <para>
///         The obvious way to honor a <c>smpl</c> loop is to watch the playback position and seek back to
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
    /// <summary>
    ///     Whether <see cref="Render" /> can splice this sound. False means the caller should play the
    ///     payload as it stands: 825 sounds carry no loop at all, and the corpus's one MPEG payload could
    ///     not be spliced even if it did.
    /// </summary>
    /// <param name="wave">The original game sound and its authored sample-loop metadata.</param>
    /// <returns>Whether the first loop has the existing supported PCM format and inclusive frame bounds.</returns>
    /// <exception cref="ArgumentNullException">The sound is null.</exception>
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
    /// <returns>The shared PCM writer's finite loop, with a minimal header and optional alignment byte.</returns>
    /// <exception cref="ArgumentNullException">The sound is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The repeat count is negative or the captured data lies outside the payload.</exception>
    /// <exception cref="InvalidOperationException">The sound does not have a supported first loop.</exception>
    /// <exception cref="InvalidDataException">The rendered loop exceeds RIFF's unsigned 32-bit lengths.</exception>
    /// <exception cref="OverflowException">The complete output cannot fit in a signed 32-bit array length.</exception>
    /// <remarks>
    ///     The rendered copy carries only <c>fmt </c> and <c>data</c>. Keeping <c>smpl</c> would be
    ///     actively wrong — its frame numbers address the original, and a player acting on them would
    ///     loop the wrong region of a file that already repeats.
    /// </remarks>
    public static byte[] Render(WaveFile wave, ReadOnlySpan<byte> payload, int repeats)
    {
        var plan = CreatePlan(wave, repeats);
        _ = payload.Slice(wave.DataOffset, wave.DataLength);
        return WaveExporter.RenderLoop(plan, payload);
    }

    /// <summary>Computes the complete padded RIFF size without allocating an audio buffer or reading sample bytes.</summary>
    /// <param name="wave">A parsed PCM sound with a valid first loop.</param>
    /// <param name="repeats">Extra passes beyond the first loop already included in the lead-in.</param>
    /// <returns>The 44-byte header plus repeated audio and its optional word-alignment byte.</returns>
    /// <exception cref="ArgumentNullException">The sound is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The repeat count is negative.</exception>
    /// <exception cref="InvalidOperationException">The sound cannot be loop-rendered.</exception>
    /// <exception cref="InvalidDataException">The data or parent RIFF size cannot be represented by unsigned 32-bit chunk lengths.</exception>
    public static long GetRenderedLength(WaveFile wave, int repeats) => CreatePlan(wave, repeats).FileByteLength;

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
    /// <exception cref="ArgumentNullException">A stream or the sound is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The repeat count is negative.</exception>
    /// <exception cref="InvalidOperationException">The sound does not have a supported first loop.</exception>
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
        var plan = CreatePlan(wave, repeats);
        await WaveExporter.WriteLoopAsync(plan, borrowedSeekablePayload, borrowedOutput, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Admits the game's first inclusive sample loop and passes its literal PCM fields to the shared writer.</summary>
    /// <param name="wave">The original source metadata; later loops and authored play counts remain outside this preview policy.</param>
    /// <param name="repeats">Additional loop passes.</param>
    /// <returns>The shared finite-loop plan using half-open frame bounds and payload-relative data offsets.</returns>
    /// <exception cref="ArgumentNullException">The sound is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The repeat count is negative.</exception>
    /// <exception cref="InvalidOperationException">The first loop cannot be rendered by the existing game policy.</exception>
    /// <exception cref="InvalidDataException">The rendered data or RIFF parent exceeds its unsigned 32-bit length.</exception>
    private static PcmWaveLoopPlan CreatePlan(WaveFile wave, int repeats)
    {
        ArgumentNullException.ThrowIfNull(wave);
        ArgumentOutOfRangeException.ThrowIfNegative(repeats);
        if (!CanRender(wave))
            throw new InvalidOperationException("This sound cannot be loop-rendered; check CanRender first.");

        var loop = wave.Loops[0];
        var format = wave.Format;
        var pcm = new PcmWaveFormat(unchecked((ushort)format.Channels), unchecked((uint)format.SampleRate),
            unchecked((uint)format.ByteRate), unchecked((ushort)format.BlockAlign), unchecked((ushort)format.BitsPerSample));
        // smpl's last frame is inclusive; Shared receives a half-open range without changing that policy.
        return new PcmWaveLoopPlan(pcm, wave.DataOffset, wave.DataLength, loop.Start, (long)loop.End + 1, repeats);
    }

    /// <summary>
    ///     How many repeats give at least <paramref name="minimum" /> of audio, so a preview does not run
    ///     out while someone is listening to it.
    /// </summary>
    /// <param name="wave">The original sound whose first loop supplies the duration.</param>
    /// <param name="minimum">The requested preview duration.</param>
    /// <param name="cap">The existing upper bound on additional loop passes.</param>
    /// <returns>Zero for unsupported sounds, otherwise the ceiling of the requested loop count clamped to one through the cap.</returns>
    /// <exception cref="ArgumentNullException">The sound is null.</exception>
    /// <exception cref="ArgumentException">The cap is below one for a supported loop.</exception>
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
}

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Interprets parsed WAVE timing for presentation without changing legacy duration calculations.</summary>
internal static class WaveDisplayDuration
{
    /// <summary>Returns a known header duration or declines malformed, ambiguous or insufficient timing.</summary>
    /// <param name="format">The already parsed fmt fields, retaining the reader's signed integer representation.</param>
    /// <param name="dataLength">The actual complete data-body byte count, excluding RIFF padding.</param>
    /// <param name="factFrames">The unsigned per-channel sample-frame declaration, or null when absent.</param>
    /// <param name="unambiguous">Whether one complete fmt/data pair and at most one usable fact occur within the RIFF extent.</param>
    /// <returns>Finite nonnegative timing, including valid empty audio, or null when timing is unknown.</returns>
    /// <remarks>PCM and float require consistent frame/byte rates. Other recognized tags require fact;
    /// their average byte rate alone does not establish a decoded timeline. This is metadata admission,
    /// not validation of compressed samples or a statement that their decoder is available.</remarks>
    internal static TimeSpan? Resolve(WaveFormat format, int dataLength, uint? factFrames, bool unambiguous)
    {
        if (!unambiguous || dataLength < 0 || format.SampleRate <= 0 || format.Channels <= 0 ||
            format.Tag == WaveFormatTag.Unknown || !Enum.IsDefined(format.Tag)) return null;

        if (format.Tag is WaveFormatTag.Pcm or WaveFormatTag.IeeeFloat)
        {
            if (format.BitsPerSample <= 0 ||
                format.Tag == WaveFormatTag.IeeeFloat && format.BitsPerSample is not (32 or 64)) return null;
            var frameBytes = (long)format.Channels * ((format.BitsPerSample + 7L) / 8);
            if (frameBytes <= 0 || frameBytes != format.BlockAlign || format.ByteRate <= 0 ||
                format.ByteRate != (long)format.SampleRate * format.BlockAlign || dataLength % frameBytes != 0) return null;
            var frames = (uint)(dataLength / frameBytes);
            if (factFrames is { } declared && declared != frames) return null;
            return FromFrames(frames, format.SampleRate);
        }

        if (factFrames is not { } count || (count == 0) != (dataLength == 0)) return null;
        return FromFrames(count, format.SampleRate);
    }

    /// <summary>Converts unsigned frame counts with integer arithmetic, avoiding nonfinite values and signed fact overflow.</summary>
    /// <param name="frames">At most UInt32.MaxValue frames, interpreted once per channel.</param>
    /// <param name="sampleRate">A previously validated positive sample rate.</param>
    /// <returns>Nonnegative time truncated to the nearest representable tick.</returns>
    /// <remarks>The maximum product is UInt32.MaxValue times ten million, below Int64.MaxValue.
    /// Positive rates cannot overflow TimeSpan; sub-tick durations remain known despite quantization.</remarks>
    private static TimeSpan FromFrames(uint frames, int sampleRate) =>
        TimeSpan.FromTicks((long)frames * TimeSpan.TicksPerSecond / sampleRate);
}

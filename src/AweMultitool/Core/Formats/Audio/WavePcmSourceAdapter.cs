using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Admits the existing WAVE reader's unambiguous PCM range to the shared normalized decoder.</summary>
/// <remarks>The application keeps prepared bytes immutable after admission. Each decoder retains those
/// same managed bytes independently; no playback stream, container handle, cursor, or new payload copy is shared.
/// Compressed and extensible formats require their own verified adapters and remain unavailable here.</remarks>
internal static class WavePcmSourceAdapter
{
    /// <summary>Inspects the exact final native-playback bytes and creates independent bounded PCM readers when supported.</summary>
    /// <param name="preparedWave">The application's immutable original or fully expanded loop payload.</param>
    /// <param name="cancellationToken">Cancels before and after the existing metadata parser.</param>
    /// <returns>A decoder factory retaining the same payload, or null for malformed, ambiguous or unsupported WAVE data.</returns>
    /// <exception cref="ArgumentNullException">The prepared payload is null.</exception>
    /// <exception cref="OperationCanceledException">The preparation lifetime was canceled.</exception>
    internal static Func<CancellationToken, ValueTask<IAudioSource>>? TryCreateFactory(
        byte[] preparedWave, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preparedWave);
        cancellationToken.ThrowIfCancellationRequested();
        var declaredLength = WaveFile.DeclaredLength(preparedWave);
        if (declaredLength < 12 || declaredLength > preparedWave.LongLength) return null;

        WaveFile wave;
        try { wave = WaveFile.Read(preparedWave.AsSpan(0, (int)declaredLength)); }
        catch (Exception failure) when (failure is InvalidDataException or ArgumentException or OverflowException)
        {
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (wave.ChunkOrder.Count(static chunk => chunk == "fmt") != 1 ||
            wave.ChunkOrder.Count(static chunk => chunk == "data") != 1 ||
            wave.DataOffset < 12 || wave.DataLength < 0 || wave.DataOffset > declaredLength ||
            wave.DataLength > declaredLength - wave.DataOffset) return null;

        var format = wave.Format;
        var encoding = (format.Tag, format.BitsPerSample) switch
        {
            (WaveFormatTag.Pcm, 8) => PcmSampleEncoding.Unsigned8,
            (WaveFormatTag.Pcm, 16) => PcmSampleEncoding.Signed16LittleEndian,
            (WaveFormatTag.Pcm, 24) => PcmSampleEncoding.Signed24LittleEndian,
            (WaveFormatTag.Pcm, 32) => PcmSampleEncoding.Signed32LittleEndian,
            (WaveFormatTag.IeeeFloat, 32) => PcmSampleEncoding.Float32LittleEndian,
            (WaveFormatTag.IeeeFloat, 64) => PcmSampleEncoding.Float64LittleEndian,
            _ => (PcmSampleEncoding?)null
        };
        if (encoding is not { } sampleEncoding || format.SampleRate <= 0 ||
            format.Channels is < 1 or > AudioWaveformEnvelope.MaximumChannels) return null;
        var frameBytes = format.Channels * (format.BitsPerSample / 8);
        if (format.BlockAlign != frameBytes || format.ByteRate != (long)format.SampleRate * frameBytes ||
            wave.DataLength % frameBytes != 0) return null;

        var dataOffset = wave.DataOffset;
        var dataLength = wave.DataLength;
        return token => OpenAsync(preparedWave, dataOffset, dataLength, format, sampleEncoding, token);
    }

    /// <summary>Opens an independent read-only segment whose cursor cannot enter headers or following RIFF chunks.</summary>
    /// <param name="bytes">The same retained immutable prepared payload.</param>
    /// <param name="offset">Validated data-body offset.</param>
    /// <param name="length">Validated complete-frame byte length.</param>
    /// <param name="format">The matching source format already admitted from these bytes.</param>
    /// <param name="encoding">The shared decoder's supported interpretation.</param>
    /// <param name="token">The waveform source lifetime, checked before ownership transfer.</param>
    /// <returns>The independently owned shared PCM source.</returns>
    private static ValueTask<IAudioSource> OpenAsync(byte[] bytes, int offset, int length,
        WaveFormat format, PcmSampleEncoding encoding, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stream = new MemoryStream(bytes, offset, length, writable: false, publiclyVisible: false);
        try
        {
            return ValueTask.FromResult<IAudioSource>(new PcmStreamAudioSource(stream,
                format.SampleRate, format.Channels, encoding, length));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}

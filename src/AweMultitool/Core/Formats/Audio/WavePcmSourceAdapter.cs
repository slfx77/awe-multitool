using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Audio;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Admits immutable prepared WAVE bytes or files to the shared normalized PCM decoder.</summary>
/// <remarks>The application keeps prepared content immutable after admission. Each decoder has an
/// independent cursor; no playback stream is shared and no new whole-payload copy is required.
/// Compressed and extensible formats require their own verified adapters and remain unavailable here.</remarks>
internal static class WavePcmSourceAdapter
{
    /// <summary>Defers persistent envelope lookup for the exact final native-playback bytes.</summary>
    /// <param name="preparedPath">Immutable original, loop-rendered or dialogue WAVE retained by the native input.</param>
    /// <returns>A background cache request, or null if this platform supplies no usable per-user location.</returns>
    /// <remarks>All synthesis and loop choices are already baked into this file. The shared PCM interpretation
    /// revision remains explicit; temporary filenames and source generations never enter its identity.</remarks>
    internal static AudioWaveformCacheRequest? CreateCacheRequest(string preparedPath)
    {
        try
        {
            return AudioWaveformCacheRequest.FromPreparedFile(
                ApplicationCacheLocation.GetDirectory("AweMultitool", "Waveforms"), preparedPath, "shared.pcm-wave.v1");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Admits a retained prepared file without loading or retaining its sample payload.</summary>
    /// <param name="preparedPath">An immutable prepared WAVE file whose owner outlives every decoder.</param>
    /// <param name="cancellationToken">Cancels header inspection before any factory is published.</param>
    /// <returns>A factory opening independent shared PCM cursors, or null for unsupported or malformed metadata.</returns>
    /// <remarks>The media session must drain the factory's decoders before releasing the prepared file.
    /// The shared reader seeks over data and unrelated chunks. This removes a second whole-file allocation;
    /// the source adapter may still have buffered the original archive record during materialization.</remarks>
    /// <exception cref="IOException">The prepared file cannot be opened or read.</exception>
    /// <exception cref="OperationCanceledException">The preparation lifetime was canceled.</exception>
    internal static async ValueTask<Func<CancellationToken, ValueTask<IAudioSource>>?> TryCreateFileFactoryAsync(
        string preparedPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preparedPath);
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = OpenPreparedFile(preparedPath);
        try { _ = await PcmWaveReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false); }
        catch (Exception failure) when (failure is InvalidDataException or NotSupportedException or EndOfStreamException)
        {
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return token => OpenFileAsync(preparedPath, token);
    }

    /// <summary>Opens a private file cursor, transferring it only after the shared container reader succeeds.</summary>
    /// <param name="path">The same immutable prepared file retained by the owning media session.</param>
    /// <param name="token">Cancels admission and sample-stream preparation.</param>
    /// <returns>An owned decoder whose disposal closes this cursor without touching native playback.</returns>
    private static async ValueTask<IAudioSource> OpenFileAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stream = OpenPreparedFile(path);
        try { return await PcmWaveReader.OpenAsync(stream, cancellationToken: token).ConfigureAwait(false); }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Creates an asynchronous read-only cursor while preventing cooperative writes to retained playback bytes.</summary>
    /// <param name="path">The independently owned prepared file; this helper never deletes it.</param>
    /// <returns>A caller-owned file stream with a fixed-size managed buffer.</returns>
    private static FileStream OpenPreparedFile(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.Read, bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan);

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

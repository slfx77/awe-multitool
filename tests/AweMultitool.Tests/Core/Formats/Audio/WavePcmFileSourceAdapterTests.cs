using System.Buffers.Binary;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks the prepared-file boundary used by native playback and the shared sequential waveform decoder.</summary>
public sealed class WavePcmFileSourceAdapterTests
{
    /// <summary>The independently expected samples remaining after the second cursor reads unsigned PCM zero.</summary>
    private static readonly float[] RemainingSamples = [0f, .5f];

    /// <summary>The expected intro and repeated-loop samples in native playback order.</summary>
    private static readonly float[] LoopSamples = [-1f, 0f, .5f, -.5f, 0f, .5f, -.5f, 0f, .5f, -.5f];

    /// <summary>The prepared-file factory decodes the final spliced loop in playback order through Shared's PCM reader.</summary>
    /// <returns>Completion after frame count, every decoded sample, EOF and original file bytes are checked.</returns>
    [Fact]
    public async Task LoopWaveformUsesFinalPreparedFile()
    {
        var token = TestContext.Current.CancellationToken;
        token.ThrowIfCancellationRequested();
        var original = WavePcmFixture.Create([0, 128, 192, 64, 255], loopStart: 1, loopEnd: 3);
        var wave = WaveFile.Read(original);
        Assert.True(WaveLoopRenderer.CanRender(wave));
        var final = WaveLoopRenderer.Render(wave, original, 2);
        using var fixture = new WavePcmFileFixture(final);
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        await using var source = await factory(token);
        Assert.Equal(5, wave.FrameCount);
        Assert.Equal(10, source.FrameCount);
        var samples = new float[12];
        Assert.Equal(10, await source.ReadAsync(samples, token));
        Assert.Equal(LoopSamples, samples[..10]);
        Assert.Equal(0, await source.ReadAsync(samples, token));
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, final);
    }

    /// <summary>Each supported encoding preserves the prepared file's sample rate, channels, frame count and EOF.</summary>
    /// <param name="tag">The supported WAVE sample representation.</param>
    /// <param name="bits">The declared sample-container width.</param>
    [Theory]
    [InlineData(WaveFormatTag.Pcm, 8)]
    [InlineData(WaveFormatTag.Pcm, 16)]
    [InlineData(WaveFormatTag.Pcm, 24)]
    [InlineData(WaveFormatTag.Pcm, 32)]
    [InlineData(WaveFormatTag.IeeeFloat, 32)]
    [InlineData(WaveFormatTag.IeeeFloat, 64)]
    public async Task SupportedMetadataMatchesThePreparedFile(WaveFormatTag tag, ushort bits)
    {
        var samples = new byte[2 * 3 * (bits / 8)];
        if (bits == 8) Array.Fill(samples, (byte)128);
        var payload = WavePcmFixture.Create(samples, tag, bits, channels: 2, sampleRate: 8000);
        using var fixture = new WavePcmFileFixture(payload);
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        await using var source = await factory(TestContext.Current.CancellationToken);
        Assert.Equal(8000, source.SampleRate);
        Assert.Equal(2, source.Channels);
        Assert.Equal(3, source.FrameCount);
        var decoded = new float[8];
        Assert.Equal(6, await source.ReadAsync(decoded, TestContext.Current.CancellationToken));
        Assert.Equal(new float[6], decoded[..6]);
        Assert.Equal(0, await source.ReadAsync(decoded, TestContext.Current.CancellationToken));
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Independent file cursors exclude header bytes, odd padding and later chunks, even after another reader is disposed.</summary>
    [Fact]
    public async Task IndependentSourcesExcludePaddingAndTrailingChunks()
    {
        var payload = WavePcmFixture.Create([0, 128, 192], surroundingChunks: true);
        using var fixture = new WavePcmFileFixture(payload);
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        await using var first = await factory(TestContext.Current.CancellationToken);
        await using var second = await factory(TestContext.Current.CancellationToken);
        var one = new float[1];
        Assert.Equal(1, await first.ReadAsync(one, TestContext.Current.CancellationToken));
        Assert.Equal(-1f, one[0]);
        Assert.Equal(1, await second.ReadAsync(one, TestContext.Current.CancellationToken));
        Assert.Equal(-1f, one[0]);
        Assert.Equal(1, await first.ReadAsync(one, TestContext.Current.CancellationToken));
        Assert.Equal(0f, one[0]);
        await first.DisposeAsync();
        var rest = new float[16];
        Assert.Equal(2, await second.ReadAsync(rest, TestContext.Current.CancellationToken));
        Assert.Equal(RemainingSamples, rest[..2]);
        Assert.Equal(0, await second.ReadAsync(rest, TestContext.Current.CancellationToken));
        Assert.Equal(3, second.FrameCount);
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Unsupported waveform formats remain available to the native player with their exact original bytes and metadata.</summary>
    /// <param name="tag">The unsupported format tag.</param>
    /// <param name="bits">The corresponding unsupported sample width.</param>
    [Theory]
    [InlineData(WaveFormatTag.MpegLayer3, 0)]
    [InlineData(WaveFormatTag.MsAdpcm, 4)]
    [InlineData(WaveFormatTag.ImaAdpcm, 4)]
    [InlineData(WaveFormatTag.ALaw, 8)]
    [InlineData(WaveFormatTag.MuLaw, 8)]
    [InlineData(WaveFormatTag.Extensible, 16)]
    [InlineData(WaveFormatTag.Unknown, 8)]
    [InlineData(WaveFormatTag.Pcm, 20)]
    [InlineData(WaveFormatTag.IeeeFloat, 16)]
    public async Task UnsupportedMetadataReturnsNullWithoutChangingNativePayload(WaveFormatTag tag, ushort bits)
    {
        var payload = WavePcmFixture.Create([0, 0, 0, 0], tag, bits);
        using var fixture = new WavePcmFileFixture(payload);
        Assert.Null(await WavePcmSourceAdapter.TryCreateFileFactoryAsync(
            fixture.PreparedPath, TestContext.Current.CancellationToken));
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, payload);
        using var exclusive = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(payload.Length, exclusive.Length);
    }

    /// <summary>Invalid frame metadata is unavailable without rewriting bytes or changing the existing native parser's interpretation.</summary>
    /// <param name="channels">The intentionally invalid channel count or a valid count paired with another defect.</param>
    /// <param name="rate">The sample rate, including zero.</param>
    /// <param name="bits">The declared sample width.</param>
    /// <param name="alignment">The explicit block alignment.</param>
    /// <param name="byteRate">The explicit byte rate.</param>
    /// <param name="dataLength">The data length, including an incomplete interleaved frame.</param>
    [Theory]
    [InlineData(33, 1000, 8, 33, 33000, 33)]
    [InlineData(1, 0, 8, 1, 0, 1)]
    [InlineData(1, 1000, 16, 1, 2000, 2)]
    [InlineData(1, 1000, 8, 1, 123, 1)]
    [InlineData(2, 1000, 16, 4, 4000, 3)]
    public async Task InconsistentMetadataPreservesNativePayload(ushort channels, int rate, ushort bits,
        int alignment, int byteRate, int dataLength)
    {
        var payload = WavePcmFixture.Create(new byte[dataLength], bits: bits, channels: channels,
            sampleRate: rate, blockAlign: alignment, byteRate: byteRate);
        using var fixture = new WavePcmFileFixture(payload);
        Assert.Null(await WavePcmSourceAdapter.TryCreateFileFactoryAsync(
            fixture.PreparedPath, TestContext.Current.CancellationToken));
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Malformed extents, duplicate data chunks and truncated headers cannot produce a file factory or alter its input.</summary>
    [Fact]
    public async Task MalformedAndAmbiguousRangesReturnNullWithoutChangingBytes()
    {
        var oversized = WavePcmFixture.Create([0]);
        BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(4), uint.MaxValue);
        var shortBody = WavePcmFixture.Create([0]);
        BinaryPrimitives.WriteUInt32LittleEndian(shortBody.AsSpan(40), 100);
        byte[][] cases = [oversized, shortBody, WavePcmFixture.Create([0], duplicateData: true), [0, 1, 2]];
        foreach (var payload in cases)
        {
            using var fixture = new WavePcmFileFixture(payload);
            Assert.Null(await WavePcmSourceAdapter.TryCreateFileFactoryAsync(
                fixture.PreparedPath, TestContext.Current.CancellationToken));
            Assert.Equal(payload, await File.ReadAllBytesAsync(fixture.PreparedPath, TestContext.Current.CancellationToken));
            using var exclusive = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(payload.Length, exclusive.Length);
        }
    }

    /// <summary>Pre-canceled inspection reports cancellation before attempting to open a nonexistent prepared file.</summary>
    [Fact]
    public async Task CanceledAdmissionDoesNotOpenTheFile()
    {
        using var fixture = new WavePcmFileFixture(WavePcmFixture.Create([128]));
        File.Delete(fixture.PreparedPath);
        var canceled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WavePcmSourceAdapter.TryCreateFileFactoryAsync(fixture.PreparedPath, canceled).AsTask());
    }

    /// <summary>An uncanceled missing prepared file remains an I/O error rather than optional unsupported metadata.</summary>
    [Fact]
    public async Task MissingPreparedFileReportsIoFailure()
    {
        using var fixture = new WavePcmFileFixture(WavePcmFixture.Create([128]));
        File.Delete(fixture.PreparedPath);
        var missingFile = WavePcmSourceAdapter.TryCreateFileFactoryAsync(
            fixture.PreparedPath, TestContext.Current.CancellationToken).AsTask();
        await Assert.ThrowsAsync<FileNotFoundException>(() => missingFile);
    }

    /// <summary>A canceled factory invocation does not open the file or prevent a later independent decoder from opening it.</summary>
    [Fact]
    public async Task CanceledFactoryDoesNotOpenTheFileOrPoisonLaterOpenings()
    {
        var payload = WavePcmFixture.Create([128]);
        using var fixture = new WavePcmFileFixture(payload);
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        File.Delete(fixture.PreparedPath);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => factory(new CancellationToken(true)).AsTask());
        await Assert.ThrowsAsync<FileNotFoundException>(() => factory(TestContext.Current.CancellationToken).AsTask());
        await File.WriteAllBytesAsync(fixture.PreparedPath, payload, TestContext.Current.CancellationToken);
        await using var source = await factory(TestContext.Current.CancellationToken);
        var decoded = new float[1];
        Assert.Equal(1, await source.ReadAsync(decoded, TestContext.Current.CancellationToken));
        Assert.Equal(0f, decoded[0]);
    }

    /// <summary>Admission releases its inspection handle, and disposing a decoder permits exclusive access to the prepared file.</summary>
    [Fact]
    public async Task AdmissionAndDecoderDisposalReleaseFileHandles()
    {
        var payload = WavePcmFixture.Create([128, 192]);
        using var fixture = new WavePcmFileFixture(payload);
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        using (var admitted = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(payload.Length, admitted.Length);
        await using (var source = await factory(TestContext.Current.CancellationToken))
            Assert.Equal(1, await source.ReadAsync(new float[1], TestContext.Current.CancellationToken));
        using var released = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(payload.Length, released.Length);
    }

    /// <summary>A formerly admitted file is validated again when opening, and malformed replacements neither decode cached bytes nor leak a handle.</summary>
    [Fact]
    public async Task FactoryRejectsMalformedReplacementAtOpening()
    {
        using var fixture = new WavePcmFileFixture(WavePcmFixture.Create([128, 192]));
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        byte[] replacement = [0, 1, 2];
        await File.WriteAllBytesAsync(fixture.PreparedPath, replacement, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => factory(TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(replacement, await File.ReadAllBytesAsync(fixture.PreparedPath, TestContext.Current.CancellationToken));
        using var released = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(replacement.Length, released.Length);
    }

    /// <summary>Native-format replacements cannot reuse the previously admitted PCM decoder or its old metadata.</summary>
    [Fact]
    public async Task FactoryRejectsUnsupportedReplacementAtOpening()
    {
        using var fixture = new WavePcmFileFixture(WavePcmFixture.Create([128, 192]));
        var factory = await RequireFactoryAsync(fixture.PreparedPath);
        var replacement = WavePcmFixture.Create([0, 0, 0, 0], WaveFormatTag.MsAdpcm, bits: 4);
        await File.WriteAllBytesAsync(fixture.PreparedPath, replacement, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<NotSupportedException>(() => factory(TestContext.Current.CancellationToken).AsTask());
        await AssertNativePayloadUnchangedAsync(fixture.PreparedPath, replacement);
        using var released = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(replacement.Length, released.Length);
    }

    /// <summary>Requires admission through the same asynchronous file factory used by the native application.</summary>
    /// <param name="preparedPath">The test-owned existing prepared WAVE file.</param>
    /// <returns>The independently opening shared-source factory.</returns>
    private static async Task<Func<CancellationToken, ValueTask<IAudioSource>>> RequireFactoryAsync(string preparedPath) =>
        Assert.IsType<Func<CancellationToken, ValueTask<IAudioSource>>>(
            await WavePcmSourceAdapter.TryCreateFileFactoryAsync(preparedPath, TestContext.Current.CancellationToken));

    /// <summary>Checks byte preservation and the native reader's existing format, extent, timing and chunk interpretation.</summary>
    /// <param name="preparedPath">The inspected prepared file.</param>
    /// <param name="expected">The original bytes, readable by the application's existing metadata parser.</param>
    /// <returns>Completion after the file and independently parsed metadata have been compared.</returns>
    private static async Task AssertNativePayloadUnchangedAsync(string preparedPath, byte[] expected)
    {
        var actual = await File.ReadAllBytesAsync(preparedPath, TestContext.Current.CancellationToken);
        Assert.Equal(expected, actual);
        var before = WaveFile.Read(expected);
        var after = WaveFile.Read(actual);
        Assert.Equal(before.Format, after.Format);
        Assert.Equal(before.DataOffset, after.DataOffset);
        Assert.Equal(before.DataLength, after.DataLength);
        Assert.Equal(before.FrameCount, after.FrameCount);
        Assert.Equal(before.Duration, after.Duration);
        Assert.Equal(before.DisplayDuration, after.DisplayDuration);
        Assert.Equal(before.ChunkOrder, after.ChunkOrder);
    }
}

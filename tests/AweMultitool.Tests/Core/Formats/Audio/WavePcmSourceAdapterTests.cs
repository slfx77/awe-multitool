using System.Buffers.Binary;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks the actual WAVE-to-shared-source boundary rather than duplicating PCM decoding oracles.</summary>
public sealed class WavePcmSourceAdapterTests
{
    /// <summary>Independent cursors read only the declared data body, preserving metadata and surviving another decoder's disposal.</summary>
    [Fact]
    public async Task IndependentSourcesExcludeHeaderPaddingAndTrailingChunks()
    {
        var payload = WavePcmFixture.Create([0, 128, 192], surroundingChunks: true);
        var factory = RequireFactory(payload);
        var first = await factory(TestContext.Current.CancellationToken);
        await using var second = await factory(TestContext.Current.CancellationToken);
        try
        {
            Assert.Equal(1000, first.SampleRate);
            Assert.Equal(1, first.Channels);
            Assert.Equal(3, first.FrameCount);
            var one = new float[1];
            Assert.Equal(1, await first.ReadAsync(one, TestContext.Current.CancellationToken));
            Assert.Equal(-1f, one[0]);
            await first.DisposeAsync();
            var all = new float[16];
            Assert.Equal(3, await second.ReadAsync(all, TestContext.Current.CancellationToken));
            Assert.Equal(new[] { -1f, 0f, .5f }, all[..3]);
            Assert.Equal(0, await second.ReadAsync(all, TestContext.Current.CancellationToken));
            Assert.Equal(3, WaveFile.Read(payload).DataLength);
        }
        finally { await first.DisposeAsync(); }
    }

    /// <summary>The factory admits the final spliced bytes, so waveform duration and sample order match loop playback.</summary>
    [Fact]
    public async Task LoopWaveformUsesFinalPreparedPayload()
    {
        var original = WavePcmFixture.Create([0, 128, 192, 64, 255], loopStart: 1, loopEnd: 3);
        var wave = WaveFile.Read(original);
        Assert.True(WaveLoopRenderer.CanRender(wave));
        var final = WaveLoopRenderer.Render(wave, original, 2);
        await using var source = await RequireFactory(final)(TestContext.Current.CancellationToken);
        Assert.Equal(5, wave.FrameCount);
        Assert.Equal(10, source.FrameCount);
        Assert.Equal(10, WaveFile.Read(final).FrameCount);
        var samples = new float[12];
        Assert.Equal(10, await source.ReadAsync(samples, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { -1f, 0f, .5f, -.5f, 0f, .5f, -.5f, 0f, .5f, -.5f }, samples[..10]);
    }

    /// <summary>Container interpretation is delegated to the shared PCM implementation for each explicitly supported encoding.</summary>
    /// <param name="tag">The supported WAVE sample representation.</param>
    /// <param name="bits">The declared sample-container width.</param>
    [Theory]
    [InlineData(WaveFormatTag.Pcm, 8)]
    [InlineData(WaveFormatTag.Pcm, 16)]
    [InlineData(WaveFormatTag.Pcm, 24)]
    [InlineData(WaveFormatTag.Pcm, 32)]
    [InlineData(WaveFormatTag.IeeeFloat, 32)]
    [InlineData(WaveFormatTag.IeeeFloat, 64)]
    public async Task SupportedMetadataProducesTheCorrectFrameCount(WaveFormatTag tag, ushort bits)
    {
        var payload = WavePcmFixture.Create(new byte[2 * 3 * (bits / 8)], tag, bits, channels: 2);
        await using var source = await RequireFactory(payload)(TestContext.Current.CancellationToken);
        Assert.Equal(2, source.Channels);
        Assert.Equal(3, source.FrameCount);
    }

    /// <summary>Native-playable compressed or unimplemented sample layouts remain explicitly unavailable for waveform decoding.</summary>
    /// <param name="tag">A compressed, extensible or otherwise unsupported WAVE tag.</param>
    /// <param name="bits">The sample width paired with that tag.</param>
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
    public void UnsupportedMetadataReturnsUnavailable(WaveFormatTag tag, ushort bits)
    {
        var payload = WavePcmFixture.Create([0, 0, 0, 0], tag, bits);
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(payload));
        Assert.Equal(tag, WaveFile.Read(payload).Format.Tag);
    }

    /// <summary>Inconsistent sample metadata is rejected without changing the original playback bytes.</summary>
    [Fact]
    public void InvalidAlignmentRateAndFrameRangeAreUnavailable()
    {
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0], channels: 33)));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0], sampleRate: 0)));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0, 0], bits: 16, blockAlign: 1)));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0], byteRate: 123)));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0, 0, 0], bits: 16, channels: 2)));
    }

    /// <summary>Truncated RIFF ranges, missing bodies and duplicate data chunks cannot choose a different interpretation from the player.</summary>
    [Fact]
    public void MalformedAndAmbiguousRangesAreUnavailable()
    {
        var oversized = WavePcmFixture.Create([0]);
        BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(4), uint.MaxValue);
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(oversized));
        var shortBody = WavePcmFixture.Create([0]);
        BinaryPrimitives.WriteUInt32LittleEndian(shortBody.AsSpan(40), 100);
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(shortBody));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory(WavePcmFixture.Create([0], duplicateData: true)));
        Assert.Null(WavePcmSourceAdapter.TryCreateFactory([0, 1, 2]));
    }

    /// <summary>Cancellation rejects metadata work and independently opened waveform readers without poisoning another opening.</summary>
    [Fact]
    public async Task CancellationPreservesIndependentFactoryOwnership()
    {
        var payload = WavePcmFixture.Create([128]);
        var canceled = new CancellationToken(true);
        Assert.ThrowsAny<OperationCanceledException>(() => WavePcmSourceAdapter.TryCreateFactory(payload, canceled));
        var factory = RequireFactory(payload);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => factory(canceled).AsTask());
        await using var source = await factory(TestContext.Current.CancellationToken);
        Assert.Equal(1, await source.ReadAsync(new float[1], TestContext.Current.CancellationToken));
    }

    /// <summary>Admitting and opening a large prepared payload allocates only metadata and the shared bounded PCM buffer.</summary>
    [Fact]
    public async Task OpeningDoesNotCopyThePreparedPayload()
    {
        var payload = WavePcmFixture.Create(new byte[4 * 1024 * 1024]);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var factory = RequireFactory(payload);
        var source = await factory(TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        try
        {
            Assert.InRange(allocated, 0, 512 * 1024);
            Assert.Equal(4 * 1024 * 1024, source.FrameCount);
        }
        finally { await source.DisposeAsync(); }
    }

    /// <summary>Requires admission while keeping the tests on the same factory used by the native application.</summary>
    private static Func<CancellationToken, ValueTask<IAudioSource>> RequireFactory(byte[] payload) =>
        Assert.IsType<Func<CancellationToken, ValueTask<IAudioSource>>>(
            WavePcmSourceAdapter.TryCreateFactory(payload, TestContext.Current.CancellationToken));
}

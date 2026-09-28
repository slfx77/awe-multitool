using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks AWE prepared WAVE and authored loop bytes against Shared's portable PCM sample interpretation.</summary>
public sealed class PreparedWavePcmTests
{
    /// <summary>The independently expected samples remaining after the second cursor reads unsigned PCM zero.</summary>
    private static readonly float[] RemainingSamples = [0f, .5f];

    /// <summary>The expected intro and repeated-loop samples in native playback order.</summary>
    private static readonly float[] LoopSamples = [-1f, 0f, .5f, -.5f, 0f, .5f, -.5f, 0f, .5f, -.5f];

    /// <summary>Shared's PCM reader decodes the final authored loop in playback order without changing its bytes.</summary>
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
        await using var input = File.OpenRead(fixture.PreparedPath);
        await using var source = await PcmWaveReader.OpenAsync(input, leaveOpen: true, cancellationToken: token);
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
        await using var input = File.OpenRead(fixture.PreparedPath);
        await using var source = await PcmWaveReader.OpenAsync(input, leaveOpen: true,
            cancellationToken: TestContext.Current.CancellationToken);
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
        await using var firstInput = File.OpenRead(fixture.PreparedPath);
        await using var secondInput = File.OpenRead(fixture.PreparedPath);
        await using var first = await PcmWaveReader.OpenAsync(firstInput, leaveOpen: true,
            cancellationToken: TestContext.Current.CancellationToken);
        await using var second = await PcmWaveReader.OpenAsync(secondInput, leaveOpen: true,
            cancellationToken: TestContext.Current.CancellationToken);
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

    /// <summary>Checks byte preservation and the application's WAVE metadata interpretation.</summary>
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

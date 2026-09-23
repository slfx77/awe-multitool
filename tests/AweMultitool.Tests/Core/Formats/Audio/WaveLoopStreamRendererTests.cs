using System.Buffers.Binary;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks loop byte parity, RIFF bounds and borrowed-stream behavior without corpus dependencies.</summary>
public sealed class WaveLoopStreamRendererTests
{
    /// <summary>Streamed output retains every original byte, channel frame and pad across the supported repeat policy.</summary>
    /// <param name="bits">PCM sample width, including an odd multichannel block alignment.</param>
    /// <param name="channels">Interleaved channels per sample frame.</param>
    /// <param name="repeats">Additional passes, including both preview-policy endpoints.</param>
    [Theory]
    [InlineData(8, 1, 0)]
    [InlineData(8, 1, 64)]
    [InlineData(16, 2, 0)]
    [InlineData(16, 2, 64)]
    [InlineData(24, 3, 3)]
    public async Task StreamedBytesMatchLegacyAndIndependentSplice(int bits, int channels, int repeats)
    {
        var align = bits / 8 * channels;
        var samples = Enumerable.Range(0, 10 * align).Select(static value => (byte)value).ToArray();
        var payload = WavePcmFixture.Create(samples, bits: (ushort)bits, channels: (ushort)channels,
            surroundingChunks: true, loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([0x12, 0x34, 0x56, .. payload, 0x78, 0x90]) { Position = 3 };
        using var output = new WaveLoopTestStream { AllowSeeking = false };

        await WaveLoopRenderer.WriteAsync(wave, source, output, repeats, TestContext.Current.CancellationToken);

        var actual = output.ToArray();
        Assert.Equal(WaveLoopRenderer.Render(wave, payload, repeats), actual);
        Assert.Equal(WaveLoopRenderer.GetRenderedLength(wave, repeats), actual.LongLength);
        var audioLength = align * (3 + 2 * repeats);
        var expectedAudio = samples[..(3 * align)].Concat(
            Enumerable.Range(0, repeats).SelectMany(_ => samples[align..(3 * align)])).ToArray();
        Assert.Equal(expectedAudio, actual.AsSpan(44, audioLength).ToArray());
        Assert.Equal((uint)audioLength, BinaryPrimitives.ReadUInt32LittleEndian(actual.AsSpan(40)));
        Assert.Equal((uint)(actual.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(actual.AsSpan(4)));
        if ((audioLength & 1) != 0) Assert.Equal(0, actual[^1]);
        Assert.Equal(3, source.Position);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
        Assert.Empty(WaveFile.Read(actual).Loops);
    }

    /// <summary>A larger loop tolerates short reads while keeping every requested read/write at or below 64 KiB.</summary>
    [Fact]
    public async Task LargeLoopUsesBoundedBuffersAndSequentialOutput()
    {
        var samples = Enumerable.Range(0, 200_007).Select(static value => (byte)(value % 251)).ToArray();
        var payload = WavePcmFixture.Create(samples, loopStart: 1003, loopEnd: 190_001);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream(payload);
        using var output = new WaveLoopTestStream { AllowSeeking = false };

        await WaveLoopRenderer.WriteAsync(wave, source, output, 3, TestContext.Current.CancellationToken);

        Assert.Equal(WaveLoopRenderer.Render(wave, payload, 3), output.ToArray());
        Assert.Equal(64 * 1024, source.LargestRead);
        Assert.InRange(output.LargestWrite, 1, 64 * 1024);
        Assert.Equal(190_002L + 3 * (190_002L - 1003), source.BytesRead);
        Assert.Equal(WaveLoopRenderer.GetRenderedLength(wave, 3), output.BytesWritten);
        Assert.Equal(0, source.Position);
    }

    /// <summary>The writer appends at the destination's incoming position without truncating earlier caller bytes.</summary>
    [Fact]
    public async Task OutputStartsAtItsCurrentPosition()
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream(payload);
        using var output = new WaveLoopTestStream([7, 8, 9]) { Position = 3 };

        await WaveLoopRenderer.WriteAsync(wave, source, output, 2, TestContext.Current.CancellationToken);

        Assert.Equal(new byte[] { 7, 8, 9 }.Concat(WaveLoopRenderer.Render(wave, payload, 2)), output.ToArray());
        Assert.Equal(0, source.Position);
    }

    /// <summary>Lengths use RIFF's unsigned parent size, including padding, rather than wrapping signed allocation arithmetic.</summary>
    [Fact]
    public void LengthSupportsTheRiffLimitAndRejectsTheNextRepeat()
    {
        var payload = WavePcmFixture.Create([0, 1, 2], loopStart: 0, loopEnd: 1);
        var wave = WaveFile.Read(payload);
        const int maximumRepeats = 2_147_483_628;

        Assert.Equal(4_294_967_302L, WaveLoopRenderer.GetRenderedLength(wave, maximumRepeats));
        Assert.Throws<InvalidDataException>(() => WaveLoopRenderer.GetRenderedLength(wave, maximumRepeats + 1));
        Assert.Throws<InvalidDataException>(() => WaveLoopRenderer.GetRenderedLength(wave, int.MaxValue));
        Assert.Throws<OverflowException>(() => WaveLoopRenderer.Render(wave, payload, maximumRepeats));
    }

    /// <summary>Unrepresentable output and invalid repeat counts fail before any input read or output write.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task InvalidSizesDoNotTouchStreams(int repeats)
    {
        var payload = WavePcmFixture.Create([0, 1, 2], loopStart: 0, loopEnd: 1);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([7, .. payload]) { Position = 1 };
        using var output = new WaveLoopTestStream();

        var failure = await Record.ExceptionAsync(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, repeats, TestContext.Current.CancellationToken));

        if (repeats < 0) Assert.IsType<ArgumentOutOfRangeException>(failure);
        else Assert.IsType<InvalidDataException>(failure);
        Assert.Equal(0, source.BytesRead);
        Assert.Equal(0, output.BytesWritten);
        Assert.Equal(1, source.Position);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
    }

    /// <summary>Malformed loop bounds retain the existing admission behavior.</summary>
    /// <param name="start">The declared inclusive loop start.</param>
    /// <param name="end">The declared inclusive loop end.</param>
    [Theory]
    [InlineData(-1, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 5)]
    public async Task InvalidLoopMetadataDoesNotWrite(int start, int end)
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: start, loopEnd: end);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream(payload);
        using var output = new WaveLoopTestStream();

        Assert.False(WaveLoopRenderer.CanRender(wave));
        Assert.Throws<InvalidOperationException>(() => WaveLoopRenderer.GetRenderedLength(wave, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, 1, TestContext.Current.CancellationToken));
        Assert.Equal(0, output.BytesWritten);
    }

    /// <summary>A captured data range truncated before admission never causes even a header write.</summary>
    [Fact]
    public async Task TruncatedDeclaredDataFailsBeforeWriting()
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([7, .. payload[..(wave.DataOffset + wave.DataLength - 1)]]) { Position = 1 };
        using var output = new WaveLoopTestStream();

        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, 1, TestContext.Current.CancellationToken));

        Assert.Equal(0, source.BytesRead);
        Assert.Equal(0, output.BytesWritten);
        Assert.Equal(1, source.Position);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
    }

    /// <summary>Truncation after admission fails instead of synthesizing samples and still restores the borrowed source.</summary>
    [Fact]
    public async Task TruncationDuringReadRestoresSource()
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([7, .. payload]) { Position = 1, EndAfterBytes = 2 };
        using var output = new WaveLoopTestStream();

        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, 1, TestContext.Current.CancellationToken));

        Assert.Equal(2, source.BytesRead);
        Assert.Equal(46, output.BytesWritten);
        Assert.Equal(1, source.Position);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
    }

    /// <summary>Cancellation before admission, during reads or after the final write never releases borrowed streams.</summary>
    /// <param name="phase">The exact boundary at which cancellation is injected.</param>
    [Theory]
    [InlineData("before")]
    [InlineData("read")]
    [InlineData("final-write")]
    public async Task CancellationRestoresSourceAndRetainsOwnership(string phase)
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([7, .. payload]) { Position = 1 };
        using var output = new WaveLoopTestStream();
        using var cancellation = new CancellationTokenSource();
        if (phase == "before") await cancellation.CancelAsync();
        if (phase == "read") source.AfterRead = cancellation.Cancel;
        if (phase == "final-write") output.AfterWrite = () =>
        {
            if (output.BytesWritten == WaveLoopRenderer.GetRenderedLength(wave, 1)) cancellation.Cancel();
        };

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, 1, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(1, source.Position);
        Assert.Equal(phase switch { "before" => 0L, "read" => 44L, _ => 50L }, output.BytesWritten);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
    }

    /// <summary>A destination failure after the header restores the original source without closing either stream.</summary>
    [Fact]
    public async Task OutputFailureRestoresSourceAndRetainsOwnership()
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3, 4], loopStart: 1, loopEnd: 2);
        var wave = WaveFile.Read(payload);
        using var source = new WaveLoopTestStream([7, .. payload]) { Position = 1 };
        using var output = new WaveLoopTestStream { FailWritesAfterBytes = 44 };

        var failure = await Assert.ThrowsAsync<IOException>(() =>
            WaveLoopRenderer.WriteAsync(wave, source, output, 1, TestContext.Current.CancellationToken));

        Assert.Contains("Injected", failure.Message, StringComparison.Ordinal);
        Assert.Equal(44, output.BytesWritten);
        Assert.Equal(1, source.Position);
        Assert.False(source.IsDisposed);
        Assert.False(output.IsDisposed);
    }
}

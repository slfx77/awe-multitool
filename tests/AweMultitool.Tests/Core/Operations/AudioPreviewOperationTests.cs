using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks exact prepared occurrences, independent waveform cursors and retired selection ownership.</summary>
public sealed class AudioPreviewOperationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweMultitool.AudioPreview." + Guid.NewGuid().ToString("N"));

    /// <summary>Creates an isolated directory for small synthetic source occurrences.</summary>
    public AudioPreviewOperationTests() => Directory.CreateDirectory(_root);

    /// <summary>Loose, live and recovered selections retain their exact ranges after the original source changes.</summary>
    /// <param name="origin">The browser's source provenance.</param>
    [Theory]
    [InlineData(AudioOrigin.LooseFile)]
    [InlineData(AudioOrigin.LiveChunk)]
    [InlineData(AudioOrigin.Recovered)]
    public async Task ExactOccurrenceIsImmutableAndRetiresAfterPlaybackLease(AudioOrigin origin)
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([0, 128, 192], surroundingChunks: true);
        var reference = await WriteSourceAsync(payload, origin);
        await using var selected = await AweOperations.PrepareAudioPreviewAsync(reference, token);
        var path = selected.File.FilePath;
        Assert.NotNull(selected.Wave);
        Assert.Equal(payload, await File.ReadAllBytesAsync(path, token));
        Assert.Equal(3, selected.Wave.DataLength);
        Assert.Equal(WaveFile.Read(payload).ChunkOrder, selected.Wave.ChunkOrder);
        await using var lease = selected.File.AcquireLease();
        await File.WriteAllBytesAsync(reference.SourcePath, [1, 2, 3], token);
        await selected.DisposeAsync();

        Assert.True(File.Exists(path));
        Assert.Throws<ObjectDisposedException>(() => selected.File.AcquireLease());
        Assert.Equal(payload, await File.ReadAllBytesAsync(path, token));
        await lease.DisposeAsync();
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    /// <summary>Waveform readers use separate cursors over the exact file retained by native playback.</summary>
    [Fact]
    public async Task WaveformsRemainIndependentOfSelectionRetirement()
    {
        var token = TestContext.Current.CancellationToken;
        var reference = await WriteSourceAsync(WavePcmFixture.Create([0, 128, 192]), AudioOrigin.LooseFile);
        await using var selected = await AweOperations.PrepareAudioPreviewAsync(reference, token);
        await using var playbackLease = selected.File.AcquireLease();
        await using (var firstInput = File.OpenRead(selected.File.FilePath))
        await using (var secondInput = File.OpenRead(selected.File.FilePath))
        await using (var first = await PcmWaveReader.OpenAsync(firstInput, leaveOpen: true, cancellationToken: token))
        await using (var second = await PcmWaveReader.OpenAsync(secondInput, leaveOpen: true, cancellationToken: token))
        {
            await selected.DisposeAsync();
            var sample = new float[1];
            Assert.Equal(1, await first.ReadAsync(sample, token));
            Assert.Equal(-1f, sample[0]);
            Assert.Equal(1, await first.ReadAsync(sample, token));
            Assert.Equal(0f, sample[0]);
            Assert.Equal(1, await second.ReadAsync(sample, token));
            Assert.Equal(-1f, sample[0]);
        }
        var path = selected.File.FilePath;
        await playbackLease.DisposeAsync();
        Assert.False(File.Exists(path));
    }

    /// <summary>A canceled late selection is disposed by the same shared owner used by the Audio pane.</summary>
    [Fact]
    public async Task SupersededPreparedSelectionDoesNotLeakOrPublish()
    {
        var token = TestContext.Current.CancellationToken;
        var reference = await WriteSourceAsync(WavePcmFixture.Create([0, 128, 192]), AudioOrigin.LiveChunk);
        await using var owner = new OwnedPreparation<AudioPreviewSelection>();
        var ready = new TaskCompletionSource<AudioPreviewSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = false;
        var work = owner.RunAsync(async _ =>
        {
            var prepared = await AweOperations.PrepareAudioPreviewAsync(reference, token);
            ready.SetResult(prepared);
            await release.Task;
            return prepared;
        }, _ => published = true, token);
        var result = await ready.Task.WaitAsync(token);
        owner.Cancel();
        release.SetResult();

        Assert.False(await work);
        Assert.False(published);
        Assert.False(File.Exists(result.File.FilePath));
    }

    /// <summary>Encoded WAVE preparation preserves original bytes and metadata without requiring portable PCM admission.</summary>
    [Fact]
    public async Task EncodedWaveStillPreparesWithoutInventingPcm()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([1, 2, 3, 4], WaveFormatTag.MsAdpcm, 4);
        var reference = await WriteSourceAsync(payload, AudioOrigin.LiveChunk);
        await using var selected = await AweOperations.PrepareAudioPreviewAsync(reference, token);
        Assert.NotNull(selected.Wave);
        Assert.Equal(WaveFormatTag.MsAdpcm, selected.Wave.Format.Tag);
        Assert.Equal(payload, await File.ReadAllBytesAsync(selected.File.FilePath, token));
    }

    /// <summary>Cancellation and source truncation refuse preparation without changing the captured source.</summary>
    [Fact]
    public async Task InvalidRangeAndCanceledSelectionAreRejected()
    {
        var token = TestContext.Current.CancellationToken;
        var reference = await WriteSourceAsync(WavePcmFixture.Create([0, 128]), AudioOrigin.Recovered);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.PrepareAudioPreviewAsync(reference, canceled.Token));
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            AweOperations.PrepareAudioPreviewAsync(reference with { Length = reference.Length + 1024 }, token));
    }

    /// <summary>Writes an occurrence with adjacent unrelated bytes for archive and recovered origins.</summary>
    /// <param name="payload">The exact small WAVE used by the test.</param>
    /// <param name="origin">Loose sources begin at zero; other sources have a prefixed range.</param>
    /// <returns>The captured occurrence, including a deliberately nonunique authored name.</returns>
    private async Task<AudioRef> WriteSourceAsync(byte[] payload, AudioOrigin origin)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".source");
        var offset = origin == AudioOrigin.LooseFile ? 0 : 17;
        var bytes = new byte[offset + payload.Length + (offset == 0 ? 0 : 13)];
        Array.Fill(bytes, (byte)0x5a);
        payload.CopyTo(bytes, offset);
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
        return new AudioRef { SourcePath = path, Name = "same", Origin = origin, Offset = offset, Length = payload.Length };
    }

    /// <summary>Removes only this test's synthetic source directory after all prepared owners have drained.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}

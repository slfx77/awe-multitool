using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks original recovered-WAVE occurrence identity and existing immutable media input ownership.</summary>
public sealed class CarvedWavePreviewOperationTests
{
    /// <summary>A real recovered occurrence prepares from its retained handle after the source pathname is replaced.</summary>
    [Fact]
    public async Task ScannedWaveUsesOriginalHandleAfterPathReplacement()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([0, 128, 192, 64]);
        var path = await WriteSourceAsync(directory.Root, wave);
        await using var scan = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path),
            TestContext.Current.CancellationToken);
        var source = Assert.Single(scan.Sources);
        var asset = Assert.Single(source.Assets);
        Assert.Equal(CarvedKind.Wave, asset.Kind);
        Assert.Equal(128, asset.Offset);
        Assert.Equal(wave.Length, asset.Length);
        File.Move(path, Path.Combine(directory.Root, "original.omt"));
        await File.WriteAllBytesAsync(path, "unrelated replacement"u8.ToArray(), TestContext.Current.CancellationToken);

        await using var prepared = await AweOperations.PrepareCarvedWaveAsync(
            new CarvedWavePreviewRequest(source.SourceHandle, asset), TestContext.Current.CancellationToken);

        Assert.Equal(wave, await File.ReadAllBytesAsync(prepared.File.FilePath, TestContext.Current.CancellationToken));
        Assert.NotNull(prepared.Wave);
        Assert.Equal(4, prepared.Wave.DataLength);
        Assert.Equal(TimeSpan.FromSeconds(4d / 8000), prepared.Wave.DisplayDuration);
        Assert.False(source.SourceHandle.IsClosed);
        await scan.DisposeAsync();
        Assert.True(source.SourceHandle.IsClosed);
        Assert.True(File.Exists(prepared.File.FilePath));
        Assert.Equal(2, Directory.GetFiles(directory.Root).Length);
    }

    /// <summary>PCM and encoded WAVE preserve metadata and bytes without moving or owning the scan cursor.</summary>
    /// <param name="encoded">Whether the authored format is MS ADPCM rather than PCM.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationPreservesExactRangeMetadataAndBorrowedCursor(bool encoded)
    {
        using var directory = new ModelExportTestDirectory();
        var tag = encoded ? WaveFormatTag.MsAdpcm : WaveFormatTag.Pcm;
        var wave = WavePcmFixture.Create([1, 2, 3, 4], tag, encoded ? (ushort)4 : (ushort)8,
            surroundingChunks: true);
        var path = await WriteSourceAsync(directory.Root, wave);
        using var source = File.OpenRead(path);
        source.Position = 7;
        await using var prepared = await AweOperations.PrepareCarvedWaveAsync(
            new CarvedWavePreviewRequest(source.SafeFileHandle, Asset(wave.Length)), TestContext.Current.CancellationToken);

        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.NotNull(prepared.Wave);
        Assert.Equal(tag, prepared.Wave.Format.Tag);
        Assert.Equal(WaveFile.Read(wave).ChunkOrder, prepared.Wave.ChunkOrder);
        Assert.Equal(wave, await File.ReadAllBytesAsync(prepared.File.FilePath, TestContext.Current.CancellationToken));
        Assert.Equal(".wav", Path.GetExtension(prepared.File.FilePath));
        var preparedPath = prepared.File.FilePath;
        await prepared.DisposeAsync();
        Assert.False(File.Exists(preparedPath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(preparedPath)));
        Assert.NotEqual(-1, source.ReadByte());
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>Playback and waveform leases retain only the immutable prepared input after scan and selection retire.</summary>
    [Fact]
    public async Task IndependentWaveformCursorsOutliveSourceAndSelectionUntilFinalLease()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([0, 128, 192, 64]);
        var path = await WriteSourceAsync(directory.Root, wave);
        using var source = File.OpenRead(path);
        await using var prepared = await AweOperations.PrepareCarvedWaveAsync(
            new CarvedWavePreviewRequest(source.SafeFileHandle, Asset(wave.Length)), TestContext.Current.CancellationToken);
        var preparedPath = prepared.File.FilePath;
        await using var playbackLease = prepared.File.AcquireLease();
        await source.DisposeAsync();
        await prepared.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => prepared.File.AcquireLease());
        Assert.True(File.Exists(preparedPath));
        await using (var firstInput = File.OpenRead(preparedPath))
        await using (var secondInput = File.OpenRead(preparedPath))
        await using (var first = await PcmWaveReader.OpenAsync(firstInput, leaveOpen: true,
                         cancellationToken: TestContext.Current.CancellationToken))
        await using (var second = await PcmWaveReader.OpenAsync(secondInput, leaveOpen: true,
                         cancellationToken: TestContext.Current.CancellationToken))
        {
            var sample = new float[1];
            Assert.Equal(1, await first.ReadAsync(sample, TestContext.Current.CancellationToken));
            Assert.Equal(-1f, sample[0]);
            Assert.Equal(1, await first.ReadAsync(sample, TestContext.Current.CancellationToken));
            Assert.Equal(0f, sample[0]);
            Assert.Equal(1, await second.ReadAsync(sample, TestContext.Current.CancellationToken));
            Assert.Equal(-1f, sample[0]);
        }
        await playbackLease.DisposeAsync();
        Assert.False(File.Exists(preparedPath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(preparedPath)));
    }

    /// <summary>Bad ranges, kinds and cancellation refuse admission without closing or advancing the source handle.</summary>
    [Fact]
    public async Task InvalidRangesKindsAndCancellationLeaveSourceAvailable()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var path = await WriteSourceAsync(directory.Root, wave);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var request = new CarvedWavePreviewRequest(source.SafeFileHandle, Asset(wave.Length));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareCarvedWaveAsync(request,
            canceled.Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => AweOperations.PrepareCarvedWaveAsync(
            request with { Asset = request.Asset with { Length = checked((int)source.Length) } },
            TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareCarvedWaveAsync(
            request with { Asset = request.Asset with { Kind = CarvedKind.Canvas } },
            TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareCarvedWaveAsync(
            request with { Asset = request.Asset with { Length = wave.Length - 1 } },
            TestContext.Current.CancellationToken));
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        await using var prepared = await AweOperations.PrepareCarvedWaveAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(wave, await File.ReadAllBytesAsync(prepared.File.FilePath, TestContext.Current.CancellationToken));
    }

    /// <summary>A completed but superseded input is deleted by Shared's existing preparation owner without publication.</summary>
    [Fact]
    public async Task SupersededPreparedWaveRetiresBeforeOwnershipCompletes()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var path = await WriteSourceAsync(directory.Root, wave);
        using var source = File.OpenRead(path);
        await using var owner = new OwnedPreparation<AudioPreviewSelection>();
        var ready = new TaskCompletionSource<AudioPreviewSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = false;
        var work = owner.RunAsync(async token =>
        {
            var prepared = await AweOperations.PrepareCarvedWaveAsync(
                new CarvedWavePreviewRequest(source.SafeFileHandle, Asset(wave.Length)), token);
            ready.SetResult(prepared);
            await release.Task;
            return prepared;
        }, _ => published = true, TestContext.Current.CancellationToken);
        var result = await ready.Task.WaitAsync(TestContext.Current.CancellationToken);
        owner.Cancel();
        release.SetResult();

        Assert.False(await work);
        Assert.False(published);
        Assert.False(File.Exists(result.File.FilePath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(result.File.FilePath)));
        Assert.False(source.SafeFileHandle.IsClosed);
    }

    /// <summary>Writes one synthetic recovered range with unrelated container bytes on both sides.</summary>
    /// <param name="root">The existing isolated test directory owner.</param>
    /// <param name="wave">The exact independently authored WAVE bytes.</param>
    /// <returns>The source pathname used only to acquire the test's initial handle.</returns>
    private static async Task<string> WriteSourceAsync(string root, byte[] wave)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "wave.omt");
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, wave, false)]),
            TestContext.Current.CancellationToken);
        return path;
    }

    /// <summary>Captures the independently authored occurrence at its exact source-relative offset.</summary>
    /// <param name="length">The expected WAVE extent.</param>
    /// <returns>The scan-compatible identity without acquiring another source owner.</returns>
    private static CarvedAsset Asset(int length) => new()
    {
        Kind = CarvedKind.Wave,
        Origin = CarvedOrigin.UnreferencedGap,
        Offset = 128,
        Length = length,
        Description = "independent recovered WAVE"
    };
}

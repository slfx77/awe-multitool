using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks same-open preview admission before temporary copying, including forward-only archive inputs.</summary>
public sealed class ArchivePreviewMaterializationTests
{
    /// <summary>Recognized over-budget inputs fail their format policy before trying to copy the declared missing body.</summary>
    /// <param name="format">Actual leading bytes, deliberately unrelated to the original or exported suffix.</param>
    [Theory]
    [InlineData("bmp")]
    [InlineData("dds")]
    [InlineData("canvas")]
    [InlineData("png")]
    [InlineData("glb")]
    public async Task OversizedRecognizedPrefixRefusesBeforeBodyCopy(string format)
    {
        var prefix = format switch
        {
            "bmp" => CabinetThumbnailImages.Bmp(),
            "dds" => CabinetThumbnailImages.Dds(),
            "canvas" => "OmCv"u8.ToArray(),
            // Dimension metadata is absent: encoded-image admission must not depend on identifying it.
            "png" => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
            _ => "glTF"u8.ToArray()
        };
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("payloads", "misleading.wav", prefix, declaredLength: 1024 * 1024);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        if (format == "glb")
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
                ArchiveEntryMaterialization.CreatePreviewAsync(catalog, entry.Reference, 4, 512, 512, token));
            Assert.Equal("GLB preview exceeds its encoded byte limit.", failure.Message);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() =>
                ArchiveEntryMaterialization.CreatePreviewAsync(catalog, entry.Reference, 4, 512, 512, token));
            Assert.Equal("Archive.ImageByteLimit", failure.ResourceKey);
        }
        Assert.Equal(entry.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Header dimensions can reject an admitted encoded image before any pixel decoding or body copying.</summary>
    [Fact]
    public async Task AvailableDimensionsRetainTheIndependentPixelLimit()
    {
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("", "small.dat", CabinetThumbnailImages.DeclaredBmp(1000, 1000), 4096);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() =>
            ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source), entry.Reference,
                4, 4096, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Inclusive encoded limits preserve exact pixels and original source ownership for both stream capabilities.</summary>
    /// <param name="forwardOnly">Whether the archive cursor forbids seeking, as compressed cabinet records do.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdmittedImageCopiesOnceAndRetainsExistingDecode(bool forwardOnly)
    {
        var bytes = CabinetThumbnailImages.Bmp();
        await using var source = new ArchiveModelTestSource { ForwardOnly = forwardOnly };
        var entry = source.Add("", "actually-a-wave.wav", bytes);
        var token = TestContext.Current.CancellationToken;
        string path;
        await using (var prepared = await ArchiveEntryMaterialization.CreatePreviewAsync(
            AssetBrowserCatalog.FromArchive(source), entry.Reference, 2, bytes.Length, cancellationToken: token))
        {
            path = prepared.FilePath;
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path, token));
            var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(path, 2,
                maximumImageBytes: bytes.Length), token);
            var image = Assert.IsType<CanvasImage>(result.Image);
            Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, image.Rgba);
            Assert.Equal(0, source.ActiveStreams);
        }
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Single(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>WAVE and unknown media bypass image limits and replay every byte after the captured prefix.</summary>
    /// <param name="wave">Whether portable WAVE inspection or the existing native media callback owns admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaRetainsExactPrefixAndTailWithoutImageLimit(bool wave)
    {
        var bytes = wave ? WavePcmFixture.Create(new byte[2048]) : new byte[2048];
        if (!wave) "unknown native codec"u8.CopyTo(bytes);
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("", "misleading.png", bytes);
        var token = TestContext.Current.CancellationToken;
        var nativeCalls = 0;
        await using (var prepared = await ArchiveEntryMaterialization.CreatePreviewAsync(
            AssetBrowserCatalog.FromArchive(source), entry.Reference, 1, 1, cancellationToken: token))
        {
            Assert.Equal(bytes, await File.ReadAllBytesAsync(prepared.FilePath, token));
            var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(
                prepared.FilePath, 1, (_, cancellation) =>
                {
                    Assert.Equal(token, cancellation);
                    nativeCalls++;
                    return Task.FromResult(new MediaFileMetadata(TimeSpan.FromSeconds(1), 1, 0));
                }, maximumImageBytes: 1), token);
            Assert.Equal(wave, result.Wave);
            Assert.Equal(wave ? 0 : 1, nativeCalls);
            Assert.NotNull(result.MediaMetadata);
        }
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation after source opening closes its cursor without transferring source ownership or publishing output.</summary>
    [Fact]
    public async Task CanceledAdmissionClosesTheSingleOriginalCursor()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var source = new ArchiveModelTestSource { ForwardOnly = true, OnOpened = _ => canceled.Cancel() };
        var entry = source.Add("", "image.bmp", CabinetThumbnailImages.Bmp());
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source), entry.Reference,
                4, cancellationToken: canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Prefix replay retains Shared's exact-length contract for a truncated or extended forward-only payload.</summary>
    /// <param name="extra">Whether actual bytes exceed the captured extent instead of ending too soon.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrefixReplayDoesNotRelaxExactLength(bool extra)
    {
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var bytes = new byte[1024];
        var entry = source.Add("", "unknown.dat", bytes, extra ? 1023 : 1025);
        var preparing = ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source),
            entry.Reference, 1, cancellationToken: TestContext.Current.CancellationToken);
        if (extra) await Assert.ThrowsAsync<InvalidDataException>(() => preparing);
        else await Assert.ThrowsAsync<EndOfStreamException>(() => preparing);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Preserves exact read and cancellation failures while retaining a failed real cursor before its source.</summary>
    /// <param name="failureKind">Close-only, read, foreign cancellation, or requested cancellation after a real fragment.</param>
    /// <param name="previewAdmission">Whether the bounded prefix path or the ordinary exact-copy path prepares the input.</param>
    /// <returns>Completion after an explicit retry retires the original cursor once, then the borrowed source.</returns>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task FailedCursorRetainsOriginalFailureAndSourceLastRetirement(int failureKind, bool previewAdmission)
    {
        using var fixture = new CabinetFixture(("original.dat", [1, 2, 3, 4, 5, 6], false));
        await using var cabinet = new InstallShieldAssetSource(fixture.Header);
        using var foreign = new CancellationTokenSource();
        using var requested = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var token = requested.Token;
        var order = new List<string>();
        Task? cancellation = null;
        var closeFailure = new IOException("The original materialization cursor could not close.");
        Exception? readFailure = failureKind switch
        {
            1 => new IOException("The original materialization read failed."),
            2 => new OperationCanceledException("A foreign materialization operation was canceled.", foreign.Token),
            3 => new OperationCanceledException("Materialization was canceled after its first fragment.", token),
            _ => null
        };
        await using var source = new OriginalExportRetirementSource(cabinet, cabinet.Catalog[0].Reference,
            readFailure, closeFailure, order, afterFirstRead: failureKind == 3 ? currentToken =>
            {
                Assert.Equal(token, currentToken);
                cancellation = requested.CancelAsync();
            }
        : null);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var reference = cabinet.Catalog[0].Reference;
        Task<ArchiveEntryMaterialization> preparation = previewAdmission
            ? ArchiveEntryMaterialization.CreatePreviewAsync(catalog, reference, 1, cancellationToken: token)
            : ArchiveEntryMaterialization.CreateAsync(catalog, reference, token);
        var failure = await Record.ExceptionAsync(() => preparation);
        if (cancellation is not null)
        {
            await cancellation;
        }
        Assert.NotNull(failure);
        Assert.Same(readFailure ?? closeFailure, failure);
        Assert.Equal(failureKind == 3, token.IsCancellationRequested);
        if (failure is OperationCanceledException canceled)
        {
            Assert.Equal(failureKind == 2 ? foreign.Token : token, canceled.CancellationToken);
        }
        if (readFailure is not null)
        {
            Assert.Same(closeFailure, failure.Data[ArchiveEntryMaterialization.InputCleanupFailureDataKey]);
        }
        else
        {
            Assert.False(failure.Data.Contains(ArchiveEntryMaterialization.InputCleanupFailureDataKey));
        }
        Assert.False(failure.Data.Contains(ArchiveEntryMaterialization.PreparedFileRetirementDataKey));
        Assert.Equal(1, source.Opens);
        Assert.Equal(1, source.CloseAttempts);
        Assert.False(source.IsCursorClosed);
        Assert.Equal(0, source.DisposeAttempts);
        Assert.Same(cabinet.Catalog[0], source.GetEntry(reference));
        Assert.Equal(new[] { "cursor-close-failed" }, order);

        var retirement = ArchiveEntryMaterialization.GetInputRetirement(failure);
        Assert.NotNull(retirement);
        Assert.Same(retirement, ArchiveEntryMaterialization.GetInputRetirement(failure));
        Assert.Equal(1, source.CloseAttempts);
        Assert.Equal(0, source.DisposeAttempts);
        await using var sourceLast = new MediaInputOwner(retirement, MediaInputLease.Own(source));
        await sourceLast.DisposeAsync();
        Assert.Equal(2, source.CloseAttempts);
        Assert.True(source.IsCursorClosed);
        Assert.Equal(1, source.DisposeAttempts);
        Assert.Equal(new[] { "cursor-close-failed", "cursor-close", "source-dispose" }, order);
        await sourceLast.DisposeAsync();
        Assert.Equal(2, source.CloseAttempts);
        Assert.Equal(1, source.DisposeAttempts);
    }

    /// <summary>Declared failed Shared storage must retire before the still-open original cursor and borrowed source.</summary>
    /// <returns>Completion after actual nonrecursive storage cleanup blocks cursor retry, then succeeds in source-last order.</returns>
    [Fact]
    public async Task FailedPreparedStorageRetiresBeforeOriginalCursorAndSource()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] preparedBytes = [9, 8, 7];
        await using var prepared = await PreparedMediaFile.CreateAsync(preparedBytes, ".bin", token);
        var directory = Path.GetDirectoryName(prepared.FilePath)!;
        var unexpected = Path.Combine(directory, "test-owned-unexpected-child");
        byte[] unexpectedBytes = [6, 5];
        await File.WriteAllBytesAsync(unexpected, unexpectedBytes, token);
        MediaInputOwner? sourceLast = null;
        try
        {
            var storageFailure = await Record.ExceptionAsync(() => prepared.DisposeAsync().AsTask());
            Assert.IsAssignableFrom<IOException>(storageFailure);
            Assert.False(File.Exists(prepared.FilePath));
            Assert.True(Directory.Exists(directory));
            Assert.Equal(unexpected, Assert.Single(Directory.GetFiles(directory)));

            using var fixture = new CabinetFixture(("original.dat", [1, 2, 3, 4, 5, 6], false));
            await using var cabinet = new InstallShieldAssetSource(fixture.Header);
            var order = new List<string>();
            string[] failedOrder = ["cursor-close-failed"];
            string[] retiredOrder = ["cursor-close-failed", "cursor-close", "source-dispose"];
            var readFailure = new IOException("The original read retains failed Shared preparation storage.");
            readFailure.Data[PreparedMediaFile.RetirementDataKey] = prepared;
            readFailure.Data[PreparedMediaFile.CleanupFailureDataKey] = storageFailure;
            var closeFailure = new IOException("The original cursor also failed its first close.");
            await using var source = new OriginalExportRetirementSource(cabinet, cabinet.Catalog[0].Reference,
                readFailure, closeFailure, order, beforeSourceDispose: () => Assert.False(Directory.Exists(directory)));
            var failure = await Record.ExceptionAsync(() => ArchiveEntryMaterialization.CreateAsync(
                AssetBrowserCatalog.FromArchive(source), cabinet.Catalog[0].Reference, token));
            Assert.Same(readFailure, failure);
            Assert.IsAssignableFrom<IAsyncDisposable>(failure!.Data[PreparedMediaFile.RetirementDataKey]);
            Assert.Same(storageFailure, failure.Data[PreparedMediaFile.CleanupFailureDataKey]);
            Assert.Same(closeFailure, failure.Data[ArchiveEntryMaterialization.InputCleanupFailureDataKey]);
            Assert.False(failure.Data.Contains(ArchiveEntryMaterialization.PreparedFileRetirementDataKey));
            Assert.Equal(1, source.Opens);
            Assert.Equal(1, source.CloseAttempts);
            Assert.False(source.IsCursorClosed);
            Assert.Equal(0, source.DisposeAttempts);
            Assert.Equal(failedOrder, order);

            var retirement = ArchiveEntryMaterialization.GetInputRetirement(failure);
            Assert.NotNull(retirement);
            Assert.Same(retirement, ArchiveEntryMaterialization.GetInputRetirement(failure));
            sourceLast = new MediaInputOwner(retirement, MediaInputLease.Own(source));
            var retryFailure = await Record.ExceptionAsync(() => sourceLast.DisposeAsync().AsTask());
            Assert.IsAssignableFrom<IOException>(retryFailure);
            Assert.True(Directory.Exists(directory));
            Assert.True(File.Exists(unexpected));
            Assert.Equal(1, source.CloseAttempts);
            Assert.Equal(0, source.DisposeAttempts);
            Assert.Equal(failedOrder, order);

            File.Delete(unexpected);
            await sourceLast.DisposeAsync();
            Assert.False(Directory.Exists(directory));
            Assert.Equal(2, source.CloseAttempts);
            Assert.True(source.IsCursorClosed);
            Assert.Equal(1, source.DisposeAttempts);
            Assert.Equal(retiredOrder, order);
            await sourceLast.DisposeAsync();
            Assert.Equal(2, source.CloseAttempts);
            Assert.Equal(1, source.DisposeAttempts);
        }
        finally
        {
            if (File.Exists(unexpected))
            {
                File.Delete(unexpected);
            }
            if (sourceLast is not null)
            {
                await sourceLast.DisposeAsync();
            }
        }
    }
}

using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Canvas;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises real media handlers through the GUI's shared recovery, ordered accounting and input retirement.</summary>
public sealed class MediaExportRecoveryTests
{
    /// <summary>A failed source remains an identified item while surrounding raw audio survives unchanged; cancellation stops later work.</summary>
    /// <param name="truncated">Whether the failed occurrence exceeds an existing source instead of naming a missing source.</param>
    /// <param name="cancelAfterFailure">Whether to cancel after recording the failure and before the last occurrence starts.</param>
    /// <returns>Completion after checking exact bytes, original errors, captured requests and retired source ownership.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AudioRecoveryPreservesBytesAndOriginalItemIdentity(bool truncated, bool cancelAfterFailure)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(directory.Root);
        var firstBytes = WaveTestData.Create(0x24);
        var lastBytes = WaveTestData.Create(0xa7);
        var sourcePath = Path.Combine(directory.Root, "sounds.omt");
        var source = new byte[17 + firstBytes.Length];
        firstBytes.CopyTo(source, 17);
        await File.WriteAllBytesAsync(sourcePath, source, token);
        var first = new AudioRef
        {
            SourcePath = sourcePath,
            Name = "voice",
            Origin = AudioOrigin.LiveChunk,
            Offset = 17,
            Length = firstBytes.Length,
            ChunkId = 9
        };
        var failed = truncated
            ? first with { Length = first.Length + 1, ChunkId = 10 }
            : first with { SourcePath = Path.Combine(directory.Root, "missing.omt"), ChunkId = 10 };
        var output = Path.Combine(directory.Root, "output");
        var failedDirectory = Path.Combine(output, "failed");
        Directory.CreateDirectory(failedDirectory);
        var preserved = WaveTestData.Create(0x63);
        var failedDestination = Path.Combine(failedDirectory, "voice.wav");
        await File.WriteAllBytesAsync(failedDestination, preserved, token);
        await using var reader = new AudioExportReadSession();
        AudioExportRequest[] requests =
        [
            new(reader, first, Path.Combine(output, "first"), "voice"),
            new(reader, failed, failedDirectory, "voice"),
            new(lastBytes, Path.Combine(output, "last"), "voice")
        ];
        Exception? observedFailure = null;
        var operation = new RecoverableOperation<AudioExportRequest, bool>(new AudioExportOperation(), failure =>
        {
            observedFailure = failure;
            return failure is IOException or UnauthorizedAccessException or InvalidDataException;
        });

        var result = await RunBatchAsync(requests, operation, reader, cancelAfterFailure, token);

        AssertAttempts(result, requests, observedFailure, cancelAfterFailure);
        if (truncated)
            Assert.IsType<EndOfStreamException>(observedFailure);
        else
            Assert.Equal(failed.SourcePath, Assert.IsType<FileNotFoundException>(observedFailure).FileName);
        Assert.Same(failed, result.Results[1].Input.Reference);
        Assert.Equal(firstBytes, await File.ReadAllBytesAsync(Path.Combine(output, "first", "voice.wav"), token));
        Assert.Equal(preserved, await File.ReadAllBytesAsync(failedDestination, token));
        var lastDestination = Path.Combine(output, "last", "voice.wav");
        if (cancelAfterFailure)
            Assert.False(File.Exists(lastDestination));
        else
            Assert.Equal(lastBytes, await File.ReadAllBytesAsync(lastDestination, token));
        Assert.Equal(cancelAfterFailure ? 2 : 3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Throws<ObjectDisposedException>(() => reader.OpenRead(first));
        AssertSourceReleased(sourcePath, source.Length);
    }

    /// <summary>Explicit failure reporting preserves decoded/prepared PNGs and previous files across source, pixel and publication failures.</summary>
    /// <param name="failureKind">The real source, decoder, captured-pixel or output failure inserted between successful images.</param>
    /// <param name="cancelAfterFailure">Whether recording that failure retires the batch before its final image starts.</param>
    /// <returns>Completion after checking complete RGBA bytes, original error objects and retired decoder ownership.</returns>
    [Theory]
    [InlineData("missing", false)]
    [InlineData("decode", false)]
    [InlineData("prepared", false)]
    [InlineData("decoded-write", false)]
    [InlineData("prepared-write", false)]
    [InlineData("decode", true)]
    public async Task TextureRecoveryPreservesPixelsAndReportsEveryFailure(string failureKind, bool cancelAfterFailure)
    {
        using var fixture = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, token);
        var expectedFirst = fixture.Source.Decode(fixture.Reference, token);
        var expectedLast = expectedFirst with { Rgba = expectedFirst.Rgba.ToArray() };
        expectedLast.Rgba[^2] ^= 0xff;
        var reference = fixture.Reference with { Name = "face" };
        var failedReference = failureKind switch
        {
            "missing" => reference with { SourcePath = Path.Combine(fixture.Root, "missing.omt") },
            "decode" => reference with { Offset = 0, ChunkId = 43 },
            _ => reference
        };
        var output = Path.Combine(fixture.Root, "output");
        var failedRoot = Path.Combine(output, "failed");
        var writeFailure = failureKind is "decoded-write" or "prepared-write";
        var failedDestination = writeFailure
            ? failedRoot
            : Path.Combine(failedRoot, Path.GetFileNameWithoutExtension(failedReference.SourcePath), "face.png");
        Directory.CreateDirectory(Path.GetDirectoryName(failedDestination)!);
        byte[] preserved = [0x41, 0x57, 0x45, 0x20, 0x6b, 0x65, 0x65, 0x70];
        await File.WriteAllBytesAsync(failedDestination, preserved, token);
        var failedPixels = failureKind switch
        {
            "prepared" => new CanvasImage(1, 1, 32, [0x19]),
            "prepared-write" => expectedFirst,
            _ => null
        };
        await using var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TextureExportRequest[] requests =
        [
            new(reference, Path.Combine(output, "first"), cache, taken, SkipExpectedFailures: false),
            new(failedReference, failedRoot, cache, taken, failedPixels, SkipExpectedFailures: false),
            new(reference, Path.Combine(output, "last"), cache, taken, expectedLast, SkipExpectedFailures: false)
        ];
        Exception? observedFailure = null;
        var operation = new RecoverableOperation<TextureExportRequest, bool>(new TextureExportOperation(), failure =>
        {
            observedFailure = failure;
            return LooseImageFile.IsDecodeFailure(failure);
        });

        var result = await RunBatchAsync(requests, operation, cache, cancelAfterFailure, token);

        AssertAttempts(result, requests, observedFailure, cancelAfterFailure);
        switch (failureKind)
        {
            case "missing":
                Assert.Equal(failedReference.SourcePath, Assert.IsType<FileNotFoundException>(observedFailure).FileName);
                break;
            case "decode":
                Assert.IsType<InvalidDataException>(observedFailure);
                break;
            case "prepared":
                Assert.IsType<ArgumentException>(observedFailure);
                break;
            default:
                Assert.True(observedFailure is IOException or UnauthorizedAccessException, observedFailure?.ToString());
                break;
        }
        Assert.Same(failedReference, result.Results[1].Input.Reference);
        AssertPixels(Path.Combine(output, "first", "source", "face.png"), expectedFirst);
        Assert.Equal(preserved, await File.ReadAllBytesAsync(failedDestination, token));
        var lastDestination = Path.Combine(output, "last", "source", "face.png");
        if (cancelAfterFailure)
            Assert.False(File.Exists(lastDestination));
        else
            AssertPixels(lastDestination, expectedLast);
        Assert.Equal(cancelAfterFailure ? 2 : 3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Throws<ObjectDisposedException>(() => cache.Decode(reference, token));
        AssertSourceReleased(reference.SourcePath, fixture.Container.Length);
    }

    /// <summary>Runs exact captured requests with production ownership, canceling only after a failed item's accounting is published.</summary>
    /// <typeparam name="TRequest">The application's original captured media request.</typeparam>
    /// <param name="requests">The ordered success/failure/success plan whose object identities must survive execution.</param>
    /// <param name="operation">The real handler wrapped in the workflow's explicit recoverable-error policy.</param>
    /// <param name="inputOwner">The actual source reader/cache transferred to the admitted job.</param>
    /// <param name="cancelAfterFailure">Whether the failed-item completion observer requests cancellation.</param>
    /// <param name="cancellationToken">The test runner's lifetime, independent of optional workflow cancellation.</param>
    /// <returns>The terminal result after the original input owner has retired.</returns>
    private static async Task<OperationJobResult<TRequest, OperationAttempt<bool>>> RunBatchAsync<TRequest>(
        TRequest[] requests, RecoverableOperation<TRequest, bool> operation, IAsyncDisposable inputOwner,
        bool cancelAfterFailure, CancellationToken cancellationToken)
        where TRequest : class
    {
        List<TRequest> started = [];
        await using var job = new OwnedSequentialJob<TRequest, OperationAttempt<bool>>(operation);
        var plan = new SequentialOperationRequest<TRequest, OperationAttempt<bool>>(requests,
            starting: (_, input) => started.Add(input),
            completed: item =>
            {
                if (cancelAfterFailure && item.Index == 1) job.Cancel();
            });
        var result = await job.RunAsync(plan, inputOwner, cancellationToken);
        Assert.Equal(result.Results.Count, started.Count);
        for (var index = 0; index < started.Count; index++)
            Assert.Same(requests[index], started[index]);
        return result;
    }

    /// <summary>Checks that recovery retains the original failed occurrence and exception without faulting or renumbering the batch.</summary>
    /// <typeparam name="TRequest">The captured application request type.</typeparam>
    /// <param name="result">The fully drained shared job result.</param>
    /// <param name="requests">The original ordered request instances.</param>
    /// <param name="observedFailure">The original exception passed to the recovery policy.</param>
    /// <param name="canceled">Whether the observer canceled after the failure was recorded.</param>
    private static void AssertAttempts<TRequest>(OperationJobResult<TRequest, OperationAttempt<bool>> result,
        TRequest[] requests, Exception? observedFailure, bool canceled)
        where TRequest : class
    {
        Assert.Equal(canceled ? OperationJobOutcome.Canceled : OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Null(result.CleanupFailure);
        Assert.Null(result.CancellationFailure);
        Assert.Empty(result.PresentationFailures);
        Assert.Equal(canceled ? 2 : 3, result.Results.Count);
        Assert.NotNull(observedFailure);
        for (var index = 0; index < result.Results.Count; index++)
        {
            var item = result.Results[index];
            Assert.Equal(index, item.Index);
            Assert.Same(requests[index], item.Input);
            Assert.Equal(index != 1, item.Result.IsSuccess);
            if (index == 1)
                Assert.Same(observedFailure, item.Result.Failure);
            else
            {
                Assert.True(item.Result.Value);
                Assert.Null(item.Result.Failure);
            }
        }
    }

    /// <summary>Reopens a fixture exclusively after the job retires its production reader or decoder cache.</summary>
    /// <param name="path">The known fixture source, never an application corpus file.</param>
    /// <param name="expectedLength">The complete source extent written before the job.</param>
    private static void AssertSourceReleased(string path, int expectedLength)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expectedLength, exclusive.Length);
    }

    /// <summary>Decodes committed PNG output and checks every color and alpha byte against the captured image.</summary>
    /// <param name="path">The exact planned published PNG.</param>
    /// <param name="expected">The original dimensions and RGBA bytes.</param>
    private static void AssertPixels(string path, CanvasImage expected)
    {
        using var actual = Image.Load<Rgba32>(path);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        var pixels = new byte[expected.Rgba.Length];
        actual.CopyPixelDataTo(pixels);
        Assert.Equal(expected.Rgba, pixels);
    }
}

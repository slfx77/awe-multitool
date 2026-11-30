using System.Buffers.Binary;
using System.Security.Cryptography;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks raw audio fidelity, preserved CLI validation and the real export reader's job lifetime.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class AudioExportOperationTests : IDisposable
{
    private readonly string _root;

    /// <summary>Creates a unique temporary directory for small synthetic inputs and actual export files.</summary>
    public AudioExportOperationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.AudioExport.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    /// <summary>Both request forms preserve non-PCM format bytes, unknown metadata and padding without re-encoding.</summary>
    /// <param name="prepared">Whether to use retained bytes instead of a captured reader/reference.</param>
    /// <returns>Completion after the complete exported WAVE bytes have been compared.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreparedAndRangeRequestsPreserveAllRawBytes(bool prepared)
    {
        var token = TestContext.Current.CancellationToken;
        var payload = NonPcmWithMetadata();
        var reference = await WriteContainerAsync(payload, token);
        var output = Path.Combine(_root, "output");
        await using var reader = new AudioExportReadSession();
        var request = prepared
            ? new AudioExportRequest(payload, output, "voice")
            : new AudioExportRequest(reader, reference, output, "voice");
        if (prepared) File.Delete(reference.SourcePath);

        Assert.True(await new AudioExportOperation().ExecuteAsync(request, token));

        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(output, "voice.wav"), token));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        if (prepared) Assert.False(File.Exists(reference.SourcePath));
    }

    /// <summary>The GUI's raw reader can export malformed WAVE bytes while the CLI still reports its existing parse failure.</summary>
    /// <returns>Completion after raw export and the unchanged CLI failure/output behavior are checked.</returns>
    [Fact]
    public async Task MalformedRawExportDoesNotRemoveCliValidation()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WaveTestData.Create(0x35)[..12];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), 4);
        var source = Path.Combine(_root, "broken.sbv");
        await File.WriteAllBytesAsync(source, payload, token);
        var reference = new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = source,
            Name = "broken",
            Length = payload.Length
        };
        var guiOutput = Path.Combine(_root, "gui");
        var cliOutput = Path.Combine(_root, "cli");
        await using var reader = new AudioExportReadSession();

        Assert.True(await new AudioExportOperation().ExecuteAsync(
            new AudioExportRequest(reader, reference, guiOutput, "broken"), token));
        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(guiOutput, "broken.wav"), token));
        Assert.Equal(1, AudioCommand.Execute(source, cliOutput, false, false, token));
        Assert.False(Directory.Exists(cliOutput));
    }

    /// <summary>An incomplete container range fails before opening or truncating an existing destination.</summary>
    /// <returns>Completion after the original read failure and preserved destination bytes are checked.</returns>
    [Fact]
    public async Task TruncatedReadPreservesExistingDestination()
    {
        var token = TestContext.Current.CancellationToken;
        var reference = await WriteContainerAsync(WaveTestData.Create(0x51), token);
        var output = Path.Combine(_root, "output");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "voice.wav");
        var existing = WaveTestData.Create(0x79);
        await File.WriteAllBytesAsync(destination, existing, token);
        await using var reader = new AudioExportReadSession();
        var request = new AudioExportRequest(reader, reference with { Length = reference.Length + 128 },
            output, "voice");

        await Assert.ThrowsAsync<EndOfStreamException>(() => new AudioExportOperation().ExecuteAsync(request, token));

        Assert.Equal(existing, await File.ReadAllBytesAsync(destination, token));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>Pre-cancellation creates no output; cancellation after a completed item retains its file and recorded result.</summary>
    /// <returns>Completion after the canceled operation and real two-item job are fully observed.</returns>
    [Fact]
    public async Task CancellationPreservesConfirmedWritesWithoutStartingTheNextItem()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WaveTestData.Create(0x42);
        var operation = new AudioExportOperation();
        var canceledOutput = Path.Combine(_root, "pre-canceled");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(
            new AudioExportRequest(payload, canceledOutput, "none"), canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.False(Directory.Exists(canceledOutput));

        var output = Path.Combine(_root, "confirmed");
        await using var job = new OwnedSequentialJob<AudioExportRequest, bool>(operation);
        var request = new SequentialOperationRequest<AudioExportRequest, bool>(
            [new(payload, output, "first"), new(WaveTestData.Create(0x84), output, "second")],
            completed: _ => job.Cancel());

        var result = await job.RunAsync(request, cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(output, "first.wav"), token));
        Assert.False(File.Exists(Path.Combine(output, "second.wav")));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>An admitted reader is retired before its job returns, releasing the source handle and rejecting reuse.</summary>
    /// <returns>Completion after the raw output, reader retirement and exclusive source reopening are checked.</returns>
    [Fact]
    public async Task JobRetiresItsReaderBeforeReturning()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WaveTestData.Create(0x63);
        var reference = await WriteContainerAsync(payload, token);
        var output = Path.Combine(_root, "output");
        await using var reader = new AudioExportReadSession();
        await using var job = new OwnedSequentialJob<AudioExportRequest, bool>(new AudioExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<AudioExportRequest, bool>(
            [new(reader, reference, output, "voice")]), reader, token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(output, "voice.wav"), token));
        Assert.Throws<ObjectDisposedException>(() => reader.OpenRead(reference));
        using var exclusive = File.Open(reference.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(17 + payload.Length + 5, exclusive.Length);
    }

    /// <summary>Real GUI-range export stays below a full-payload allocation and can publish over its retained source path.</summary>
    /// <returns>Completion after exact hashing, bounded allocation and source cursor retention are checked.</returns>
    [Fact]
    public async Task LargeRangeExportIsBoundedAndCanReplaceItsSource()
    {
        var token = TestContext.Current.CancellationToken;
        var source = CreateLargeWave();
        byte[] expected;
        using (var original = File.OpenRead(source)) expected = await SHA256.HashDataAsync(original, token);
        var reference = new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = source,
            Name = "large",
            Length = (int)new FileInfo(source).Length
        };
        await using var reader = new AudioExportReadSession();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        Assert.True(await new AudioExportOperation().ExecuteAsync(
            new AudioExportRequest(reader, reference, _root, "large"), token));
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        Assert.True(allocated < 4 * 1024 * 1024, $"Export allocated {allocated} bytes for an 8 MiB sound.");
        using (var output = File.OpenRead(source)) Assert.Equal(expected, await SHA256.HashDataAsync(output, token));
        using (var retained = reader.OpenRead(reference)) Assert.Equal(expected, await SHA256.HashDataAsync(retained, token));
        Assert.Single(Directory.GetFiles(_root));
    }

    /// <summary>Cataloging and CLI listing an 8 MiB sound allocate metadata instead of the sample payload.</summary>
    [Fact]
    public void LargeCatalogAndCliListingDoNotBufferSamples()
    {
        var source = CreateLargeWave();
        var output = Path.Combine(_root, "unused-output");
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var catalog = AudioCatalog.Scan(_root, TestContext.Current.CancellationToken);
        Assert.Equal(0, AudioCommand.Execute(source, output, true, false, TestContext.Current.CancellationToken));
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        Assert.True(allocated < 4 * 1024 * 1024, $"Metadata paths allocated {allocated} bytes for an 8 MiB sound.");
        var item = Assert.Single(Assert.Single(catalog).Live);
        Assert.Equal(8 * 1024 * 1024, item.Info!.FrameCount);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Creates a large zero-filled sample extent using one tiny WAVE header.</summary>
    /// <returns>A real seekable WAVE path owned by this test instance.</returns>
    private string CreateLargeWave()
    {
        const int samples = 8 * 1024 * 1024;
        var bytes = WaveTestData.Create(0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), samples + 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), samples);
        var source = Path.Combine(_root, "large.wav");
        using var output = File.Create(source);
        output.Write(bytes);
        output.SetLength(samples + 44);
        return source;
    }

    /// <summary>Writes a captured byte range between unrelated prefix/suffix bytes, without requiring an OMT parser fixture.</summary>
    /// <param name="payload">The exact sound bytes addressed by the returned reference.</param>
    /// <param name="cancellationToken">The test lifetime for writing its input file.</param>
    /// <returns>A live-chunk reference into the actual small test-owned file.</returns>
    private async Task<AudioRef> WriteContainerAsync(byte[] payload, CancellationToken cancellationToken)
    {
        var source = Path.Combine(_root, "source.omt");
        var bytes = new byte[17 + payload.Length + 5];
        Array.Fill(bytes, (byte)0xcc);
        payload.CopyTo(bytes, 17);
        await File.WriteAllBytesAsync(source, bytes, cancellationToken);
        return new AudioRef
        {
            Origin = AudioOrigin.LiveChunk,
            SourcePath = source,
            Name = "voice",
            Offset = 17,
            Length = payload.Length,
            ChunkId = 7
        };
    }

    /// <summary>Adds an unknown three-byte metadata chunk and nonzero padding to existing WAVE fixture bytes.</summary>
    /// <returns>A non-PCM payload whose entire encoding must survive raw export unchanged.</returns>
    private static byte[] NonPcmWithMetadata()
    {
        var original = WaveTestData.Create(0xa5);
        var bytes = new byte[original.Length + 12];
        original.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), 0x0011);
        "JUNK"u8.CopyTo(bytes.AsSpan(original.Length));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(original.Length + 4), 3);
        bytes[original.Length + 8] = 0x12;
        bytes[original.Length + 9] = 0x34;
        bytes[original.Length + 10] = 0x56;
        bytes[original.Length + 11] = 0x99;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        return bytes;
    }

    /// <summary>Removes only this test instance's temporary files after asynchronous reader/job scopes have retired.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}

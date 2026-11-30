using System.Buffers.Binary;
using System.Text;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.DiscImage;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Checks independent synthetic disc sectors, directory traversal and staged extraction contracts.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class DiscImageArchiveTests
{
    /// <summary>Each supported physical layout retains depth-first names and exact payload boundaries across sectors.</summary>
    /// <param name="mode">Zero selects cooked sectors; one and two select the raw sector payload offsets.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void CatalogAndEntryStreamsRetainSupportedLayouts(int mode)
    {
        using var fixture = new DiscFixture(mode);
        using var source = DiscImageArchive.Open(fixture.Image, TestContext.Current.CancellationToken);
        Assert.Equal(["NEST/INNER.BIN", "FIRST.BIN", "LAST.BIN", "EMPTY.BIN"],
            source.Entries.Select(entry => entry.FullName));
        Assert.Equal([9L, 2061L, 3L, 0L], source.Entries.Select(entry => entry.Size));
        using var first = source.OpenEntry(source.Entries[1], TestContext.Current.CancellationToken);
        using var independent = source.OpenEntry(source.Entries[1], TestContext.Current.CancellationToken);
        Assert.Equal(2061, first.Length);
        Assert.Equal((int)fixture.FirstPayload[0], first.ReadByte());
        var actual = new byte[fixture.FirstPayload.Length];
        independent.ReadExactly(actual);
        Assert.Equal(fixture.FirstPayload, actual);
        Assert.Equal((int)fixture.FirstPayload[1], first.ReadByte());
        Assert.Equal(-1, independent.ReadByte());
        Assert.Equal(0, independent.Read(new byte[7]));
        using var empty = source.OpenEntry(source.Entries[3], TestContext.Current.CancellationToken);
        Assert.Equal(0, empty.Length);
        Assert.Equal(-1, empty.ReadByte());
    }

    /// <summary>Quoted track names and the existing same-stem fallback both resolve to the independently encoded raw image.</summary>
    /// <param name="fallback">Whether the cue names a missing track and relies on its same-stem sibling.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CueResolutionRetainsQuotedTracksAndSiblingFallback(bool fallback)
    {
        using var fixture = new DiscFixture(1);
        var cue = Path.ChangeExtension(fixture.Image, ".cue");
        var track = fallback ? "renamed missing track.bin" : Path.GetFileName(fixture.Image);
        File.WriteAllText(cue, $"FILE \"{track}\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

        Assert.True(DiscImageArchive.IsDiscImage(cue));
        var entries = DiscImageArchive.GetFileList(cue, TestContext.Current.CancellationToken);
        Assert.Equal(["NEST/INNER.BIN", "FIRST.BIN", "LAST.BIN", "EMPTY.BIN"],
            entries.Select(entry => entry.FullName));
        using var source = DiscImageArchive.Open(cue, TestContext.Current.CancellationToken);
        using var input = source.OpenEntry(source.Entries[2], TestContext.Current.CancellationToken);
        var bytes = new byte[3];
        input.ReadExactly(bytes);
        Assert.Equal(new byte[] { 71, 72, 73 }, bytes);
    }

    /// <summary>A record crossing the end of a directory sector is rejected instead of consuming neighboring sector bytes.</summary>
    [Fact]
    public void CrossSectorDirectoryRecordIsRejected()
    {
        using var fixture = new DiscFixture(0, malformedDirectory: true);
        Assert.Throws<InvalidDataException>(() =>
            DiscImageArchive.GetFileList(fixture.Image, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(fixture.Output));
    }

    /// <summary>Already-canceled reads reject directory work and output creation, including a nonexistent input.</summary>
    [Fact]
    public void CancellationPrecedesCatalogReadsAndExtraction()
    {
        using var fixture = new DiscFixture(0);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var missing = Path.Combine(fixture.Root, "missing.iso");
        var error = Assert.ThrowsAny<OperationCanceledException>(() =>
            DiscImageArchive.GetFileList(missing, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.ThrowsAny<OperationCanceledException>(() => DiscImageArchive.Open(fixture.Image, cancellation.Token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            DiscImageArchive.ExtractFiles(fixture.Image, fixture.Output, cancellationToken: cancellation.Token));
        Assert.False(Directory.Exists(fixture.Output));
    }

    /// <summary>The token captured when opening an entry remains effective after a successful partial read.</summary>
    [Fact]
    public void OpenEntryTokenCancelsSubsequentSynchronousReads()
    {
        using var fixture = new DiscFixture(2);
        using var source = DiscImageArchive.Open(fixture.Image, TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        using var input = source.OpenEntry(source.Entries[1], cancellation.Token);
        Assert.NotEqual(-1, input.ReadByte());
        cancellation.Cancel();

        var error = Assert.ThrowsAny<OperationCanceledException>(() => input.ReadByte());
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.ThrowsAny<OperationCanceledException>(() => source.OpenEntry(source.Entries[1], cancellation.Token));
    }

    /// <summary>Asynchronous reads honor their own token without poisoning another cursor on the same source.</summary>
    [Fact]
    public async Task ReadTokenCancellationKeepsIndependentEntryUsable()
    {
        using var fixture = new DiscFixture(1);
        using var source = DiscImageArchive.Open(fixture.Image, TestContext.Current.CancellationToken);
        await using var input = source.OpenEntry(source.Entries[1], TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await input.ReadExactlyAsync(new byte[1], cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        await using var independent = source.OpenEntry(source.Entries[1], TestContext.Current.CancellationToken);
        var actual = new byte[fixture.FirstPayload.Length];
        await independent.ReadExactlyAsync(actual, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.FirstPayload, actual);
        Assert.Equal(0, await independent.ReadAsync(new byte[1], TestContext.Current.CancellationToken));
    }

    /// <summary>Legacy extraction counts every record, reports committed items once and retains last-name-wins replacement.</summary>
    [Fact]
    public void PublicExtractionRetainsProgressAndDuplicateReplacement()
    {
        using var fixture = new DiscFixture(2, duplicateName: true);
        Directory.CreateDirectory(fixture.Output);
        var replaced = Path.Combine(fixture.Output, "FIRST.BIN");
        File.WriteAllBytes(replaced, [99]);
        var progress = new List<(int Written, int Total)>();

        var written = DiscImageArchive.ExtractFiles(fixture.Image, fixture.Output,
            (count, total) => progress.Add((count, total)), TestContext.Current.CancellationToken);

        Assert.Equal(4, written);
        Assert.Equal([(1, 4), (2, 4), (3, 4), (4, 4)], progress);
        Assert.Equal(new byte[] { 71, 72, 73 }, File.ReadAllBytes(replaced));
        Assert.Equal(new byte[] { 31, 32, 33, 34, 35, 36, 37, 38, 39 },
            File.ReadAllBytes(Path.Combine(fixture.Output, "NEST", "INNER.BIN")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(fixture.Output, "EMPTY.BIN")));
        Assert.Equal(3, Directory.GetFiles(fixture.Output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Progress cancellation keeps completed output, stops the next item and preserves success after the final callback.</summary>
    /// <param name="cancelAt">The one-based committed item whose observer cancels extraction.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ProgressCancellationRetainsItsCommitBoundary(int cancelAt)
    {
        using var fixture = new DiscFixture(0);
        using var cancellation = new CancellationTokenSource();
        var observations = new List<int>();
        void Observe(int written, int total)
        {
            Assert.Equal(4, total);
            observations.Add(written);
            if (written == cancelAt) cancellation.Cancel();
        }

        if (cancelAt == 4)
            Assert.Equal(4, DiscImageArchive.ExtractFiles(fixture.Image, fixture.Output, Observe, cancellation.Token));
        else
            Assert.ThrowsAny<OperationCanceledException>(() =>
                DiscImageArchive.ExtractFiles(fixture.Image, fixture.Output, Observe, cancellation.Token));

        Assert.Equal(Enumerable.Range(1, cancelAt), observations);
        Assert.Equal(cancelAt, Directory.GetFiles(fixture.Output, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(new byte[] { 31, 32, 33, 34, 35, 36, 37, 38, 39 },
            File.ReadAllBytes(Path.Combine(fixture.Output, "NEST", "INNER.BIN")));
    }

    /// <summary>The CLI lists the complete disc catalog exactly once before extraction and preserves its count and exit code.</summary>
    [Fact]
    public void CommandRetainsDiscListingWithoutDuplicateCompletionLines()
    {
        using var fixture = new DiscFixture(0);
        var result = Capture(() => ArchiveCommand.Execute(fixture.Image, fixture.Output, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("CD image: 4 file(s)", result.Output);
        Assert.Contains("Extracted 4 file(s)", result.Output);
        foreach (var name in new[] { "NEST/INNER.BIN", "FIRST.BIN", "LAST.BIN", "EMPTY.BIN" })
        {
            Assert.Equal(1, result.Output.Split(name, StringSplitOptions.None).Length - 1);
            Assert.True(result.Output.IndexOf(name, StringComparison.Ordinal) <
                result.Output.IndexOf("Extracted 4 file(s)", StringComparison.Ordinal));
        }
        Assert.Equal(fixture.FirstPayload, File.ReadAllBytes(Path.Combine(fixture.Output, "FIRST.BIN")));
    }

    /// <summary>A missing later payload keeps prior successful files and the existing failed destination intact.</summary>
    [Fact]
    public void LaterPayloadFailurePreservesEarlierCommitsAndExistingDestination()
    {
        using var fixture = new DiscFixture(0, invalidLastExtent: true);
        Directory.CreateDirectory(fixture.Output);
        var failed = Path.Combine(fixture.Output, "LAST.BIN");
        File.WriteAllBytes(failed, [99]);

        var result = Capture(() => ArchiveCommand.Execute(fixture.Image, fixture.Output, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Error:", result.Output);
        Assert.DoesNotContain("Extracted ", result.Output);
        Assert.Equal(fixture.FirstPayload, File.ReadAllBytes(Path.Combine(fixture.Output, "FIRST.BIN")));
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(failed));
        Assert.False(File.Exists(Path.Combine(fixture.Output, "EMPTY.BIN")));
        Assert.Equal(3, Directory.GetFiles(fixture.Output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>A captured catalog can cancel before writing; disc callers never receive cabinet/OMT completion observations.</summary>
    [Fact]
    public async Task RegisteredOperationCancellationAfterCatalogCreatesNoOutput()
    {
        using var fixture = new DiscFixture(0);
        using var cancellation = new CancellationTokenSource();
        var observations = 0;
        var request = new ArchiveExtractionRequest(fixture.Image, fixture.Output,
            catalogOpened: catalog =>
            {
                Assert.Equal(ArchiveExtractionKind.Disc, catalog.Kind);
                Assert.Equal(4, catalog.Entries.Count);
                cancellation.Cancel();
            }, itemWritten: (_, _) => observations++);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExtractArchiveAsync(request, cancellation.Token));
        Assert.Equal(0, observations);
        Assert.False(Directory.Exists(fixture.Output));
    }

    /// <summary>Successful registered disc extraction shares the writer while retaining catalog-only presentation callbacks.</summary>
    [Fact]
    public async Task RegisteredOperationDoesNotPublishDiscItemObservations()
    {
        using var fixture = new DiscFixture(1);
        var catalogs = 0;
        var completions = 0;
        var request = new ArchiveExtractionRequest(fixture.Image, fixture.Output,
            catalogOpened: _ => catalogs++, itemWritten: (_, _) => completions++);

        var count = await AweOperations.ExtractArchiveAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(4, count);
        Assert.Equal(1, catalogs);
        Assert.Equal(0, completions);
        Assert.Equal(fixture.FirstPayload, await File.ReadAllBytesAsync(
            Path.Combine(fixture.Output, "FIRST.BIN"), TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation during a real disc payload read removes the staged file and preserves an existing destination.</summary>
    [Fact]
    public async Task CancellationDuringStagedEntryWriteCleansTemporary()
    {
        using var fixture = new DiscFixture(2);
        using var source = DiscImageArchive.Open(fixture.Image, TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        Directory.CreateDirectory(fixture.Output);
        var destination = Path.Combine(fixture.Output, "FIRST.BIN");
        await File.WriteAllBytesAsync(destination, new byte[] { 99 }, TestContext.Current.CancellationToken);
        var operation = new ArchiveExtractionEntryOperation(fixture.Output,
            (entry, token) => new CancelAfterReadStream(source.OpenEntry(entry, token), cancellation));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operation.ExecuteAsync(source.Entries[1], cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(new byte[] { 99 }, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(fixture.Output, "*", SearchOption.AllDirectories));
    }

    /// <summary>Captures the unchanged portable CLI presentation without retaining global console state.</summary>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }

    /// <summary>Independently encodes a small ISO9660 tree and wraps its sectors without production serialization.</summary>
    private sealed class DiscFixture : IDisposable
    {
        private const int UserDataSize = 2048;
        private readonly ModelExportTestDirectory _directory = new();

        /// <summary>Creates two root directory sectors, one nested directory and independently patterned payloads.</summary>
        internal DiscFixture(int mode, bool duplicateName = false, bool invalidLastExtent = false,
            bool malformedDirectory = false)
        {
            Directory.CreateDirectory(Root);
            Image = Path.Combine(Root, mode == 0 ? "fixture.iso" : "fixture track.bin");
            var cooked = new byte[32 * UserDataSize];
            var pvd = cooked.AsSpan(16 * UserDataSize, UserDataSize);
            pvd[0] = 1;
            "CD001"u8.CopyTo(pvd[1..]);
            pvd[6] = 1;
            Record(20, 4096, true, [0]).CopyTo(pvd[156..]);
            var firstDirectory = cooked.AsSpan(20 * UserDataSize, UserDataSize);
            var position = Append(firstDirectory, 0, Record(20, 4096, true, [0]));
            position = Append(firstDirectory, position, Record(20, 4096, true, [1]));
            position = Append(firstDirectory, position, Record(24, 2048, true, "NEST"u8));
            Append(firstDirectory, position, Record(28, FirstPayload.Length, false, "FIRST.BIN;1"u8));
            var secondDirectory = cooked.AsSpan(21 * UserDataSize, UserDataSize);
            var lastName = duplicateName ? "FIRST.BIN;1" : "LAST.BIN;1";
            position = Append(secondDirectory, 0,
                Record(invalidLastExtent ? 32 : 30, 3, false, Encoding.ASCII.GetBytes(lastName)));
            Append(secondDirectory, position, Record(31, 0, false, "EMPTY.BIN;1"u8));
            var nested = cooked.AsSpan(24 * UserDataSize, UserDataSize);
            position = Append(nested, 0, Record(24, 2048, true, [0]));
            position = Append(nested, position, Record(20, 4096, true, [1]));
            Append(nested, position, Record(27, 9, false, "INNER.BIN;1"u8));
            cooked.AsSpan(27 * UserDataSize, 5 * UserDataSize).Fill(0xEE);
            new byte[] { 31, 32, 33, 34, 35, 36, 37, 38, 39 }.CopyTo(cooked, 27 * UserDataSize);
            FirstPayload.CopyTo(cooked, 28 * UserDataSize);
            new byte[] { 71, 72, 73 }.CopyTo(cooked, 30 * UserDataSize);
            if (malformedDirectory) MakeCrossSectorRecord(firstDirectory);
            File.WriteAllBytes(Image, mode == 0 ? cooked : RawSectors(cooked, mode));
        }

        /// <summary>The fixture's checked unique temporary directory.</summary>
        internal string Root => _directory.Root;
        /// <summary>The source image path owned by this fixture.</summary>
        internal string Image { get; }
        /// <summary>The initially absent extraction directory.</summary>
        internal string Output => Path.Combine(Root, "output");
        /// <summary>A payload crossing one sector boundary with an exact thirteen-byte tail.</summary>
        internal byte[] FirstPayload { get; } = Enumerable.Range(0, 2061).Select(index => (byte)(index * 7)).ToArray();

        /// <summary>Encodes the little- and big-endian fields required by an ISO9660 directory record.</summary>
        private static byte[] Record(int extent, int length, bool directory, ReadOnlySpan<byte> name)
        {
            var bytes = new byte[(33 + name.Length + 1) & ~1];
            bytes[0] = checked((byte)bytes.Length);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), extent);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(6), extent);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), length);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(14), length);
            bytes[25] = directory ? (byte)2 : (byte)0;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), 1);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(30), 1);
            bytes[32] = checked((byte)name.Length);
            name.CopyTo(bytes.AsSpan(33));
            return bytes;
        }

        /// <summary>Appends a record without invoking the production directory parser.</summary>
        private static int Append(Span<byte> sector, int offset, byte[] record)
        {
            record.CopyTo(sector[offset..]);
            return offset + record.Length;
        }

        /// <summary>Places a declared eighty-byte record in the last forty-eight bytes of a directory sector.</summary>
        private static void MakeCrossSectorRecord(Span<byte> sector)
        {
            sector.Clear();
            for (var offset = 0; offset < 2000; offset += 200)
            {
                var filler = Record(31, 0, false, "FILLER;1"u8);
                filler[0] = 200;
                filler.CopyTo(sector[offset..]);
            }
            var invalid = Record(31, 0, false, "CROSS;1"u8);
            invalid[0] = 80;
            invalid.CopyTo(sector[2000..]);
        }

        /// <summary>Adds independent raw sync/header/subheader and error-correction padding around every cooked sector.</summary>
        private static byte[] RawSectors(byte[] cooked, int mode)
        {
            var raw = new byte[cooked.Length / UserDataSize * 2352];
            for (var index = 0; index < cooked.Length / UserDataSize; index++)
            {
                var sector = raw.AsSpan(index * 2352, 2352);
                sector.Fill(0xA7);
                sector[0] = 0;
                sector.Slice(1, 10).Fill(0xFF);
                sector[11] = 0;
                sector[15] = checked((byte)mode);
                cooked.AsSpan(index * UserDataSize, UserDataSize).CopyTo(sector[(mode == 2 ? 24 : 16)..]);
            }
            return raw;
        }

        /// <summary>Removes only the verified owned fixture tree after test streams retire.</summary>
        public void Dispose() => _directory.Dispose();
    }

    /// <summary>Deterministically cancels a staged copy immediately after its first real source read.</summary>
    private sealed class CancelAfterReadStream(Stream inner, CancellationTokenSource cancellation) : Stream
    {
        /// <summary>Reports readability from the owned disc payload stream.</summary>
        public override bool CanRead => inner.CanRead;
        /// <summary>Restricts this copy fixture to forward reads.</summary>
        public override bool CanSeek => false;
        /// <summary>Prevents fixture source mutation.</summary>
        public override bool CanWrite => false;
        /// <summary>Retains the exact disc entry length.</summary>
        public override long Length => inner.Length;
        /// <summary>Exposes the consumed position without allowing repositioning.</summary>
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        /// <summary>Routes array reads through the cancellation-observing span overload.</summary>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        /// <summary>Cancels the copy token immediately after actual source bytes have been consumed.</summary>
        public override int Read(Span<byte> buffer)
        {
            var count = inner.Read(buffer);
            if (count != 0) cancellation.Cancel();
            return count;
        }
        /// <summary>Reproduces the same deterministic read boundary for the staged writer's asynchronous copy.</summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await inner.ReadAsync(buffer, cancellationToken);
            if (count != 0) await cancellation.CancelAsync();
            return count;
        }
        /// <summary>Rejects output-only operations.</summary>
        public override void Flush() => throw new NotSupportedException();
        /// <summary>Rejects repositioning during a cancellation probe.</summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <summary>Rejects source length changes.</summary>
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <summary>Rejects source writes.</summary>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        /// <summary>Retires the owned entry stream without touching its borrowed disc owner.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

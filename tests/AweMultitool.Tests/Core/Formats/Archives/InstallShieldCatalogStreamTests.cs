using System.Buffers.Binary;
using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Archives.InstallShield;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Exercises bounded cabinet metadata reads, exact browser identities and unchanged streamed extraction.</summary>
public sealed class InstallShieldCatalogStreamTests
{
    /// <summary>A sparse header is parsed through partial reads without allocating or reading its unused trailing extent.</summary>
    /// <param name="major">The original version-five, -six or -seven descriptor layout.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void PartialReadsPreserveCatalogAndBoundSparseHeaderAllocation(int major)
    {
        using var fixture = new Fixture(major);
        var bytes = File.ReadAllBytes(fixture.Header);
        using var expected = InstallShieldCabinet.OpenHeader(fixture.Header, bytes);
        using var warmup = new HeaderStream(bytes, 17, 128L * 1024 * 1024);
        using var warmed = InstallShieldCabinet.OpenHeader(fixture.Header, warmup, TestContext.Current.CancellationToken);
        using var stream = new HeaderStream(bytes, 17, 128L * 1024 * 1024);

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var actual = InstallShieldCabinet.OpenHeader(fixture.Header, stream, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"IS{major} sparse header: length={stream.Length}, allocatedBytes={allocated}, bytesRead={stream.BytesRead}.");

        AssertCatalog(actual, major);
        Assert.Equal(expected.Entries.Select(Fields), actual.Entries.Select(Fields));
        Assert.InRange(allocated, 1, 256 * 1024);
        Assert.InRange(stream.MaximumRequest, 1, 1024);
        Assert.InRange(stream.BytesRead, 1, 16 * 1024);
        Assert.Equal(17, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Cancellation both before input and during metadata traversal restores the borrowed cursor without disposal.</summary>
    /// <param name="beforeReading">Whether cancellation precedes the first read rather than interrupting the descriptor.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CancellationRestoresBorrowedHeader(bool beforeReading)
    {
        using var fixture = new Fixture(7);
        using var canceled = new CancellationTokenSource();
        using var stream = new HeaderStream(File.ReadAllBytes(fixture.Header), 9, 4096,
            afterRead: total => { if (total >= 64) canceled.Cancel(); });
        if (beforeReading) canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            InstallShieldCabinet.OpenHeader(fixture.Header, stream, canceled.Token));

        Assert.Equal(9, stream.Position);
        Assert.True(stream.CanRead);
        if (beforeReading) Assert.Equal(0, stream.BytesRead);
        else Assert.InRange(stream.BytesRead, 64, 67);
    }

    /// <summary>Both an unavailable original extent and growth observed after parsing prevent catalog publication.</summary>
    /// <param name="truncate">Whether reads end early or the reported extent grows during admission.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangedExtentRestoresBorrowedHeader(bool truncate)
    {
        using var fixture = new Fixture(5);
        using var stream = new HeaderStream(File.ReadAllBytes(fixture.Header), 3, 4096)
        {
            ReadableLength = truncate ? 3 + 70 : long.MaxValue,
            GrowAfterRead = !truncate
        };

        var error = Record.Exception(() =>
            InstallShieldCabinet.OpenHeader(fixture.Header, stream, TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<IOException>(error);
        Assert.Equal(3, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Invalid table arithmetic and string references retain failure rather than wrapping into valid metadata.</summary>
    /// <param name="major">The source descriptor layout.</param>
    /// <param name="mutation">The independently corrupted field.</param>
    [Theory]
    [InlineData(5, "table")]
    [InlineData(5, "counts")]
    [InlineData(5, "name")]
    [InlineData(7, "table")]
    [InlineData(7, "descriptors")]
    [InlineData(7, "name")]
    public void MalformedMetadataCannotPublishWrappedCatalog(int major, string mutation)
    {
        using var fixture = new Fixture(major);
        var bytes = File.ReadAllBytes(fixture.Header);
        var record = major == 5 ? 0x80 + 3 * 4 : 0x80;
        var offset = mutation switch
        {
            "table" => 0x20 + 0x0C,
            "counts" => 0x20 + 0x1C,
            "descriptors" => 0x20 + 0x2C,
            _ => record + (major == 5 ? 0 : 0x3A)
        };
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), int.MaxValue);
        using var stream = new HeaderStream(bytes, 7, bytes.Length);

        Assert.Throws<InvalidDataException>(() =>
            InstallShieldCabinet.OpenHeader(fixture.Header, stream, TestContext.Current.CancellationToken));

        Assert.Equal(7, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Unsupported versions and obfuscation retain their explicit policy errors on the common stream route.</summary>
    /// <param name="unsupportedVersion">Whether to change the layout version or an original record's flags.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnsupportedPoliciesRemainExplicit(bool unsupportedVersion)
    {
        using var fixture = new Fixture(7);
        var bytes = File.ReadAllBytes(fixture.Header);
        if (unsupportedVersion) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 0x01003000);
        else BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x80), InstallShieldCabinet.FlagObfuscated);
        using var stream = new HeaderStream(bytes, 0, bytes.Length);

        var error = Assert.Throws<NotSupportedException>(() =>
            InstallShieldCabinet.OpenHeader(fixture.Header, stream, TestContext.Current.CancellationToken));

        Assert.Contains(unsupportedVersion ? "major version 3" : "obfuscated", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, stream.Position);
    }

    /// <summary>The real browser hashes the complete padded header while retaining only small buffers and exact record identities.</summary>
    /// <returns>Completion after hashing, original range reads and all owned source handles retire.</returns>
    [Fact]
    public async Task BrowserHashAndOriginalBytesRemainExactWithoutHeaderAllocation()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new Fixture(5);
        await using (var resize = File.OpenWrite(fixture.Header)) resize.SetLength(8L * 1024 * 1024);
        string expectedHash;
        await using (var input = File.OpenRead(fixture.Header))
            expectedHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token));
        await using (var warmup = new InstallShieldAssetSource(fixture.Header, token))
            Assert.Equal(5, warmup.MajorVersion);

        var before = GC.GetAllocatedBytesForCurrentThread();
        await using var source = Assert.IsType<InstallShieldAssetSource>(ArchiveAssetSources.Open(fixture.Header, token));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Browser padded header: length={8L * 1024 * 1024}, allocatedBytes={allocated}.");

        Assert.Equal(expectedHash, source.HeaderSha256);
        Assert.EndsWith("#sha256=" + expectedHash, source.Id, StringComparison.Ordinal);
        Assert.InRange(allocated, 1, 512 * 1024);
        Assert.Equal(["records/00000000", "records/00000001", "records/00000002"], source.Catalog.Select(entry => entry.Reference.Path));
        for (var index = 0; index < source.Catalog.Count; index++)
        {
            await using var input = await source.OpenReadAsync(source.Catalog[index].Reference, token);
            using var output = new MemoryStream();
            await input.CopyToAsync(output, token);
            Assert.Equal(Fixture.Payloads[index], output.ToArray());
        }
        using var exclusiveHeader = File.Open(fixture.Header, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(8L * 1024 * 1024, exclusiveHeader.Length);
    }

    /// <summary>Both public admission routes honor cancellation and failed admission leaves no source lock or destination.</summary>
    /// <returns>Completion after the executable extraction operation observes the same canceled request.</returns>
    [Fact]
    public async Task ActiveAdmissionAndExtractionPropagateCancellation()
    {
        using var fixture = new Fixture(7);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ArchiveAssetSources.Open(fixture.Header, canceled.Token));
        Assert.Throws<OperationCanceledException>(() => new InstallShieldAssetSource(fixture.Header, canceled.Token));
        Assert.Throws<OperationCanceledException>(() => InstallShieldCabinet.Open(fixture.Header, canceled.Token));
        var output = Path.Combine(fixture.Root, "canceled");
        await Assert.ThrowsAsync<OperationCanceledException>(() => new ArchiveExtractionOperation()
            .ExecuteAsync(new ArchiveExtractionRequest(fixture.Header, output), canceled.Token));
        Assert.False(Directory.Exists(output));
        using var exclusiveHeader = File.Open(fixture.Header, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusiveHeader.CanWrite);
    }

    /// <summary>CLI preparation parses a padded header and preserves ordered duplicate overwrite and exact successful payloads.</summary>
    /// <param name="major">The supported original layout.</param>
    /// <returns>Completion after all original-order outputs and source handles retire.</returns>
    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public async Task ExtractionRetainsOriginalOrderAndBytes(int major)
    {
        using var fixture = new Fixture(major);
        await using (var resize = File.OpenWrite(fixture.Header)) resize.SetLength(32L * 1024 * 1024);
        var output = Path.Combine(fixture.Root, "export");
        List<string> written = [];
        var request = new ArchiveExtractionRequest(fixture.Header, output,
            catalogOpened: catalog => Assert.Equal(3, catalog.Entries.Count),
            itemWritten: (entry, _) => written.Add(entry.FullName));

        Assert.Equal(3, await new ArchiveExtractionOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(Fixture.Names, written);
        Assert.Equal(Fixture.Payloads[1], await File.ReadAllBytesAsync(Path.Combine(output, "nested", "voice.wav"), TestContext.Current.CancellationToken));
        Assert.Empty(await File.ReadAllBytesAsync(Path.Combine(output, "empty"), TestContext.Current.CancellationToken));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Checks independent original metadata, not just agreement between two calls to the parser.</summary>
    private static void AssertCatalog(InstallShieldCabinet cabinet, int major)
    {
        Assert.Equal(major, cabinet.MajorVersion);
        Assert.Equal(Fixture.Names, cabinet.Entries.Select(entry => entry.Name));
        Assert.Equal([3L, 4L, 0L], cabinet.Entries.Select(entry => entry.Size));
        Assert.Equal([0L, 3L, 7L], cabinet.Entries.Select(entry => entry.Offset));
        Assert.All(cabinet.Entries, entry => { Assert.False(entry.IsCompressed); Assert.Equal(1, entry.Volume); Assert.Empty(entry.Directory); });
    }

    /// <summary>Retains every parsed descriptor field when comparing the legacy span API and streamed path.</summary>
    private static (string, string, long, long, long, bool, int, int) Fields(ArchiveEntry entry) =>
        (entry.Name, entry.Directory, entry.Size, entry.CompressedSize, entry.Offset, entry.IsCompressed, entry.Volume, entry.Id);

    /// <summary>Reuses independently authored cabinet fixtures, changing only the documented version word for IS6.</summary>
    private sealed class Fixture : IDisposable
    {
        internal static readonly string[] Names = ["nested/voice.wav", "nested/voice.wav", "empty"];
        internal static readonly byte[][] Payloads = [[11, 22, 33], [44, 55, 66, 77], []];
        private readonly IDisposable _owner;
        internal Fixture(int major)
        {
            if (major == 5)
            {
                var source = new CabinetFixture(Names.Select((name, index) => (name, Payloads[index], false)).ToArray());
                _owner = source; Root = source.Root; Header = source.Header;
            }
            else
            {
                var source = new Is7CabinetExportFixture(Names.Select((name, index) => (name, Payloads[index], (ulong)Payloads[index].Length)).ToArray());
                _owner = source; Root = source.Root; Header = source.Header;
                if (major == 6)
                {
                    using var header = File.OpenWrite(Header);
                    header.Position = 4;
                    Span<byte> version = stackalloc byte[4];
                    BinaryPrimitives.WriteUInt32LittleEndian(version, 0x01006000);
                    header.Write(version);
                }
            }
        }
        internal string Root { get; }
        internal string Header { get; }
        public void Dispose() => _owner.Dispose();
    }

    /// <summary>Supplies a huge virtual zero tail and three-byte reads without allocating a matching input buffer.</summary>
    private sealed class HeaderStream(byte[] bytes, int origin, long headerLength, Action<long>? afterRead = null) : Stream
    {
        private long _length = checked(origin + headerLength);
        private bool _disposed;
        internal long BytesRead { get; private set; }
        internal int MaximumRequest { get; private set; }
        internal long ReadableLength { get; init; } = long.MaxValue;
        internal bool GrowAfterRead { get; init; }
        public override bool CanRead => !_disposed;
        public override bool CanSeek => !_disposed;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get; set; } = origin;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            MaximumRequest = Math.Max(MaximumRequest, buffer.Length);
            var count = (int)Math.Min(Math.Min(buffer.Length, 3), Math.Max(0, Math.Min(Length, ReadableLength) - Position));
            var target = buffer[..count];
            target.Clear();
            var relative = Position - origin;
            if (relative >= 0 && relative < bytes.Length)
                bytes.AsSpan((int)relative, (int)Math.Min(count, bytes.Length - relative)).CopyTo(target);
            Position += count;
            BytesRead += count;
            if (GrowAfterRead && BytesRead == count) _length++;
            afterRead?.Invoke(BytesRead);
            return count;
        }
        protected override void Dispose(bool disposing) { _disposed = true; base.Dispose(disposing); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

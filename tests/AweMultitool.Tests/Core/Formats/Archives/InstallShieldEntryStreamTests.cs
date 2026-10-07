using System.Buffers.Binary;
using System.IO.Compression;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Archives.InstallShield;
using AweMultitool.Tests.Core.Browsing;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Checks independently owned cabinet ranges, bounded block decoding, and exact completion.</summary>
public sealed class InstallShieldEntryStreamTests
{
    /// <summary>Interleaved streams never share a volume cursor and remain readable after catalog retirement.</summary>
    [Fact]
    public async Task EntryStreamsAreIndependentAndSurviveCatalogDisposal()
    {
        var first = Payload(130000, 7);
        var second = Payload(90000, 13);
        using var fixture = new CabinetFixture(("same", first, true), ("same", second, false));
        using var cabinet = InstallShieldCabinet.Open(fixture.Header, TestContext.Current.CancellationToken);
        Assert.Equal(first, cabinet.ReadEntry(cabinet.Entries[0]));
        await using var left = cabinet.OpenEntry(cabinet.Entries[0], TestContext.Current.CancellationToken);
        await using var right = cabinet.OpenEntry(cabinet.Entries[1], TestContext.Current.CancellationToken);
        Assert.False(left.CanSeek);
        Assert.Equal(first.Length, left.Length);
        var actualFirst = new byte[first.Length];
        var actualSecond = new byte[second.Length];
        await left.ReadExactlyAsync(actualFirst.AsMemory(0, 19), TestContext.Current.CancellationToken);
        right.ReadExactly(actualSecond.AsSpan(0, 23));
        cabinet.Dispose();
        Assert.Throws<ObjectDisposedException>(() => cabinet.OpenEntry(cabinet.Entries[0], TestContext.Current.CancellationToken));
        await right.ReadExactlyAsync(actualSecond.AsMemory(23), TestContext.Current.CancellationToken);
        left.ReadExactly(actualFirst.AsSpan(19));
        Assert.Equal(first, actualFirst);
        Assert.Equal(second, actualSecond);
        Assert.Equal(-1, left.ReadByte());
        Assert.Equal(0, await right.ReadAsync(new byte[1], TestContext.Current.CancellationToken));
    }

    /// <summary>A one-byte decoded read loads only the first compressed block; partial disposal never drains the rest.</summary>
#pragma warning disable S6966 // This theory deliberately exercises both read paths and synchronous disposal before asynchronous cleanup.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlockStagingIsBoundedAndPartialDisposalDoesNotDrain(bool asynchronous)
    {
        var block = Payload(65536, 3);
        var chain = Chain(block, block, block, block);
        var stored = new InstallShieldReadProbeStream(chain);
        var entry = new InstallShieldEntryStream(stored, true, block.Length * 4L, "bounded",
            cancellationToken: TestContext.Current.CancellationToken);
        try
        {
            var pixel = new byte[1];
            var read = asynchronous
                ? await entry.ReadAsync(pixel, TestContext.Current.CancellationToken)
                : entry.Read(pixel);
            Assert.Equal(1, read);
            Assert.Equal(block[0], pixel[0]);
            Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(chain) + 2, stored.BytesRead);
            Assert.InRange(stored.MaximumRequest, 1, ushort.MaxValue);
            var consumed = stored.BytesRead;
            entry.Dispose();
            Assert.True(stored.Disposed);
            Assert.Equal(consumed, stored.BytesRead);
            Assert.Throws<ObjectDisposedException>(() => entry.ReadByte());
        }
        finally { await entry.DisposeAsync(); }
    }
#pragma warning restore S6966

    /// <summary>All independent block windows are decoded and their caller-visible chunk size remains bounded.</summary>
    [Fact]
    public async Task MultiBlockAsyncOutputMatchesLegacyCodec()
    {
        var first = Payload(100000, 11);
        var second = Payload(70000, 19);
        var chain = Chain(first, second);
        using var stored = new InstallShieldReadProbeStream(chain);
        await using var entry = new InstallShieldEntryStream(stored, true, first.Length + second.Length, "multiple",
            cancellationToken: TestContext.Current.CancellationToken);
        using var output = new MemoryStream();
        await entry.CopyToAsync(output, 131072, TestContext.Current.CancellationToken);
        var actual = output.ToArray();
        Assert.Equal(first, actual[..first.Length]);
        Assert.Equal(second, actual[first.Length..]);
        Assert.Equal(actual, InstallShieldCabinet.InflateBlockChain(chain, actual.Length, "legacy"));
        Assert.InRange(stored.MaximumRequest, 1, ushort.MaxValue);
    }

    /// <summary>Overrun and malformed tails fail before the read supplying the descriptor's final bytes succeeds.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FinalReadValidatesOverrunAndMalformedTail(bool asynchronous, bool tail)
    {
        var bytes = "abc"u8.ToArray();
        var valid = Chain(bytes);
        var chain = tail ? valid.Concat(new byte[] { 1 }).ToArray() : valid;
        var length = tail ? bytes.Length : bytes.Length - 1;
        await using var entry = new InstallShieldEntryStream(new MemoryStream(chain, writable: false), true, length, "invalid",
            cancellationToken: TestContext.Current.CancellationToken);
        var result = new byte[length];
        if (asynchronous)
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await entry.ReadExactlyAsync(result, TestContext.Current.CancellationToken));
        else Assert.Throws<InvalidDataException>(() => entry.ReadExactly(result));
    }

    /// <summary>Missing block bytes and short decoded chains are rejected instead of returning truncated success.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TruncatedChainsFailExplicitly(bool storedTruncated)
    {
        var bytes = "abc"u8.ToArray();
        var chain = Chain(bytes);
        if (storedTruncated) chain = chain[..^1];
        await using var entry = new InstallShieldEntryStream(new MemoryStream(chain, writable: false), true,
            bytes.Length + (storedTruncated ? 0 : 1), "truncated", cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => entry.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken));
    }

    /// <summary>The entry token remains effective after opening, and each asynchronous read also respects its own token.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationStopsAlreadyOpenedEntries(bool compressed)
    {
        using var fixture = new CabinetFixture(("cancel", Payload(1000, 3), compressed));
        using var cabinet = InstallShieldCabinet.Open(fixture.Header, TestContext.Current.CancellationToken);
        using var canceled = new CancellationTokenSource();
        await using var entry = cabinet.OpenEntry(cabinet.Entries[0], canceled.Token);
        Assert.NotEqual(-1, entry.ReadByte());
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => entry.ReadByte());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await entry.ReadExactlyAsync(new byte[1], TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => cabinet.OpenEntry(cabinet.Entries[0], canceled.Token));
        await using var independent = cabinet.OpenEntry(cabinet.Entries[0], TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await independent.ReadExactlyAsync(new byte[1], canceled.Token));
    }

    /// <summary>The streaming route retains the existing unsupported cross-volume error before reading any data.</summary>
    [Fact]
    public void CrossVolumeAndNegativeDescriptorsAreRejectedAtAdmission()
    {
        using var fixture = new CabinetFixture(("range", [1, 2], false));
        using var cabinet = InstallShieldCabinet.Open(fixture.Header, TestContext.Current.CancellationToken);
        Assert.Throws<NotSupportedException>(() => cabinet.OpenEntry(new ArchiveEntry { Name = "range", Size = 3 },
            TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => cabinet.OpenEntry(new ArchiveEntry { Name = "range", Size = -1 },
            TestContext.Current.CancellationToken));
    }

    /// <summary>A snapshot mutation discovered after stream admission invalidates completion, including ReadExactly callers.</summary>
    [Fact]
    public async Task SnapshotStampIsCheckedBeforeFinalReadReturns()
    {
        using var fixture = new CabinetFixture(("stamp", "abc"u8.ToArray(), true));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        await using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken);
        Assert.Equal((int)'a', stream.ReadByte());
        File.SetLastWriteTimeUtc(fixture.Header, File.GetLastWriteTimeUtc(fixture.Header).AddSeconds(5));
        await Assert.ThrowsAsync<IOException>(async () =>
            await stream.ReadExactlyAsync(new byte[2], TestContext.Current.CancellationToken));
    }

    /// <summary>Creates deterministic compressible bytes without relying on a private corpus.</summary>
    private static byte[] Payload(int length, int stride) =>
        Enumerable.Range(0, length).Select(index => (byte)(index * stride)).ToArray();

    /// <summary>Independently writes the format's ushort length and raw-DEFLATE member for every supplied block.</summary>
    private static byte[] Chain(params byte[][] blocks)
    {
        using var chain = new MemoryStream();
        Span<byte> length = stackalloc byte[2];
        foreach (var bytes in blocks)
        {
            using var block = new MemoryStream();
            using (var compressor = new DeflateStream(block, CompressionLevel.Optimal, leaveOpen: true)) compressor.Write(bytes);
            var payload = block.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(length, checked((ushort)payload.Length));
            chain.Write(length);
            chain.Write(payload);
        }
        return chain.ToArray();
    }
}

using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Archives;
using AweMultitool.Tests.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks bounded canvas catalog reads, borrowed ownership and independently encoded metadata.</summary>
public sealed class CanvasCatalogStreamTests(TestPaths paths)
{
    /// <summary>Directory metadata skips a gigabyte gap and pixel bodies while preserving repeated names and malformed entries.</summary>
    [Fact]
    public void SparseLiveCatalogRetainsOccurrenceIdentityWithoutReadingPixelsOrGaps()
    {
        var canvas = StreamingOmtCarverFixture.Canvas([]);
        var container = CanvasContainer([(32, canvas, true), (160, canvas, true), (288, "bad!"u8.ToArray(), true)]);
        var expected = CanvasCatalog.ReadLive("images.omt", container);
        var oldDirectory = BinaryPrimitives.ReadInt32BigEndian(container.AsSpan(4));
        const int directory = 1 << 30;
        const int origin = StreamingOmtCarverFixture.Origin;
        var header = container[..8];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), directory);
        var directoryBytes = container[oldDirectory..];
        using var source = new GuardedWaveMetadataStream(origin + directory + directoryBytes.Length,
            (origin, header), (origin + 32, canvas[..30]), (origin + 160, canvas[..30]),
            (origin + 288, "bad!"u8.ToArray()), (origin + directory, directoryBytes))
        { Position = origin };

        var actual = CanvasCatalog.ReadLive("images.omt", source, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(["a_1", "a_2", "a_3"], actual.Select(item => item.Name));
        Assert.Equal([1, 2, 3], actual.Select(item => item.ChunkId));
        Assert.Equal([32, 160, 288], actual.Select(item => item.Offset));
        Assert.Equal(16, actual[0].Info!.Width);
        Assert.Null(actual[2].Info);
        Assert.Equal(origin, source.Position);
        Assert.True(source.CanRead);
        Assert.InRange(source.BytesRead, 1L, 200L);
        Assert.InRange(source.LargestRead, 1, 8);
    }

    /// <summary>Palette counts and declared extents are metadata; even a huge palette must not allocate or read its colors.</summary>
    /// <param name="entryCount">The independently declared number of RGB entries.</param>
    /// <param name="inverseCube">Whether the palette carries an unused inverse-lookup cube.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(100000000, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(100000000, true)]
    public void HeaderProbeSkipsPaletteColorsAndLegacyTransparencyLookup(int entryCount, bool inverseCube)
    {
        var prefix = PaletteHeader(entryCount, inverseCube);
        var bufferOffset = prefix.Length + entryCount * 6L + (inverseCube ? 4096 : 0);
        const int origin = StreamingOmtCarverFixture.Origin;
        using var source = new GuardedWaveMetadataStream(origin + bufferOffset + 4,
            (origin, prefix), (origin + bufferOffset, new byte[4]))
        { Position = origin };
        var before = GC.GetAllocatedBytesForCurrentThread();

        var valid = OmCvDecoder.TryReadInfo(source, out var info, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(valid);
        Assert.Equal(2, info.Width);
        Assert.Equal(1, info.Height);
        Assert.Equal(8, info.Depth);
        Assert.Equal(TransparencyKind.ColorKey, info.Transparency);
        Assert.Equal(new OmtCanvasInfo(2, 0, 1, inverseCube ? "OPa2" : "OmPa", entryCount), info.Omt);
        Assert.InRange(allocated, 0L, 65536L);
        Assert.InRange(source.BytesRead, 1L, 64L);
        Assert.Equal(origin, source.Position);
        Assert.True(source.CanRead);
    }

    /// <summary>Malformed palette counts and declared pixel extents still produce absent metadata rather than partial facts.</summary>
    /// <param name="fault">Selects a negative count, missing palette entry, missing inverse cube or truncated buffer-size field.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void HeaderProbeRejectsMalformedPaletteAndBufferExtents(int fault)
    {
        var prefix = PaletteHeader(fault == 0 ? -1 : 2, fault == 2);
        var bytes = new byte[prefix.Length + (fault == 1 ? 0 : 12) + (fault == 3 ? 3 : 4)];
        prefix.CopyTo(bytes, 0);
        using var source = new StreamingOmtCarverStream(bytes, readLimit: 2);

        Assert.False(OmCvDecoder.TryReadInfo(bytes, out _));
        Assert.False(OmCvDecoder.TryReadInfo(source, out _, TestContext.Current.CancellationToken));

        Assert.Equal(StreamingOmtCarverFixture.Origin, source.Position);
        Assert.True(source.CanRead);
    }

    /// <summary>Recovery preserves mixed-asset skip boundaries and live duplicate flags through partial reads.</summary>
    [Fact]
    public void RecoveryMatchesSpanAndRetainsDuplicateCanvasIdentity()
    {
        var nestedWave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var canvas = StreamingOmtCarverFixture.Canvas(nestedWave);
        var container = CanvasContainer([(32, canvas, true), (200, canvas, false)]);
        var expected = CanvasCatalog.Recover("images.omt", container);
        using var source = new StreamingOmtCarverStream(container, readLimit: 3);

        var actual = CanvasCatalog.Recover("images.omt", source, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        var recovered = Assert.Single(actual);
        Assert.Equal(CanvasOrigin.Recovered, recovered.Origin);
        Assert.Equal("canvas_000000c8", recovered.Name);
        Assert.Equal(200, recovered.Offset);
        Assert.Equal(canvas.Length, recovered.Length);
        Assert.True(recovered.IsDuplicateOfLiveChunk);
        Assert.Equal(16, recovered.Info!.Width);
        Assert.Equal(StreamingOmtCarverFixture.Origin, source.Position);
        Assert.True(source.CanRead);
        Assert.InRange(source.MaximumRequestedLength, 1, 65536);
    }

    /// <summary>Cancellation in catalog reads and recovery propagates while restoring the borrowed origin.</summary>
    /// <param name="recover">Whether the mixed-asset recovery path is exercised.</param>
    /// <param name="beforeRead">Whether cancellation precedes the first byte or occurs between partial reads.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CatalogCancellationRestoresOrigin(bool recover, bool beforeRead)
    {
        var canvas = StreamingOmtCarverFixture.Canvas([]);
        using var canceled = new CancellationTokenSource();
        using var source = new StreamingOmtCarverStream(CanvasContainer([(32, canvas, true), (200, canvas, false)]))
        {
            AfterRead = beforeRead ? null : _ => canceled.Cancel()
        };
        if (beforeRead) canceled.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (recover) CanvasCatalog.Recover("cancel.omt", source, canceled.Token);
            else CanvasCatalog.ReadLive("cancel.omt", source, canceled.Token);
        });

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(StreamingOmtCarverFixture.Origin, source.Position);
        Assert.True(source.CanRead);
        if (beforeRead) Assert.Equal(0, source.BytesRead);
    }

    /// <summary>Header probing never converts canceled metadata reads into a malformed-canvas result.</summary>
    [Fact]
    public void HeaderProbePropagatesMidReadCancellation()
    {
        using var canceled = new CancellationTokenSource();
        using var source = new StreamingOmtCarverStream(StreamingOmtCarverFixture.Canvas([]), readLimit: 2)
        {
            AfterRead = _ => canceled.Cancel()
        };

        Assert.ThrowsAny<OperationCanceledException>(() => OmCvDecoder.TryReadInfo(source, out _, canceled.Token));

        Assert.Equal(StreamingOmtCarverFixture.Origin, source.Position);
        Assert.True(source.CanRead);
    }

    /// <summary>A malformed directory remains a failure and leaves the caller's stream available at its initial position.</summary>
    [Fact]
    public void MalformedDirectoryRestoresOrigin()
    {
        var container = CanvasContainer([(32, StreamingOmtCarverFixture.Canvas([]), true)]);
        BinaryPrimitives.WriteInt32BigEndian(container.AsSpan(4), container.Length + 100);
        using var source = new StreamingOmtCarverStream(container);

        Assert.Throws<InvalidDataException>(() => CanvasCatalog.ReadLive("bad.omt", source, TestContext.Current.CancellationToken));

        Assert.Equal(StreamingOmtCarverFixture.Origin, source.Position);
        Assert.True(source.CanRead);
    }

    /// <summary>Actual catalog references match between the preserved span API and bounded production stream API.</summary>
    [CorpusFact]
    public void InstalledCanvasCatalogMatchesSpanMetadata()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");
        var count = 0;
        foreach (var path in paths.OmtFiles)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            if (!OmtFile.IsOmt(path)) continue;
            var expected = CanvasCatalog.ReadLive(path, File.ReadAllBytes(path));
            using var source = File.OpenRead(path);
            var actual = CanvasCatalog.ReadLive(path, source, TestContext.Current.CancellationToken);
            Assert.Equal(expected, actual);
            Assert.Equal(0, source.Position);
            count += actual.Count;
        }
        Assert.Equal(1614, count);
    }

    /// <summary>Converts independently encoded live directory entries to canvas entries without changing chunk bytes.</summary>
    /// <param name="chunks">Explicit payload extents and live-versus-recovered status.</param>
    /// <returns>A version-two OMT with the specified canvas directory.</returns>
    private static byte[] CanvasContainer((int Offset, byte[] Bytes, bool Live)[] chunks)
    {
        var bytes = StreamingOmtCarverFixture.Container(chunks);
        if (chunks.Any(static chunk => chunk.Live))
        {
            var directory = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4));
            "Canv"u8.CopyTo(bytes.AsSpan(directory + 4));
        }
        return bytes;
    }

    /// <summary>Encodes only a version-zero header and palette count; callers choose whether color/body bytes exist.</summary>
    /// <param name="entryCount">The exact signed bits stored in the palette's unsigned count field.</param>
    /// <param name="inverseCube">Whether to declare the OPa2 inverse-lookup block.</param>
    /// <returns>The fixed 41-byte prefix preceding palette colors.</returns>
    private static byte[] PaletteHeader(int entryCount, bool inverseCube)
    {
        var bytes = new byte[41];
        "OmMC"u8.CopyTo(bytes);
        "OmGW"u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(16), 8);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(20), 2);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(22), 1);
        bytes.AsSpan(24, 6).Fill(0xff);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(30), 1);
        (inverseCube ? "OPa2"u8 : "OmPa"u8).CopyTo(bytes.AsSpan(32));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(37), entryCount);
        return bytes;
    }
}

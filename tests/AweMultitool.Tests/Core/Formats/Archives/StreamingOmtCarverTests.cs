using System.Buffers.Binary;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Checks recovery boundaries, catalog identity and borrowed stream lifetime against independent OMT fixtures.</summary>
public sealed class StreamingOmtCarverTests(TestPaths paths)
{
    /// <summary>Valid canvas, shape and audio bodies hide nested RIFFs while the following candidates remain discoverable.</summary>
    [Fact]
    public void MixedAssetsRetainConsumedExtentsAndAudioCatalogIdentity()
    {
        var nested = StreamingOmtCarverFixture.Wave([0, 1, 2, 3, 4, 5, 6, 7]);
        var canvas = StreamingOmtCarverFixture.Canvas(nested);
        var shape = StreamingOmtCarverFixture.Shape(nested);
        var containingWave = StreamingOmtCarverFixture.Wave(nested);
        var shapeOffset = 8 + canvas.Length + 19;
        var waveOffset = shapeOffset + shape.Length + 19;
        var lastOffset = waveOffset + containingWave.Length + 19;
        var bytes = StreamingOmtCarverFixture.Container(
            [(8, canvas, false), (shapeOffset, shape, false), (waveOffset, containingWave, false), (lastOffset, nested, false)]);
        using var stream = new StreamingOmtCarverStream(bytes, readLimit: 3);

        var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);

        Assert.Equal([CarvedKind.Canvas, CarvedKind.Shape, CarvedKind.Wave, CarvedKind.Wave], carved.Select(item => item.Kind));
        Assert.Equal([8, shapeOffset, waveOffset, lastOffset], carved.Select(item => item.Offset));
        Assert.Equal([canvas.Length, shape.Length, containingWave.Length, nested.Length], carved.Select(item => item.Length));
        Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
        AssertBorrowed(stream);

        var recovered = AudioCatalog.Recover("voices.omt", stream, TestContext.Current.CancellationToken);

        Assert.Equal(AudioCatalog.Recover("voices.omt", bytes).ToArray(), recovered.ToArray());
        Assert.Equal([waveOffset, lastOffset], recovered.Select(item => item.Offset));
        Assert.All(recovered, item =>
        {
            Assert.Equal(AudioOrigin.Recovered, item.Origin);
            Assert.Equal("voices.omt", item.SourcePath);
            Assert.Equal(-1, item.ChunkId);
            Assert.NotNull(item.Info);
        });
        AssertBorrowed(stream);
    }

    /// <summary>Magic and RIFF type bytes remain visible when they straddle a 64 KiB scan boundary.</summary>
    /// <param name="boundaryDelta">The candidate's displacement from the first bounded scan boundary.</param>
    [Theory]
    [InlineData(-11)]
    [InlineData(-3)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void CandidateAcrossScanBoundaryIsRecoveredOnce(int boundaryDelta)
    {
        var offset = 8 + 65536 + boundaryDelta;
        var wave = StreamingOmtCarverFixture.Wave([2, 4, 6, 8]);
        var bytes = StreamingOmtCarverFixture.Container([(offset, wave, false)]);
        using var stream = new StreamingOmtCarverStream(bytes, readLimit: 4093);

        var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);

        var asset = Assert.Single(carved);
        Assert.Equal(offset, asset.Offset);
        Assert.Equal(wave.Length, asset.Length);
        Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
        AssertBorrowed(stream);
        Assert.InRange(stream.MaximumRequestedLength, 1, 65536);
    }

    /// <summary>Hashing and uniform-byte detection include bytes beyond multiple scan buffers and retain distinct flags.</summary>
    [Fact]
    public void LongDuplicateAndSilentSamplesRetainExactClassifications()
    {
        var samples = new byte[131074];
        Array.Fill(samples, (byte)0x80);
        var silent = StreamingOmtCarverFixture.Wave(samples);
        samples[^1] = 0x81;
        var duplicate = StreamingOmtCarverFixture.Wave(samples);
        samples[^1] = 0x82;
        var unique = StreamingOmtCarverFixture.Wave(samples);
        var liveOffset = 8;
        var duplicateOffset = liveOffset + duplicate.Length + 19;
        var uniqueOffset = duplicateOffset + duplicate.Length + 19;
        var silentOffset = uniqueOffset + unique.Length + 19;
        var bytes = StreamingOmtCarverFixture.Container(
            [(liveOffset, duplicate, true), (duplicateOffset, duplicate, false),
             (uniqueOffset, unique, false), (silentOffset, silent, false)]);
        using var stream = new StreamingOmtCarverStream(bytes, readLimit: 8191);

        var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);

        Assert.Equal([duplicateOffset, uniqueOffset, silentOffset], carved.Select(item => item.Offset));
        Assert.Equal([true, false, false], carved.Select(item => item.IsDuplicate));
        Assert.Equal([false, false, true], carved.Select(item => item.IsSilent));
        Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
        AssertBorrowed(stream);
        var recovered = AudioCatalog.Recover("long.omt", stream, TestContext.Current.CancellationToken);
        Assert.Equal(AudioCatalog.Recover("long.omt", bytes).ToArray(), recovered.ToArray());
        AssertBorrowed(stream);
    }

    /// <summary>A recorded free block partially overlapping a gap preserves the existing repeated occurrences and origin labels.</summary>
    [Fact]
    public void PartiallyOverlappingFreeRangePreservesExistingOccurrences()
    {
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var bytes = StreamingOmtCarverFixture.Container([(8, wave, true), (128, wave, false)], [(32, 176)]);
        using var stream = new StreamingOmtCarverStream(bytes);

        var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);

        Assert.Equal(2, carved.Count);
        Assert.All(carved, item => Assert.Equal(128, item.Offset));
        Assert.Contains(carved, item => item.Origin == CarvedOrigin.FreeBlock);
        Assert.Contains(carved, item => item.Origin == CarvedOrigin.UnreferencedGap);
        Assert.All(carved, item => Assert.True(item.IsDuplicate));
        Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
        AssertBorrowed(stream);
    }

    /// <summary>Malformed RIFF lengths are rejected without hiding the next complete candidate.</summary>
    [Fact]
    public void MalformedCandidateDoesNotHideFollowingSound()
    {
        var malformed = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(4), int.MaxValue);
        var valid = StreamingOmtCarverFixture.Wave([5, 6, 7, 8]);
        var bytes = StreamingOmtCarverFixture.Container([(8, malformed, false), (128, valid, false)]);
        using var stream = new StreamingOmtCarverStream(bytes);

        var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);

        Assert.Equal(128, Assert.Single(carved).Offset);
        Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
        AssertBorrowed(stream);
    }

    /// <summary>The established unsupported-shape exception is preserved without retaining the borrowed source cursor.</summary>
    [Fact]
    public void UnsupportedShapeFailureRestoresIncomingPosition()
    {
        var shape = StreamingOmtCarverFixture.Shape([], version: 3);
        var bytes = StreamingOmtCarverFixture.Container([(8, shape, false)]);
        using var stream = new StreamingOmtCarverStream(bytes);
        var expected = Assert.Throws<NotSupportedException>(() => OmtCarver.Carve(bytes));

        var actual = Assert.Throws<NotSupportedException>(() => OmtCarver.Carve(stream, TestContext.Current.CancellationToken));

        Assert.Equal(expected.Message, actual.Message);
        AssertBorrowed(stream);
    }

    /// <summary>I/O failure during candidate scanning propagates through both public entry points without closing their input.</summary>
    /// <param name="catalog">Whether the audio catalog rather than the raw carver owns the recovery call.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadFailureRestoresIncomingPosition(bool catalog)
    {
        var bytes = StreamingOmtCarverFixture.Container([(8, StreamingOmtCarverFixture.Wave([1, 2, 3, 4]), false)]);
        var directory = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4));
        using var stream = new StreamingOmtCarverStream(bytes)
        {
            BeforeRead = position =>
            {
                if (position >= StreamingOmtCarverFixture.Origin + 8 && position < StreamingOmtCarverFixture.Origin + directory)
                    throw new IOException("Injected recovery read failure.");
            }
        };

        var error = Assert.Throws<IOException>(() => Recover(stream, catalog, TestContext.Current.CancellationToken));

        Assert.Equal("Injected recovery read failure.", error.Message);
        AssertBorrowed(stream);
    }

    /// <summary>Cancellation during scanning or a later live-payload hash cannot publish partially recovered results.</summary>
    /// <param name="duringHash">Whether cancellation is triggered only by the live body's later duplicate-hash pass.</param>
    /// <param name="catalog">Whether the audio catalog wraps the carver.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MidReadCancellationRestoresIncomingPosition(bool duringHash, bool catalog)
    {
        var wave = StreamingOmtCarverFixture.Wave(new byte[131074]);
        var recoveredOffset = 8 + wave.Length + 19;
        var bytes = StreamingOmtCarverFixture.Container([(8, wave, true), (recoveredOffset, wave, false)]);
        var firstOffset = duringHash ? 8 : recoveredOffset;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var stream = new StreamingOmtCarverStream(bytes, readLimit: 4093)
        {
            AfterRead = position =>
            {
                if (position >= StreamingOmtCarverFixture.Origin + firstOffset &&
                    position < StreamingOmtCarverFixture.Origin + firstOffset + wave.Length)
                    cancellation.Cancel();
            }
        };

        var error = Assert.ThrowsAny<OperationCanceledException>(() => Recover(stream, catalog, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        AssertBorrowed(stream);
        Assert.True(stream.BytesRead > 0);
    }

    /// <summary>Already canceled recovery performs no input reads and retains the caller's stream position.</summary>
    [Fact]
    public void PreCanceledRecoveryDoesNotReadInput()
    {
        var bytes = StreamingOmtCarverFixture.Container([(8, StreamingOmtCarverFixture.Wave([1, 2, 3, 4]), false)]);
        using var stream = new StreamingOmtCarverStream(bytes);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => AudioCatalog.Recover("canceled.omt", stream, cancellation.Token));

        Assert.Equal(0, stream.BytesRead);
        AssertBorrowed(stream);
    }

    /// <summary>Explicit corpus validation compares every recovered field and catalog occurrence without copying source fixtures.</summary>
    [CorpusFact]
    public void CorpusStreamAndSpanRecoveryAgree()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");
        var recoveredCount = 0;
        foreach (var path in paths.OmtFiles)
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = File.OpenRead(path);
            var carved = OmtCarver.Carve(stream, TestContext.Current.CancellationToken);
            Assert.Equal(OmtCarver.Carve(bytes).ToArray(), carved.ToArray());
            Assert.Equal(AudioCatalog.Recover(path, bytes).ToArray(),
                AudioCatalog.Recover(path, stream, TestContext.Current.CancellationToken).ToArray());
            Assert.Equal(0, stream.Position);
            Assert.True(stream.CanRead);
            recoveredCount += carved.Count;
        }
        Assert.True(recoveredCount > 0, "The corpus did not contain any recovered assets.");
    }

    /// <summary>Exercises either public recovery entry point with exactly the same cancellation and lifetime inputs.</summary>
    private static void Recover(Stream stream, bool catalog, CancellationToken cancellationToken)
    {
        if (catalog) _ = AudioCatalog.Recover("interrupted.omt", stream, cancellationToken);
        else _ = OmtCarver.Carve(stream, cancellationToken);
    }

    /// <summary>Checks that a successful or failed operation restored and did not dispose the borrowed source.</summary>
    private static void AssertBorrowed(Stream stream)
    {
        Assert.Equal(StreamingOmtCarverFixture.Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.True(stream.CanSeek);
    }
}

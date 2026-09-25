using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>Checks file-backed scene parity, bounded record reads and ownership without loading game corpora.</summary>
public sealed class SceneFileSourceTests
{
    /// <summary>Ownership transferred after CLI classification is retired even when parsing is canceled before its first read.</summary>
    /// <param name="cancel">Whether cancellation or an invalid opening causes the failure.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TransferredSourceIsRetiredOnCanceledOrInvalidParsing(bool cancel)
    {
        using var fixture = new SceneFileSourceFixture();
        var bytes = cancel ? SceneFileSourceFixture.Create("generation2") : "bad"u8.ToArray();
        fixture.Write(bytes);
        using var source = RetainedReadOnlySource.OpenFile(fixture.SourcePath);
        using var cancellation = new CancellationTokenSource();
        if (cancel) cancellation.Cancel();
        if (cancel)
            Assert.Throws<OperationCanceledException>(() => SceneFile.OpenSource(source, cancellationToken: cancellation.Token));
        else
            Assert.Throws<InvalidDataException>(() => SceneFile.OpenSource(source, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead(0, source.Length, TestContext.Current.CancellationToken));
        AssertReleased(fixture.SourcePath, bytes.Length);
    }

    /// <summary>File-backed metadata, raw records and owner trailers match the established byte-array layouts.</summary>
    /// <param name="variant">The dynamic, backtracking, inherited-chain or generation framing to compare.</param>
    [Theory]
    [InlineData("generation2")]
    [InlineData("dynamic")]
    [InlineData("backtracking")]
    [InlineData("lcp-chain")]
    [InlineData("missing-done")]
    public void OpenFileMatchesMemoryParsingAndExactRecordRanges(string variant)
    {
        using var fixture = new SceneFileSourceFixture();
        var bytes = SceneFileSourceFixture.Create(variant);
        fixture.Write(bytes);
        using var expected = SceneFile.Parse(bytes, "chosen.scene", TestContext.Current.CancellationToken);
        using var actual = SceneFile.OpenFile(fixture.SourcePath, "chosen.scene", TestContext.Current.CancellationToken);

        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Generation, actual.Generation);
        Assert.Equal(expected.SelfPath, actual.SelfPath);
        Assert.Equal(expected.HasTerminator, actual.HasTerminator);
        Assert.Equal(expected.BytesConsumed, actual.BytesConsumed);
        Assert.Equal(bytes.Length, actual.Length);
        Assert.Equal(variant != "missing-done", actual.IsComplete);
        Assert.Equal(expected.IsComplete, actual.IsComplete);
        Assert.Equal(expected.Records.Count, actual.Records.Count);
        for (var index = 0; index < expected.Records.Count; index++)
        {
            var memory = expected.Records[index];
            var file = actual.Records[index];
            Assert.Equal((memory.Code, memory.Version, memory.Offset, memory.Length, memory.ExtraBlocks, memory.TrailingLength, memory.Name),
                (file.Code, file.Version, file.Offset, file.Length, file.ExtraBlocks, file.TrailingLength, file.Name));
            Assert.Equal(bytes.AsSpan(file.Offset, file.Length).ToArray(), file.Data.ToArray());
            Assert.Equal(memory.Data.ToArray(), file.Data.ToArray());
            Assert.Equal(bytes.AsSpan(file.Offset + file.Length, file.TrailingLength).ToArray(), file.TrailingData.ToArray());
            using var data = file.OpenDataRead(TestContext.Current.CancellationToken);
            using var trailing = file.OpenTrailingRead(TestContext.Current.CancellationToken);
            Assert.Equal(memory.Data.ToArray(), ReadAll(data));
            Assert.Equal(memory.TrailingData.ToArray(), ReadAll(trailing));
        }

        if (variant == "dynamic")
        {
            var spot = Assert.Single(actual.OfCode("SPOT"));
            Assert.Equal(1420 + 3 * 512, spot.Length);
            Assert.Equal(0, spot.ExtraBlocks);
        }
        else if (variant == "backtracking")
        {
            Assert.Equal(39, Assert.Single(actual.OfCode("SPOT")).ExtraBlocks);
        }
        else if (variant == "lcp-chain")
        {
            Assert.Equal(["CAMR", "ITEM", "MODL", "ANIM", "NPCX", "MODL", "ANIM", "WALK", "IDLE", "EVNT"],
                actual.Records.Select(record => record.Code));
            Assert.Equal(24, actual.Records[3].TrailingLength);
            Assert.Equal(34, Assert.Single(actual.OfCode("IDLE")).Length);
            Assert.Empty(actual.OfCode("2DOB"));
        }
    }

    /// <summary>Sibling data cursors and a separate trailer cursor retain their own bounded read positions.</summary>
    [Fact]
    public void RecordCursorsAreIndependentReadOnlyAndCannotCrossIntoTrailer()
    {
        using var fixture = new SceneFileSourceFixture();
        fixture.Write(SceneFileSourceFixture.Create("lcp-chain"));
        using var scene = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        var animation = scene.Records[3];
        var expected = animation.Data.ToArray();
        using var first = animation.OpenDataRead(TestContext.Current.CancellationToken);
        using var second = animation.OpenDataRead(TestContext.Current.CancellationToken);
        using var trailer = animation.OpenTrailingRead(TestContext.Current.CancellationToken);

        Assert.True(first.CanRead);
        Assert.True(first.CanSeek);
        Assert.False(first.CanWrite);
        Assert.Equal(32, first.Length);
        Assert.Equal(24, trailer.Length);
        first.Position = 7;
        Assert.Equal(expected[7], first.ReadByte());
        Assert.Equal(expected[0], second.ReadByte());
        Assert.Equal(8, first.Position);
        Assert.Equal(1, second.Position);
        first.Seek(-2, SeekOrigin.End);
        Assert.Equal(expected[^2..], ReadRemaining(first));
        Assert.Equal(-1, first.ReadByte());
        Assert.Throws<ArgumentOutOfRangeException>(() => first.Position = first.Length + 1);
        Assert.Equal(animation.TrailingData.ToArray(), ReadAll(trailer));
        Assert.Equal((byte)'B', animation.TrailingData.Span[0]);
    }

    /// <summary>Fresh cursors after pathname replacement still select the document's originally opened file.</summary>
    [Fact]
    public void PathnameReplacementDoesNotReopenTheDocumentSource()
    {
        using var fixture = new SceneFileSourceFixture();
        var original = SceneFileSourceFixture.Create("lcp-chain");
        fixture.Write(original);
        using var scene = SceneFile.OpenFile(fixture.SourcePath, "original.scene", TestContext.Current.CancellationToken);
        var animation = scene.Records[3];
        File.Move(fixture.SourcePath, fixture.RetiredPath);
        fixture.Write(SceneFileSourceFixture.Create("generation2"));
        using var replacement = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        using (var data = animation.OpenDataRead(TestContext.Current.CancellationToken))
        using (var trailer = animation.OpenTrailingRead(TestContext.Current.CancellationToken))
        {
            Assert.Equal(original.AsSpan(animation.Offset, animation.Length).ToArray(), ReadAll(data));
            Assert.Equal(original.AsSpan(animation.Offset + animation.Length, animation.TrailingLength).ToArray(), ReadAll(trailer));
        }
        Assert.Equal(SceneGeneration.Generation3, scene.Generation);
        Assert.Equal("original.scene", scene.Name);
        Assert.Equal(SceneGeneration.Generation2, replacement.Generation);
        Assert.Equal(original.AsSpan(animation.Offset, animation.Length).ToArray(), animation.Data.ToArray());
        scene.Dispose();
        AssertReleased(fixture.RetiredPath, original.Length);
    }

    /// <summary>Document retirement rejects new ranges while admitted streams remain readable until their actual drain.</summary>
    [Fact]
    public async Task DocumentDisposalWaitsForAdmittedDataAndTrailerCursors()
    {
        using var fixture = new SceneFileSourceFixture();
        var bytes = SceneFileSourceFixture.Create("lcp-chain");
        fixture.Write(bytes);
        using var scene = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        var animation = scene.Records[3];
        using var data = animation.OpenDataRead(TestContext.Current.CancellationToken);
        using var trailer = animation.OpenTrailingRead(TestContext.Current.CancellationToken);

#pragma warning disable S6966 // Synchronous retirement is under test; awaiting here would wait for these admitted cursors.
        scene.Dispose();
#pragma warning restore S6966
        var retirement = scene.DisposeAsync().AsTask();
        Assert.False(retirement.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() => animation.OpenDataRead(TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(() => animation.OpenTrailingRead(TestContext.Current.CancellationToken));
        Assert.Equal(bytes.AsSpan(animation.Offset, animation.Length).ToArray(), ReadAll(data));
        Assert.Equal(bytes.AsSpan(animation.Offset + animation.Length, animation.TrailingLength).ToArray(), ReadAll(trailer));
        await data.DisposeAsync();
        Assert.False(retirement.IsCompleted);
        await trailer.DisposeAsync();
        await retirement.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await scene.DisposeAsync();
        AssertReleased(fixture.SourcePath, bytes.Length);
    }

    /// <summary>Compatibility memory documents retain caller-owned bytes and do not acquire a disposable file lifetime.</summary>
    [Fact]
    public async Task MemoryDocumentDisposalKeepsBorrowedRecordsAvailable()
    {
        var bytes = SceneFileSourceFixture.Create("lcp-chain");
        using var scene = SceneFile.Parse(bytes, "scene", TestContext.Current.CancellationToken);
        var animation = scene.Records[3];
#pragma warning disable S6966 // This compatibility assertion explicitly verifies that synchronous disposal leaves borrowed bytes available.
        scene.Dispose();
#pragma warning restore S6966
        using var data = animation.OpenDataRead(TestContext.Current.CancellationToken);
        using var trailer = animation.OpenTrailingRead(TestContext.Current.CancellationToken);
        var retirement = scene.DisposeAsync();
        Assert.True(retirement.IsCompletedSuccessfully);
        await retirement;
        Assert.Equal(bytes.AsSpan(animation.Offset, animation.Length).ToArray(), ReadAll(data));
        Assert.Equal(bytes.AsSpan(animation.Offset + animation.Length, animation.TrailingLength).ToArray(), ReadAll(trailer));
        Assert.Equal(32, animation.Data.Length);
        Assert.Equal(24, animation.TrailingData.Length);
    }

    /// <summary>Canceled opens and range admissions preserve token identity and leave no file reader behind.</summary>
    [Fact]
    public void CancellationDoesNotLeakFileOrCursorOwnership()
    {
        using var fixture = new SceneFileSourceFixture();
        var bytes = SceneFileSourceFixture.Create("lcp-chain");
        fixture.Write(bytes);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var token = cancellation.Token;
        Assert.Equal(token, Assert.Throws<OperationCanceledException>(() =>
            SceneFile.OpenFile(fixture.SourcePath, cancellationToken: token)).CancellationToken);
        AssertReleased(fixture.SourcePath, bytes.Length);
        using (var scene = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken))
        {
            var animation = scene.Records[3];
            Assert.Equal(token, Assert.Throws<OperationCanceledException>(() => animation.OpenDataRead(token)).CancellationToken);
            Assert.Equal(token, Assert.Throws<OperationCanceledException>(() => animation.OpenTrailingRead(token)).CancellationToken);
            using var stillAvailable = animation.OpenDataRead(TestContext.Current.CancellationToken);
            Assert.Equal(bytes.AsSpan(animation.Offset, animation.Length).ToArray(), ReadAll(stillAvailable));
        }
        AssertReleased(fixture.SourcePath, bytes.Length);
    }

    /// <summary>Both unknown opening tags and the existing truncated-preamble failure release their opened source.</summary>
    /// <param name="recognizedPreamble">Whether malformed bytes carry SCEN but omit its required path slot.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParseFailuresReleaseTheFileAndPermitReplacement(bool recognizedPreamble)
    {
        using var fixture = new SceneFileSourceFixture();
        var malformed = recognizedPreamble ? "NECS"u8.ToArray() : "bad"u8.ToArray();
        fixture.Write(malformed);
        if (recognizedPreamble)
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken));
        else
            Assert.Throws<InvalidDataException>(() =>
                SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken));
        AssertReleased(fixture.SourcePath, malformed.Length);
        fixture.Write(SceneFileSourceFixture.Create("dynamic"));
        using var replacement = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(replacement.IsComplete);
    }

    /// <summary>Metadata and capped Windows-1252 names do not materialize a virtual four-mebibyte camera record.</summary>
    [Fact]
    public void VirtualCameraMetadataAndNamesUseBoundedAllocations()
    {
        using var fixture = new SceneFileSourceFixture();
        fixture.WriteVirtualCamera(64);
        using (var warm = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken))
            Assert.Equal(256, warm.Records[0].Name.Length);
        const ushort side = 2048;
        var length = fixture.WriteVirtualCamera(side);
        var before = GC.GetAllocatedBytesForCurrentThread();
        using var scene = SceneFile.OpenFile(fixture.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        var camera = scene.Records[0];
        var name = "";
        for (var attempt = 0; attempt < 8; attempt++) name = camera.Name;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Virtual camera metadata: fileLength={length}, allocatedBytes={allocated}.");

        Assert.True(scene.IsComplete);
        Assert.True(scene.HasTerminator);
        Assert.Equal(length, scene.Length);
        Assert.Equal(length, scene.BytesConsumed);
        Assert.Single(scene.Records);
        Assert.Equal("CAMR", camera.Code);
        Assert.Equal(SceneFileSourceFixture.PreambleLength, camera.Offset);
        Assert.Equal(SceneFileSourceFixture.CameraLength + 4 + side * side, camera.Length);
        Assert.Equal(0, camera.TrailingLength);
        Assert.Equal("é" + new string('N', 255), name);
        Assert.InRange(allocated, 0L, 1024L * 1024);
    }

    /// <summary>Reads only a small fixture's bounded range and verifies its cursor stops at the declared end.</summary>
    /// <param name="stream">An independent data or trailer cursor.</param>
    /// <returns>The exact small range bytes.</returns>
    private static byte[] ReadAll(Stream stream)
    {
        Assert.Equal(0, stream.Position);
        var bytes = ReadRemaining(stream);
        Assert.Equal(stream.Length, stream.Position);
        Assert.Equal(-1, stream.ReadByte());
        return bytes;
    }

    /// <summary>Reads the remaining bytes of a small fixture without relying on a cursor's concrete implementation.</summary>
    /// <param name="stream">The positioned bounded cursor.</param>
    /// <returns>The exact remaining byte sequence.</returns>
    private static byte[] ReadRemaining(Stream stream)
    {
        var bytes = new byte[checked((int)(stream.Length - stream.Position))];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Requires exclusive read/write admission after the source and all cursors should have retired.</summary>
    /// <param name="path">A verified fixture-owned file.</param>
    /// <param name="length">Its expected unchanged extent.</param>
    private static void AssertReleased(string path, int length)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(length, exclusive.Length);
    }
}

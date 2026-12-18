using System.Buffers.Binary;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Core.Formats.Images;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>Checks bounded borrowed-stream chapter parsing using the existing observable short-read fixture.</summary>
public sealed class ChapterIndexStreamTests
{
    private const int Origin = 19;
    private const int EntryLength = 258;

    /// <summary>Embedded short reads preserve Windows-1252 paths, start flags, byte-parser parity and borrowed position.</summary>
    /// <param name="maximumRead">The maximum physical fragment returned by the borrowed source.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void EmbeddedShortReadsMatchBytesAndRestorePosition(int maximumRead)
    {
        var payload = CreateChapter();
        var expected = ChapterIndex.Parse(payload, "chapter.loc");
        using var stream = new DdsReadProbeStream(Embed(payload), maximumRead) { Position = Origin };

        Assert.True(ChapterIndex.IsChapterIndex(stream, TestContext.Current.CancellationToken));
        Assert.Equal(Origin, stream.Position);
        Assert.Equal(2, stream.BytesRead);
        Assert.InRange(stream.LargestReadRequest, 1, 2);
        var actual = ChapterIndex.Parse(stream, "chapter.loc", TestContext.Current.CancellationToken);

        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Scenes.Select(scene => (scene.Path, scene.IsStart)),
            actual.Scenes.Select(scene => (scene.Path, scene.IsStart)));
        Assert.Equal(["Scenes\\€-café.sb5", "Scenes\\marked.sb5", "Scenes\\plain.sb5"],
            actual.Scenes.Select(scene => scene.Path));
        Assert.Equal([true, true, false], actual.Scenes.Select(scene => scene.IsStart));
        Assert.Same(actual.Scenes[0], actual.Start);
        Assert.Equal(Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.LargestReadRequest, 1, EntryLength);
        Assert.InRange(stream.BytesRead, payload.Length, payload.Length + 8L);
    }

    /// <summary>Cancellation before parsing or during a partial entry read preserves the token and restores the borrowed cursor.</summary>
    /// <param name="beforeParsing">Whether cancellation precedes admission instead of occurring inside an entry.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanceledParseRestoresPositionAndLeavesStreamUsable(bool beforeParsing)
    {
        var payload = CreateChapter();
        using var cancellation = new CancellationTokenSource();
        using var stream = new DdsReadProbeStream(Embed(payload), maximumRead: 7,
            cancellation: cancellation, cancelAtPosition: Origin + 2 + 14)
        { Position = Origin };
        if (beforeParsing) cancellation.Cancel();

        var error = Assert.Throws<OperationCanceledException>(() => ChapterIndex.Parse(stream, cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(Origin, stream.Position);
        Assert.True(stream.CanRead);
        if (beforeParsing) Assert.Equal(0, stream.BytesRead);
        else Assert.InRange(stream.BytesRead, 1L, payload.Length - 1L);
        var recovered = ChapterIndex.Parse(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, recovered.Scenes.Count);
        Assert.Equal(Origin, stream.Position);
    }

    /// <summary>Malformed counts and extents are rejected from bounded metadata reads without retiring the borrowed stream.</summary>
    /// <param name="fault">Selects a short header, missing entry, implausible count or trailing byte.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MalformedCountAndExtentRestorePosition(int fault)
    {
        var payload = CreateChapter();
        if (fault == 0) payload = payload[..1];
        else if (fault == 1) BinaryPrimitives.WriteUInt16LittleEndian(payload, 4);
        else if (fault == 2) BinaryPrimitives.WriteUInt16LittleEndian(payload, 4097);
        else Array.Resize(ref payload, payload.Length + 1);
        using var stream = new DdsReadProbeStream(Embed(payload), maximumRead: 1) { Position = Origin };

        Assert.False(ChapterIndex.IsChapterIndex(payload));
        Assert.False(ChapterIndex.IsChapterIndex(stream, TestContext.Current.CancellationToken));
        Assert.Equal(Origin, stream.Position);
        Assert.Throws<InvalidDataException>(() => ChapterIndex.Parse(stream, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.LargestReadRequest, 0, 2);
        Assert.InRange(stream.BytesRead, 0L, 6L);
    }

    /// <summary>Writes three 0xCC-padded slots with independent flag and marker representations and explicit Windows-1252 bytes.</summary>
    /// <returns>A small chapter payload accepted by the established byte parser.</returns>
    private static byte[] CreateChapter()
    {
        (ushort Flag, byte[] Path)[] entries =
        [
            (1, [.. "Scenes\\"u8, 0x80, (byte)'-', .. "caf"u8, 0xe9, .. ".sb5"u8]),
            (0, "*Scenes\\marked.sb5"u8.ToArray()),
            (2, "Scenes\\plain.sb5"u8.ToArray())
        ];
        var bytes = new byte[2 + entries.Length * EntryLength];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, checked((ushort)entries.Length));
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = bytes.AsSpan(2 + index * EntryLength, EntryLength);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[index].Flag);
            var slot = entry[2..];
            slot.Fill(0xcc);
            entries[index].Path.CopyTo(slot);
            slot[entries[index].Path.Length] = 0;
        }
        return bytes;
    }

    /// <summary>An index too short for the scenes it declares is refused with that count written out.</summary>
    /// <param name="count">The declared scene count of a file that holds no entry.</param>
    /// <param name="expected">The count and the bytes it needs, as the error words them.</param>
    [Theory]
    [InlineData(1, "1 scene, which needs 260 bytes")]
    [InlineData(2, "2 scenes, which needs 518 bytes")]
    public void AnIndexTooShortForItsScenesIsRefusedWithTheCountWrittenOut(int count, string expected)
    {
        var payload = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, checked((ushort)count));

        var error = Assert.Throws<InvalidDataException>(() => ChapterIndex.Parse(payload, "short.loc"));

        Assert.Equal($"'short.loc': declares {expected}, but the file is 2.", error.Message);
    }

    /// <summary>Places the chapter after unrelated prefix bytes so every parser read must honor its incoming position.</summary>
    /// <param name="payload">The complete chapter payload, with no trailing container bytes.</param>
    /// <returns>The small containing byte array.</returns>
    private static byte[] Embed(byte[] payload)
    {
        var bytes = new byte[Origin + payload.Length];
        bytes.AsSpan(0, Origin).Fill(0xa5);
        payload.CopyTo(bytes, Origin);
        return bytes;
    }
}

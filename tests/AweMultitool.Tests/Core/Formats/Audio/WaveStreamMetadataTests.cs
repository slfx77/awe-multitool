using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks shared span/stream metadata semantics, bounded source reads and borrowed stream ownership.</summary>
public sealed class WaveStreamMetadataTests
{
    private static readonly string[] SparseChunkOrder = ["fmt", "JUNK", "data", "LIST"];

    /// <summary>Preserves ordered duplicates, signed fact fields, cue labels and Latin-1 text across bounded reads.</summary>
    /// <param name="duplicateTiming">Whether extra timing chunks invalidate only display timing.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetadataProjectionMatchesSpanAndRestoresOrigin(bool duplicateTiming)
    {
        var payload = MetadataWave(duplicateTiming);
        var expected = WaveFile.Read(payload);
        using var stream = new GuardedWaveMetadataStream(payload.Length + 17, (17, payload)) { Position = 17 };

        var actual = WaveFile.Read(stream, TestContext.Current.CancellationToken);

        AssertMetadata(expected, actual);
        Assert.Equal(17, stream.Position);
        Assert.False(stream.IsDisposed);
        Assert.Equal(2, actual.Loops.Count);
        Assert.Equal(new WaveLoop(2, 8, 1, -1), actual.Loops[0]);
        Assert.Equal(new WaveLoop(2, 8, 1, -1), actual.Loops[1]);
        Assert.Equal(2, actual.Cues.Count);
        Assert.Equal(4, actual.Cues[0].Position);
        Assert.Equal(28, actual.Cues[1].Position);
        Assert.All(actual.Cues, cue => Assert.Equal("last label", cue.Label));
        Assert.Equal("new credit", actual.Info["IENG"]);
        Assert.Equal(new string('x', 1500) + "\u00e9", actual.Info["ISFT"]);
        Assert.Equal(duplicateTiming ? 42 : -1, actual.FactSampleCount);
        if (duplicateTiming) Assert.Null(actual.DisplayDuration);
        else Assert.Equal(TimeSpan.FromSeconds(uint.MaxValue / 1000d), actual.DisplayDuration);
        Assert.InRange(stream.LargestRead, 1, 1024);
    }

    /// <summary>The production shared range stream bounds an embedded WAVE independently of surrounding file bytes.</summary>
    [Fact]
    public void SharedFileRangeKeepsPayloadRelativeOffsetsAndHandleOwnership()
    {
        var payload = WaveTestData.Create(0x42);
        byte[] container = new byte[payload.Length + 31];
        payload.CopyTo(container, 11);
        using var fixture = new WavePcmFileFixture(container);
        using var file = File.OpenRead(fixture.PreparedPath);
        using var range = new ReadOnlyFileRangeStream(file.SafeFileHandle, 11, payload.Length);

        AssertMetadata(WaveFile.Read(payload), WaveFile.Read(range, TestContext.Current.CancellationToken));

        Assert.Equal(0, range.Position);
        Assert.False(file.SafeFileHandle.IsClosed);
        Assert.Equal((int)'R', range.ReadByte());
    }

    /// <summary>A generated large payload permits metadata reads only; PCM, unknown chunks and unused fmt bytes have no backing storage.</summary>
    [Fact]
    public void LargeBodiesAreSkippedWithoutSizeBasedBuffers()
    {
        const int fmtSize = 64 * 1024 * 1024;
        const int junkSize = 256 * 1024 * 1024;
        const int dataSize = 512 * 1024 * 1024;
        const int textSize = 64 * 1024 * 1024;
        const long junkOffset = 20L + fmtSize;
        const long dataOffset = junkOffset + 8 + junkSize;
        const long listOffset = dataOffset + 8 + dataSize;
        const long total = listOffset + 8 + 12 + textSize;
        var riff = new byte[12];
        "RIFF"u8.CopyTo(riff);
        BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4), (uint)(total - 8));
        "WAVE"u8.CopyTo(riff.AsSpan(8));
        var format = WaveTestData.Create(0).AsSpan(20, 16).ToArray();
        var text = new byte[1024];
        " artist \0"u8.CopyTo(text);
        using var stream = new GuardedWaveMetadataStream(total,
            (0, riff), (12, ChunkHeader("fmt ", fmtSize)), (20, format),
            (junkOffset, ChunkHeader("JUNK", junkSize)), (dataOffset, ChunkHeader("data", dataSize)),
            (listOffset, ChunkHeader("LIST", 12 + textSize)), (listOffset + 8, "INFO"u8.ToArray()),
            (listOffset + 12, ChunkHeader("IART", textSize)), (listOffset + 20, text));

        var wave = WaveFile.Read(stream, TestContext.Current.CancellationToken);

        Assert.Equal(dataOffset + 8, wave.DataOffset);
        Assert.Equal(dataSize, wave.DataLength);
        Assert.Equal("artist", wave.Info["IART"]);
        Assert.Equal(SparseChunkOrder, wave.ChunkOrder);
        Assert.Equal(TimeSpan.FromSeconds(dataSize / 8000d), wave.DisplayDuration);
        Assert.InRange(stream.BytesRead, 1, 1200);
        Assert.InRange(stream.LargestRead, 1, 1024);
        Assert.Equal(0, stream.Position);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>Malformed headers and extents retain span failure types or partial results without consuming the borrowed origin.</summary>
    /// <param name="kind">The independently constructed malformed boundary.</param>
    [Theory]
    [InlineData("header")]
    [InlineData("short-format")]
    [InlineData("missing-data")]
    [InlineData("truncated-tail")]
    [InlineData("overflow-tail")]
    public void MalformedInputKeepsFailureClassificationAndOwnership(string kind)
    {
        var wave = WaveTestData.Create(0);
        byte[] payload = kind switch
        {
            "header" => [1, 2, 3],
            "short-format" => wave,
            "missing-data" => wave[..36],
            "truncated-tail" => [.. wave, .. ChunkHeader("JUNK", 20)],
            "overflow-tail" => [.. wave, .. ChunkHeader("JUNK", int.MaxValue)],
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (kind == "short-format") BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(16), 15);
        using var stream = new GuardedWaveMetadataStream(payload.Length + 9, (9, payload)) { Position = 9 };
        WaveFile? expected = null;
        WaveFile? actual = null;
        var expectedFailure = Record.Exception(() => expected = WaveFile.Read(payload));
        var actualFailure = Record.Exception(() => actual = WaveFile.Read(stream, TestContext.Current.CancellationToken));

        var expectedType = kind switch
        {
            "truncated-tail" => null,
            "overflow-tail" => typeof(ArgumentOutOfRangeException),
            _ => typeof(InvalidDataException)
        };
        Assert.Equal(expectedType, expectedFailure?.GetType());
        Assert.Equal(expectedType, actualFailure?.GetType());
        if (expected is not null) AssertMetadata(expected, Assert.IsType<WaveFile>(actual));
        Assert.Equal(9, stream.Position);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>Pre-admission and mid-read cancellation retain the caller's token, stream and incoming position.</summary>
    /// <param name="beforeRead">Whether cancellation precedes any source access.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationRestoresBorrowedPosition(bool beforeRead)
    {
        var wave = MetadataWave(false);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var stream = new GuardedWaveMetadataStream(wave.Length + 13, (13, wave)) { Position = 13 };
        if (beforeRead) cancellation.Cancel();
        else stream.AfterRead = cancellation.Cancel;

        var error = Assert.ThrowsAny<OperationCanceledException>(() => WaveFile.Read(stream, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(13, stream.Position);
        Assert.False(stream.IsDisposed);
        Assert.Equal(beforeRead ? 0L : 3L, stream.BytesRead);
    }

    /// <summary>Builds small real metadata tables without invoking the production parser or writer.</summary>
    /// <param name="duplicateTiming">Whether later timing declarations are appended.</param>
    /// <returns>Owned RIFF bytes with deliberate duplicate authoring metadata.</returns>
    private static byte[] MetadataWave(bool duplicateTiming)
    {
        var wave = WavePcmFixture.Create([1, 2, 3, 4], WaveFormatTag.MpegLayer3,
            bits: 0, sampleRate: 1000, blockAlign: 1, byteRate: 1000);
        wave = WaveDisplayDurationFixture.WithFact(wave, uint.MaxValue);
        var loops = new byte[84];
        BinaryPrimitives.WriteInt32LittleEndian(loops.AsSpan(28), 2);
        for (var offset = 36; offset < loops.Length; offset += 24)
        {
            BinaryPrimitives.WriteInt32LittleEndian(loops.AsSpan(offset + 4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(loops.AsSpan(offset + 8), 2);
            BinaryPrimitives.WriteInt32LittleEndian(loops.AsSpan(offset + 12), 8);
            BinaryPrimitives.WriteInt32LittleEndian(loops.AsSpan(offset + 20), -1);
        }
        wave = WaveDisplayDurationFixture.WithChunk(wave, "smpl"u8, loops);
        var cues = new byte[52];
        BinaryPrimitives.WriteInt32LittleEndian(cues, 2);
        for (var offset = 4; offset < cues.Length; offset += 24)
        {
            BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(offset), 7);
            BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(offset + 20), offset);
        }
        wave = WaveDisplayDurationFixture.WithChunk(wave, "cue "u8, cues);
        wave = WaveDisplayDurationFixture.WithChunk(wave, "LIST"u8, ListBody("INFO",
            ("IENG", "old credit\0"u8.ToArray()), ("IENG", " new credit \0ignored"u8.ToArray()),
            ("ISFT", Encoding.Latin1.GetBytes(new string('x', 1500) + "\u00e9\0"))));
        wave = WaveDisplayDurationFixture.WithChunk(wave, "LIST"u8, ListBody("adtl",
            ("labl", new byte[] { 7, 0, 0, 0 }.Concat("first label\0"u8.ToArray()).ToArray()),
            ("labl", new byte[] { 7, 0, 0, 0 }.Concat(" last label \0"u8.ToArray()).ToArray())));
        if (duplicateTiming)
        {
            wave = WaveDisplayDurationFixture.WithChunk(wave, "fmt "u8, wave.AsSpan(20, 16));
            wave = WaveDisplayDurationFixture.WithChunk(wave, "data"u8, [8, 9]);
            wave = WaveDisplayDurationFixture.WithFact(wave, 42);
        }
        return wave;
    }

    /// <summary>Encodes a fixed chunk header without allocating its declared body.</summary>
    /// <param name="id">The four-character chunk code.</param>
    /// <param name="length">The independent body extent.</param>
    /// <returns>Eight little-endian RIFF header bytes.</returns>
    private static byte[] ChunkHeader(string id, int length)
    {
        var header = new byte[8];
        Encoding.ASCII.GetBytes(id, header.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), length);
        return header;
    }

    /// <summary>Encodes a tiny LIST body with actual word-aligned subchunks.</summary>
    /// <param name="kind">The LIST subtype.</param>
    /// <param name="entries">Ordered metadata tags and bytes.</param>
    /// <returns>The independently generated LIST payload.</returns>
    private static byte[] ListBody(string kind, params (string Id, byte[] Body)[] entries)
    {
        using var stream = new MemoryStream();
        stream.Write(Encoding.ASCII.GetBytes(kind));
        foreach (var (id, body) in entries)
        {
            stream.Write(ChunkHeader(id, body.Length));
            stream.Write(body);
            if ((body.Length & 1) != 0) stream.WriteByte(0);
        }
        return stream.ToArray();
    }

    /// <summary>Compares every legacy field and the intentionally separate display timing result.</summary>
    /// <param name="expected">The span metadata projection.</param>
    /// <param name="actual">The stream metadata projection.</param>
    private static void AssertMetadata(WaveFile expected, WaveFile actual)
    {
        Assert.Equal(expected.Format, actual.Format);
        Assert.Equal(expected.DataOffset, actual.DataOffset);
        Assert.Equal(expected.DataLength, actual.DataLength);
        Assert.Equal(expected.FactSampleCount, actual.FactSampleCount);
        Assert.Equal(expected.Duration, actual.Duration);
        Assert.Equal(expected.DisplayDuration, actual.DisplayDuration);
        Assert.Equal(expected.FrameCount, actual.FrameCount);
        Assert.Equal(expected.Loops, actual.Loops);
        Assert.Equal(expected.Cues, actual.Cues);
        Assert.Equal(expected.Info, actual.Info);
        Assert.Equal(expected.ChunkOrder, actual.ChunkOrder);
    }
}

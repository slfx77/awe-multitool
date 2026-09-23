using System.Buffers.Binary;
using System.Text;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.CLI;

namespace AweMultitool.Tests.Core.Formats.Omt;

/// <summary>Checks independent OMT directory encodings and their actual ranged audio catalog/export integration.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class OmtStreamAudioTests : IDisposable
{
    private const int Origin = 17;
    private const int DirectoryOffset = 512;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.OmtStream.{Guid.NewGuid():N}");

    /// <summary>Creates private storage for the one actual CLI/catalog integration case.</summary>
    public OmtStreamAudioTests() => Directory.CreateDirectory(_root);

    /// <summary>All three directory revisions agree with independent expected identities without touching any chunk body.</summary>
    /// <param name="version">The independent v1, v2 or v3 metadata layout to encode.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DirectoryVersionsReadOnlyMetadataAndRestorePosition(int version)
    {
        var bytes = Container(version);
        string[] expectedNames = version == 1
            ? ["Wave_7", "Wave_8", "Wave_9", "Canv_42"]
            : ["voice/line_7", "VOICE/LINE_8", "Wave_9", new string('n', 260) + "é"];
        var span = OmtFile.Read(bytes);
        using var stream = new MetadataStream(Prefixed(bytes));

        var streamed = OmtFile.Read(stream, TestContext.Current.CancellationToken);

        foreach (var directory in new[] { span, streamed })
        {
            Assert.Equal(expectedNames, directory.Entries.Select(entry => entry.Name));
            Assert.Equal(["Wave", "Wave", "Wave", "Canv"], directory.Entries.Select(entry => entry.Directory));
            Assert.Equal([7, 8, 9, 42], directory.Entries.Select(entry => entry.Id));
            Assert.Equal([32L, 128L, 224L, 320L], directory.Entries.Select(entry => entry.Offset));
            Assert.Equal([60L, 60L, 60L, 8L], directory.Entries.Select(entry => entry.Size));
            Assert.Equal(new OmtFreeBlock(352, 16), Assert.Single(directory.FreeBlocks));
            Assert.Equal(DirectoryOffset, directory.DirectoryOffset);
            Assert.Equal(bytes.Length, directory.DirectoryEnd);
        }
        Assert.Equal(Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.BytesRead, 1L, bytes.Length - 256L);
    }

    /// <summary>Malformed chunk extents and cancellation during a partial metadata read leave the borrowed source usable.</summary>
    [Fact]
    public void FailureAndMidReadCancellationRestoreBorrowedPosition()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Container(3);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(DirectoryOffset + 16), 10000);
        using var malformed = new MetadataStream(Prefixed(bytes));
        Assert.Throws<InvalidDataException>(() => OmtFile.Read(malformed, token));
        Assert.Equal(Origin, malformed.Position);
        Assert.True(malformed.CanRead);
        Assert.Equal((byte)'0', malformed.ReadByte());
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var interrupted = new MetadataStream(Prefixed(Container(2)), canceled);

        var failure = Assert.ThrowsAny<OperationCanceledException>(() => OmtFile.Read(interrupted, canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(Origin, interrupted.Position);
        Assert.True(interrupted.CanRead);
        Assert.Equal(3, interrupted.BytesRead);
    }

    /// <summary>The stream catalog, metadata scan and CLI preserve duplicate occurrences and exact RIFF bytes while ignoring non-audio chunks.</summary>
    /// <returns>Completion after real file handles and output bytes have been checked.</returns>
    [Fact]
    public async Task CatalogAndCliPreserveWaveOccurrencesAndExactPayloads()
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        Directory.CreateDirectory(input);
        var path = Path.Combine(input, "voices.omt");
        var bytes = Container(3);
        await File.WriteAllBytesAsync(path, bytes, token);
        var span = AudioCatalog.ReadLive(path, bytes);
        await using var source = File.OpenRead(path);

        var streamed = AudioCatalog.ReadLive(path, source, token);
        var scanned = Assert.Single(AudioCatalog.Scan(input, token));

        Assert.Equal(0, source.Position);
        Assert.True(source.CanRead);
        Assert.False(scanned.IsLooseFiles);
        Assert.Equal(path, scanned.Path);
        foreach (var references in new[] { span, streamed, scanned.Live })
        {
            Assert.Equal(["voice/line_7", "VOICE/LINE_8", "Wave_9"], references.Select(item => item.Name));
            Assert.Equal([7, 8, 9], references.Select(item => item.ChunkId));
            Assert.Equal([32, 128, 224], references.Select(item => item.Offset));
            Assert.All(references, item =>
            {
                Assert.Equal(AudioOrigin.LiveChunk, item.Origin);
                Assert.Equal(path, item.SourcePath);
                Assert.Equal(60, item.Length);
                Assert.NotNull(item.Info);
                Assert.Equal(4, item.Info.FrameCount);
                Assert.Equal(TimeSpan.FromTicks(5000), item.Info.Duration);
            });
        }
        Assert.Equal(span.Select(item => item.Info), streamed.Select(item => item.Info));
        var listing = Path.Combine(_root, "list-only");
        Assert.Equal(0, AudioCommand.Execute(input, listing, true, true, token));
        Assert.False(Directory.Exists(listing));
        var output = Path.Combine(_root, "output");
        Assert.Equal(0, AudioCommand.Execute(input, output, false, true, token));
        Assert.Equal(Wave(0x11), await File.ReadAllBytesAsync(Path.Combine(output, "voices", "voice", "line_7.wav"), token));
        Assert.Equal(Wave(0x22), await File.ReadAllBytesAsync(Path.Combine(output, "voices", "VOICE", "LINE_8.wav"), token));
        Assert.Equal(Wave(0x33), await File.ReadAllBytesAsync(Path.Combine(output, "voices", "Wave_9.wav"), token));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Builds a complete container with fixed body offsets and independently encoded version-specific directory records.</summary>
    /// <param name="version">The format revision controlling names and compression bytes.</param>
    /// <returns>The metadata and tiny body bytes, without invoking a production OMT writer.</returns>
    private static byte[] Container(int version)
    {
        using var stream = new MemoryStream();
        stream.Write(Encoding.ASCII.GetBytes(version switch { 1 => "0MFS", 2 => "0MF2", _ => "0MF3" }));
        BigWord(stream, DirectoryOffset);
        stream.SetLength(DirectoryOffset);
        stream.Position = 32;
        stream.Write(Wave(0x11));
        stream.Position = 128;
        stream.Write(Wave(0x22));
        stream.Position = 224;
        stream.Write(Wave(0x33));
        stream.Position = 320;
        stream.Write("notwave!"u8);
        stream.Position = DirectoryOffset;
        BigWord(stream, 2);
        stream.Write("Wave"u8);
        BigWord(stream, 3);
        Entry(stream, version, 7, 32, 60, "voice/line");
        Entry(stream, version, 8, 128, 60, "VOICE/LINE");
        Entry(stream, version, 9, 224, 60, "");
        stream.Write("Canv"u8);
        BigWord(stream, 1);
        Entry(stream, version, 42, 320, 8, new string('n', 260) + "é");
        BigWord(stream, 2);
        BigWord(stream, 352);
        BigWord(stream, 16);
        BigWord(stream, int.MaxValue);
        BigWord(stream, 32);
        return stream.ToArray();
    }

    /// <summary>Encodes one real entry, including empty/long Latin-1 names and the v3 compression byte.</summary>
    /// <param name="stream">The fixture's metadata destination.</param>
    /// <param name="version">The directory revision.</param>
    /// <param name="id">The original numeric chunk identity.</param>
    /// <param name="offset">The independent payload offset.</param>
    /// <param name="size">The declared payload length.</param>
    /// <param name="name">The optional stored name, which is absent in v1.</param>
    private static void Entry(Stream stream, int version, int id, int offset, int size, string name)
    {
        BigWord(stream, id);
        BigWord(stream, offset);
        BigWord(stream, size);
        if (version >= 2)
        {
            var text = Encoding.Latin1.GetBytes(name);
            if (text.Length >= 255)
            {
                stream.WriteByte(0xff);
                stream.WriteByte(0xff);
                BigWord(stream, text.Length);
            }
            else stream.WriteByte((byte)text.Length);
            stream.Write(text);
        }
        if (version >= 3) stream.WriteByte((byte)(0x80 | id));
    }

    /// <summary>Writes an explicit big-endian integer without using the production binary reader.</summary>
    /// <param name="stream">The fixture's destination.</param>
    /// <param name="value">The exact directory value.</param>
    private static void BigWord(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Adds an odd-length unknown RIFF chunk and nonzero padding to the established PCM test payload.</summary>
    /// <param name="sample">The distinct sample byte for this source occurrence.</param>
    /// <returns>Sixty exact bytes whose metadata and padding must survive CLI export.</returns>
    private static byte[] Wave(byte sample)
    {
        var bytes = new byte[60];
        WaveTestData.Create(sample).CopyTo(bytes, 0);
        "JUNK"u8.CopyTo(bytes.AsSpan(48));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(52), 3);
        bytes[56] = 0x31;
        bytes[57] = 0x32;
        bytes[58] = 0x33;
        bytes[59] = 0x97;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        return bytes;
    }

    /// <summary>Places the container behind an unrelated prefix to exercise relative stream origins.</summary>
    /// <param name="bytes">The complete independent OMT fixture.</param>
    /// <returns>A stream buffer whose OMT starts at the nonzero test origin.</returns>
    private static byte[] Prefixed(byte[] bytes)
    {
        var buffer = new byte[Origin + bytes.Length];
        bytes.CopyTo(buffer, Origin);
        return buffer;
    }

    /// <summary>Rejects payload reads and forces three-byte metadata reads without a separate asynchronous test harness.</summary>
    private sealed class MetadataStream : MemoryStream
    {
        private readonly CancellationTokenSource? _cancelAfterRead;

        /// <summary>Opens the prefixed fixture with optional deterministic cancellation after the first short read.</summary>
        /// <param name="bytes">The complete prefixed fixture bytes.</param>
        /// <param name="cancelAfterRead">An optional borrowed token owner; the test retains its lifetime.</param>
        public MetadataStream(byte[] bytes, CancellationTokenSource? cancelAfterRead = null) : base(bytes, writable: false)
        {
            Position = Origin;
            _cancelAfterRead = cancelAfterRead;
        }

        public long BytesRead { get; private set; }

        /// <summary>Reads at most three allowed metadata bytes and optionally interrupts the next parser read.</summary>
        /// <param name="buffer">The parser's requested metadata buffer.</param>
        /// <returns>The actual short read length.</returns>
        public override int Read(Span<byte> buffer)
        {
            if (Position < Origin + DirectoryOffset && Position + buffer.Length > Origin + 8)
                throw new InvalidOperationException("The directory parser requested an asset payload.");
            var count = Math.Min(buffer.Length, Math.Min(3, (int)(Length - Position)));
            for (var i = 0; i < count; i++) buffer[i] = (byte)base.ReadByte();
            BytesRead += count;
            _cancelAfterRead?.Cancel();
            return count;
        }

        /// <summary>Applies the same metadata-only oracle to array-based read calls.</summary>
        /// <param name="buffer">The destination array.</param>
        /// <param name="offset">The destination slice start.</param>
        /// <param name="count">The requested byte count.</param>
        /// <returns>The actual short read length.</returns>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        /// <summary>Applies the same payload exclusion to individual-byte reads.</summary>
        /// <returns>The next allowed metadata byte, or minus one at the end of the source.</returns>
        public override int ReadByte()
        {
            Span<byte> value = stackalloc byte[1];
            return Read(value) == 0 ? -1 : value[0];
        }
    }

    /// <summary>Removes only the private temporary files after every borrowed stream and actual file handle has retired.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}

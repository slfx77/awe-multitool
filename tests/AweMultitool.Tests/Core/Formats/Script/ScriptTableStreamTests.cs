using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Tests.Core.Formats.Script;

/// <summary>Checks bounded borrowed-stream decoding against authored bytes and the existing span parser.</summary>
public sealed class ScriptTableStreamTests
{
    private static readonly string[] TypographyFields = ["café’…–", "", ""];
    /// <summary>Short reads preserve dialogue classification, Windows-1252 typography, fields and the exact raw-byte hash.</summary>
    /// <param name="chunkSize">The largest chunk the borrowed stream supplies to a single read.</param>
    /// <param name="dialogue">Whether the authored first row declares dialogue columns.</param>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(4096, true)]
    public void ReadMatchesSpanFieldsAndRawHash(int chunkSize, bool dialogue)
    {
        var first = Encoding.ASCII.GetBytes(dialogue ? "Scene\tConver.\tLine\n" : "move\tactor\n");
        byte[] typography = [(byte)'c', (byte)'a', (byte)'f', 0xe9, 0x92, 0x85, 0x96, (byte)'\t', (byte)'\t', (byte)'\n'];
        var bytes = Encode(first, typography, [], "unterminated\t"u8.ToArray());
        using var stream = new ShortReadStream(bytes, chunkSize);

        var result = ScriptTableFile.ReadWithHash(stream, "authored.sbt", TestContext.Current.CancellationToken);

        AssertTablesEqual(ScriptTableFile.Parse(bytes, "authored.sbt"), result.Table);
        Assert.Equal(dialogue ? ScriptTableKind.Dialogue : ScriptTableKind.Script, result.Table.Kind);
        Assert.Equal("café’…–\t\t", result.Table.Lines[1].Text);
        Assert.Equal(TypographyFields, result.Table.Lines[1].Fields);
        Assert.True(result.Table.Lines[1].EndsWithNewLine);
        Assert.False(result.Table.Lines[2].EndsWithNewLine);
        Assert.False(result.Table.Lines[3].EndsWithNewLine);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes.Length, stream.BytesRead);
        Assert.False(stream.IsDisposed);
        Assert.True(stream.CanRead);
    }

    /// <summary>An empty table starts at the caller's current position and hashes only its consumed table bytes.</summary>
    [Fact]
    public void EmptyTableUsesCurrentPositionAndLeavesSourceOpen()
    {
        byte[] bytes = [0xde, 0xad, 0, 0];
        using var stream = new MemoryStream(bytes) { Position = 2 };

        var result = ScriptTableFile.ReadWithHash(stream, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("script", result.Table.Name);
        Assert.True(result.Table.IsEmpty);
        Assert.Equal(ScriptTableKind.Script, result.Table.Kind);
        Assert.Equal(2, result.Table.BytesConsumed);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0, 0 })), result.Sha256);
        Assert.Equal(bytes.Length, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>The maximum admitted line and a following empty line decode without seeking or requesting an oversized buffer.</summary>
    [Fact]
    public void MaximumLineUsesBoundedReadRequests()
    {
        var line = Encoding.ASCII.GetBytes(new string('x', 4095) + "\n");
        var bytes = Encode(line, []);
        using var stream = new ShortReadStream(bytes, 127);

        var result = ScriptTableFile.ReadWithHash(stream, "maximum.sb3", TestContext.Current.CancellationToken);

        AssertTablesEqual(ScriptTableFile.Parse(bytes, "maximum.sb3"), result.Table);
        Assert.Equal(4096, result.Table.Lines[0].ByteCount);
        Assert.Equal(4095, result.Table.Lines[0].Text.Length);
        Assert.Equal(string.Empty, result.Table.Lines[1].Text);
        Assert.InRange(stream.MaximumRequest, 1, 4096);
        Assert.Equal(bytes.Length, stream.BytesRead);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), result.Sha256);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>A table followed by one more byte is refused with its line count written out, by both readers.</summary>
    /// <param name="hex">A complete table and one trailing byte, in hexadecimal.</param>
    /// <param name="expected">The line count and the bytes its lines take, as the error words them.</param>
    [Theory]
    [InlineData("000001", "0 lines consume 2 bytes")]
    [InlineData("010001004000", "1 line consumes 5 bytes")]
    [InlineData("020001004001004100", "2 lines consume 8 bytes")]
    public void TrailingDataIsRefusedWithTheLineCountWrittenOut(string hex, string expected)
    {
        var bytes = Convert.FromHexString(hex);
        using var stream = new MemoryStream(bytes);

        var parsed = Assert.Throws<InvalidDataException>(() => ScriptTableFile.Parse(bytes, "tail.sb3"));
        var read = Assert.Throws<InvalidDataException>(() =>
            ScriptTableFile.ReadWithHash(stream, "tail.sb3", TestContext.Current.CancellationToken));

        Assert.StartsWith($"'tail.sb3': {expected} but the file is {bytes.Length}. ", parsed.Message, StringComparison.Ordinal);
        Assert.StartsWith($"'tail.sb3': {expected} but the stream has trailing data. ", read.Message, StringComparison.Ordinal);
    }

    /// <summary>Bad counts, missing prefixes or payloads and save-file tails fail exactly as the span parser does.</summary>
    /// <param name="hex">The complete malformed raw input, independently specified in hexadecimal.</param>
    [Theory]
    [InlineData("")]
    [InlineData("01")]
    [InlineData("0100")]
    [InlineData("010004004142")]
    [InlineData("0120")]
    [InlineData("01000110")]
    [InlineData("000001")]
    [InlineData("010001004000")]
    public void MalformedInputFailsWithoutDisposingBorrowedStream(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        using var stream = new ShortReadStream(bytes, 1);

        Assert.Throws<InvalidDataException>(() => ScriptTableFile.Parse(bytes, "broken.sb3"));
        Assert.Throws<InvalidDataException>(() =>
            ScriptTableFile.ReadWithHash(stream, "broken.sb3", TestContext.Current.CancellationToken));

        Assert.False(stream.IsDisposed);
        Assert.True(stream.CanRead);
    }

    /// <summary>Cancellation is observed before the first read and between short reads, retaining caller ownership.</summary>
    /// <param name="cancelAfterBytes">The consumed-byte threshold, with zero canceling before parsing begins.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    public void CancellationStopsFurtherSourceReads(int cancelAfterBytes)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var bytes = Encode("first\tline\n"u8.ToArray(), "second\n"u8.ToArray());
        using var stream = new ShortReadStream(bytes, 1, cancellation, cancelAfterBytes);
        if (cancelAfterBytes == 0) cancellation.Cancel();

        var failure = Assert.Throws<OperationCanceledException>(() =>
            ScriptTableFile.ReadWithHash(stream, "canceled.sb2", cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(cancelAfterBytes, stream.BytesRead);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>Encodes independently authored byte lines using the existing fixtures' little-endian BinaryWriter/XOR convention.</summary>
    /// <param name="lines">Decoded Windows-1252 bytes, including each intentionally present or absent terminator.</param>
    /// <returns>The exact on-disk table bytes.</returns>
    private static byte[] Encode(params byte[][] lines)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(checked((ushort)lines.Length));
        foreach (var line in lines)
        {
            writer.Write(checked((ushort)line.Length));
            foreach (var value in line) writer.Write((byte)(value ^ 0x30));
        }
        return stream.ToArray();
    }

    /// <summary>Compares every retained table and line field without relying on reference equality.</summary>
    /// <param name="expected">The established span parser's complete result.</param>
    /// <param name="actual">The independently read stream result.</param>
    private static void AssertTablesEqual(ScriptTable expected, ScriptTable actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.BytesConsumed, actual.BytesConsumed);
        Assert.Equal(expected.IsEmpty, actual.IsEmpty);
        Assert.Equal(expected.ToText(), actual.ToText());
        Assert.Equal(expected.Lines.Count, actual.Lines.Count);
        for (var index = 0; index < expected.Lines.Count; index++)
        {
            var expectedLine = expected.Lines[index];
            var actualLine = actual.Lines[index];
            Assert.Equal(expectedLine.Index, actualLine.Index);
            Assert.Equal(expectedLine.Text, actualLine.Text);
            Assert.Equal(expectedLine.Fields, actualLine.Fields);
            Assert.Equal(expectedLine.ByteCount, actualLine.ByteCount);
            Assert.Equal(expectedLine.EndsWithNewLine, actualLine.EndsWithNewLine);
        }
    }

    /// <summary>Supplies bounded short reads without seek metadata and records whether a borrower closes it.</summary>
    private sealed class ShortReadStream(byte[] bytes, int chunkSize,
        CancellationTokenSource? cancellation = null, int cancelAfterBytes = int.MaxValue) : Stream
    {
        /// <summary>The exact number of raw source bytes returned to the parser.</summary>
        internal int BytesRead { get; private set; }
        /// <summary>The largest requested read buffer before applying the fixture's short-read limit.</summary>
        internal int MaximumRequest { get; private set; }
        /// <summary>Whether a caller or borrower has closed this fixture stream.</summary>
        internal bool IsDisposed { get; private set; }
        /// <inheritdoc />
        public override bool CanRead => !IsDisposed;
        /// <inheritdoc />
        public override bool CanSeek => false;
        /// <inheritdoc />
        public override bool CanWrite => false;
        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();
        /// <inheritdoc />
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        /// <summary>Rejects unbounded or post-cancellation reads before supplying the next authored fragment.</summary>
        /// <param name="buffer">The parser's requested read buffer.</param>
        /// <returns>The next bounded raw fragment or zero at the exact end.</returns>
        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (cancellation?.IsCancellationRequested == true)
                throw new InvalidOperationException("The parser read again after cancellation.");
            if (buffer.Length > 4096) throw new InvalidOperationException("The parser requested an unbounded read.");
            MaximumRequest = Math.Max(MaximumRequest, buffer.Length);
            var count = Math.Min(Math.Min(buffer.Length, chunkSize), bytes.Length - BytesRead);
            bytes.AsSpan(BytesRead, count).CopyTo(buffer);
            BytesRead += count;
            if (BytesRead >= cancelAfterBytes) cancellation?.Cancel();
            return count;
        }
        /// <inheritdoc />
        public override void Flush() => throw new NotSupportedException();
        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        /// <summary>Records disposal without acquiring or closing any external resource.</summary>
        /// <param name="disposing">Whether disposal was explicitly requested.</param>
        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}

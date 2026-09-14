using System.Text;

namespace AweMultitool.Core.BinaryIO;

/// <summary>Reads bounded metadata ranges from borrowed bytes or a borrowed seekable payload.</summary>
/// <remarks>The caller owns stream lifetime and position restoration. Stream offsets are relative to its captured incoming position.</remarks>
internal readonly ref struct BorrowedBinaryReader
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly Stream? _stream;
    private readonly long _origin;
    private readonly CancellationToken _cancellationToken;

    /// <summary>Captures a borrowed span without retaining any owner or allocating a copy.</summary>
    /// <param name="data">The complete parser payload.</param>
    public BorrowedBinaryReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        Length = data.Length;
    }

    /// <summary>Captures the remaining extent of a readable, seekable stream.</summary>
    /// <param name="stream">The borrowed payload positioned at its first byte.</param>
    /// <param name="cancellationToken">Checked before each bounded read and between partial reads.</param>
    /// <exception cref="ArgumentException">The stream cannot read/seek or its position exceeds its length.</exception>
    public BorrowedBinaryReader(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("Metadata requires a readable, seekable payload.", nameof(stream));
        _stream = stream;
        _origin = stream.Position;
        Length = stream.Length - _origin;
        if (_origin < 0 || Length < 0)
            throw new ArgumentException("The payload position is outside its stream.", nameof(stream));
        _cancellationToken = cancellationToken;
    }

    /// <summary>The borrowed extent measured from the captured payload origin.</summary>
    public long Length { get; }

    /// <summary>Observes caller cancellation without touching the source.</summary>
    public void CheckCancellation() => _cancellationToken.ThrowIfCancellationRequested();

    /// <summary>Reads only the requested metadata bytes, tolerating partial underlying reads.</summary>
    /// <param name="offset">The payload-relative byte offset.</param>
    /// <param name="destination">The caller's bounded buffer to fill.</param>
    /// <exception cref="ArgumentOutOfRangeException">The range lies outside the captured payload.</exception>
    /// <exception cref="EndOfStreamException">The underlying stream ends before its captured extent.</exception>
    public void Read(long offset, scoped Span<byte> destination)
    {
        CheckCancellation();
        if (offset < 0 || offset > Length || destination.Length > Length - offset)
            throw new ArgumentOutOfRangeException(nameof(offset), "The metadata range exceeds the payload.");
        if (_stream is null)
        {
            _data.Slice((int)offset, destination.Length).CopyTo(destination);
            return;
        }

        _stream.Position = _origin + offset;
        while (!destination.IsEmpty)
        {
            CheckCancellation();
            var read = _stream.Read(destination);
            if (read == 0) throw new EndOfStreamException("The metadata stream ended before its captured extent.");
            destination = destination[read..];
        }
    }

    /// <summary>Decodes Latin-1 metadata with a fixed I/O buffer and optional C-string/whitespace rules.</summary>
    /// <param name="offset">The payload-relative text start.</param>
    /// <param name="length">The declared metadata length; it does not determine an initial allocation.</param>
    /// <param name="stopAtNull">Whether the first zero byte terminates the reported text.</param>
    /// <param name="trim">Whether surrounding Unicode whitespace is removed as in the existing metadata parser.</param>
    /// <returns>The actual reported string; retained text may scale with recognized metadata.</returns>
    public string ReadLatin1(long offset, int length, bool stopAtNull = false, bool trim = false)
    {
        CheckCancellation();
        if (length < 0 || offset < 0 || offset > Length || length > Length - offset)
            throw new ArgumentOutOfRangeException(nameof(length), "The text range exceeds the payload.");
        var text = new StringBuilder();
        Span<byte> buffer = stackalloc byte[1024];
        while (length > 0)
        {
            var count = Math.Min(length, buffer.Length);
            var part = buffer[..count];
            Read(offset, part);
            var end = stopAtNull ? part.IndexOf((byte)0) : -1;
            text.Append(Encoding.Latin1.GetString(end < 0 ? part : part[..end]));
            if (end >= 0) break;
            offset += count;
            length -= count;
        }
        var result = text.ToString();
        return trim ? result.Trim() : result;
    }
}

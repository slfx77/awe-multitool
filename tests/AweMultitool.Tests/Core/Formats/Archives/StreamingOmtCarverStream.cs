namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Enforces bounded reads, short-read behavior and deterministic interruption of borrowed test input.</summary>
internal sealed class StreamingOmtCarverStream : MemoryStream
{
    private readonly int _readLimit;

    /// <summary>Opens a prefixed source and limits every successful read without taking ownership of external resources.</summary>
    /// <param name="container">The complete unprefixed OMT input.</param>
    /// <param name="readLimit">The maximum bytes returned by one read, independently of the caller's request.</param>
    public StreamingOmtCarverStream(byte[] container, int readLimit = 17)
        : base(StreamingOmtCarverFixture.Prefixed(container), writable: false)
    {
        _readLimit = readLimit;
        Position = StreamingOmtCarverFixture.Origin;
    }

    /// <summary>Receives each absolute read offset before bytes are consumed, allowing injected I/O errors.</summary>
    public Action<long>? BeforeRead { get; init; }

    /// <summary>Receives each absolute read offset after bytes are consumed, allowing deterministic cancellation.</summary>
    public Action<long>? AfterRead { get; init; }

    /// <summary>The largest requested buffer, used to reject whole-container recovery buffering.</summary>
    public int MaximumRequestedLength { get; private set; }

    /// <summary>The actual bytes delivered, including short reads and repeated hashing passes.</summary>
    public long BytesRead { get; private set; }

    /// <summary>Returns a partial read while recording bounded requests and applying the test's interruption hooks.</summary>
    /// <param name="buffer">The requested destination.</param>
    /// <returns>The short read count, or zero at end of input.</returns>
    public override int Read(Span<byte> buffer)
    {
        MaximumRequestedLength = Math.Max(MaximumRequestedLength, buffer.Length);
        if (buffer.Length > 65536)
            throw new InvalidOperationException("Recovery requested more than a 64 KiB input buffer.");
        var position = Position;
        BeforeRead?.Invoke(position);
        var count = (int)Math.Min(Math.Min(buffer.Length, _readLimit), Length - Position);
        for (var index = 0; index < count; index++) buffer[index] = (byte)base.ReadByte();
        BytesRead += count;
        AfterRead?.Invoke(position);
        return count;
    }

    /// <summary>Applies the same bounded partial-read and interruption behavior to array-based calls.</summary>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Applies the same interception to single-byte access without recursing through the stream override.</summary>
    /// <returns>The next byte, or minus one at end of input.</returns>
    public override int ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        return Read(value) == 0 ? -1 : value[0];
    }
}

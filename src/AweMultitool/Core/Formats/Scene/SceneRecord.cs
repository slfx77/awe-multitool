using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>One serialised object in a scene's record stream.</summary>
public sealed class SceneRecord
{
    private ReadOnlyMemory<byte> _data;
    private ReadOnlyMemory<byte> _trailingData;
    private RetainedReadOnlySource? _source;
    private int _trailingLength;

    /// <summary>Where a record's inline name begins: straight after the code and version word.</summary>
    internal const int NameSlot = 6;

    /// <summary>
    ///     The widest name slot in the corpus: 32 bytes in generation 2 and 256 in generation 3, which
    ///     is where a body's texture path goes.
    /// </summary>
    private const int MaxNameSlot = 256;

    /// <summary>
    ///     The class code as the engine names it, e.g. <c>2DOB</c> or <c>GRID</c>.
    /// </summary>
    /// <remarks>
    ///     Stored as a little-endian integer, so on disc it reads backwards: <c>BOD2</c> and
    ///     <c>DIRG</c>. <see cref="LittleEndian.TagReversed" /> turns it back the right way round once,
    ///     here, so nothing downstream has to remember which way it is looking at.
    /// </remarks>
    public required string Code { get; init; }

    /// <summary>
    ///     The <c>u16</c> after the code. A class version for most records — <c>2DOB</c> is 17 in
    ///     <i>Employee of the Month</i> and 40 in <i>Lights, Camera, Pants!</i> — but see
    ///     <see cref="SceneRecordTable" /> for the classes that carry no version at all and whose word
    ///     is something else entirely.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>Byte offset of the record's code within the file.</summary>
    public required int Offset { get; init; }

    /// <summary>The record's total length, including its code and version word.</summary>
    public required int Length { get; init; }

    /// <summary>
    ///     How many 512-byte blocks the record carries beyond its tabled size, which is zero for all
    ///     but a handful of generation-3 records. See <see cref="SceneFile" /> on how it is resolved.
    /// </summary>
    public required int ExtraBlocks { get; init; }

    /// <summary>The record's bytes, code and version word included.</summary>
    /// <remarks>File-backed records materialize only this range on each request without retaining a copy.</remarks>
    public required ReadOnlyMemory<byte> Data
    {
        get => _source is null ? _data : Materialize(OpenDataRead());
        init => _data = value;
    }

    /// <summary>
    ///     Untagged bytes consumed by the most-derived serializer after this tagged chunk. Currently
    ///     only LCP's ITEM/INVI trailer uses it; <see cref="Length" /> and <see cref="Data" /> continue to
    ///     describe the tagged record itself.
    /// </summary>
    /// <remarks>File-backed records materialize only the trailing range on each request without retaining a copy.</remarks>
    public ReadOnlyMemory<byte> TrailingData
    {
        get => _source is null ? _trailingData : Materialize(OpenTrailingRead());
        init => _trailingData = value;
    }

    /// <summary>The number of bytes in <see cref="TrailingData" />.</summary>
    public int TrailingLength => _source is null ? _trailingData.Length : _trailingLength;

    /// <summary>
    ///     The NUL-terminated string in the slot after the version word, or an empty string when the
    ///     slot holds nothing. This is what a <c>2DOB</c> names its art with.
    /// </summary>
    public string Name
    {
        get
        {
            using var stream = OpenDataRead();
            return ReadName(new BorrowedBinaryReader(stream));
        }
    }

    /// <summary>Admits an independent read-only cursor bounded to this tagged record.</summary>
    /// <param name="cancellationToken">Rejects canceled admission; read tokens belong to individual stream operations.</param>
    /// <returns>A caller-owned cursor that borrows memory or retains the document's opened file.</returns>
    /// <exception cref="ObjectDisposedException">The file-backed document has retired.</exception>
    /// <exception cref="OperationCanceledException">Admission was canceled.</exception>
    public Stream OpenDataRead(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _source is null
            ? new BorrowedMemoryReadStream(_data)
            : _source.OpenRead(Offset, Length, cancellationToken);
    }

    /// <summary>Admits an independent read-only cursor bounded to this record's untagged trailer.</summary>
    /// <param name="cancellationToken">Rejects canceled admission; read tokens belong to individual stream operations.</param>
    /// <returns>A caller-owned cursor that borrows memory or retains the document's opened file.</returns>
    /// <exception cref="ObjectDisposedException">The file-backed document has retired.</exception>
    /// <exception cref="OperationCanceledException">Admission was canceled.</exception>
    public Stream OpenTrailingRead(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _source is null
            ? new BorrowedMemoryReadStream(_trailingData)
            : _source.OpenRead((long)Offset + Length, _trailingLength, cancellationToken);
    }

    /// <summary>Describes validated tagged and trailing ranges without reading or copying their payloads.</summary>
    /// <param name="source">The document-owned source, retained by each admitted cursor.</param>
    /// <param name="code">The decoded engine class code.</param>
    /// <param name="version">The class version or the record's unversioned word.</param>
    /// <param name="offset">The tagged record's source-relative start.</param>
    /// <param name="length">The tagged record's extent.</param>
    /// <param name="extraBlocks">The accepted count of additional 512-byte blocks.</param>
    /// <param name="trailingLength">The adjacent untagged serializer extent.</param>
    /// <returns>A record that retains range metadata and borrows the source owner.</returns>
    /// <exception cref="ArgumentNullException">The source or code is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A described range exceeds the captured source.</exception>
    internal static SceneRecord FromSource(RetainedReadOnlySource source, string code, int version,
        int offset, int length, int extraBlocks, int trailingLength)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfNegative(trailingLength);
        if (!LittleEndian.IsRangeWithin(offset, (long)length + trailingLength, source.Length))
            throw new ArgumentOutOfRangeException(nameof(length), "The scene record exceeds its source.");
        return new SceneRecord
        {
            Code = code,
            Version = version,
            Offset = offset,
            Length = length,
            ExtraBlocks = extraBlocks,
            Data = default,
            _source = source,
            _trailingLength = trailingLength
        };
    }

    /// <summary>Reads only the bounded Windows-1252 name slot from an already admitted record cursor.</summary>
    /// <param name="record">The borrowed tagged record, including its code and version word.</param>
    /// <returns>The original NUL-terminated name, capped at the widest 256-byte slot.</returns>
    internal static string ReadName(BorrowedBinaryReader record)
    {
        if (record.Length <= NameSlot) return "";
        Span<byte> slot = stackalloc byte[(int)Math.Min(MaxNameSlot, record.Length - NameSlot)];
        record.Read(NameSlot, slot);
        var end = slot.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? slot : slot[..end]);
    }

    /// <summary>Copies an explicitly requested compatibility range and closes its admitted cursor.</summary>
    /// <param name="stream">The owned bounded cursor for exactly the requested tagged or trailing bytes.</param>
    /// <returns>A new independent range snapshot, never retained by the record.</returns>
    private static ReadOnlyMemory<byte> Materialize(Stream stream)
    {
        using (stream)
        {
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }
}

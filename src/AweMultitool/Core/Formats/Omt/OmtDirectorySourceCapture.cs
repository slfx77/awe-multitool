// SPDX-License-Identifier: 0BSD
using System.Text;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Omt;

/// <summary>Bounds strict metadata retention while the existing parser traverses every raw directory record.</summary>
internal sealed class OmtDirectorySourceCapture(CancellationToken cancellationToken)
{
    private readonly List<OmtSourceDirectoryEntry> _entries = [];
    private readonly List<OmtDirectoryCensusRecord> _records = [];
    private int _nameCharacters;

    /// <summary>Returns an immutable view of original occurrences once parsing has finished.</summary>
    internal IReadOnlyList<OmtSourceDirectoryEntry> Entries => _entries.AsReadOnly();
    /// <summary>Returns an immutable view of the complete metadata census once parsing has finished.</summary>
    internal IReadOnlyList<OmtDirectoryCensusRecord> Records => _records.AsReadOnly();

    /// <summary>Observes cancellation independently of whether the borrowed reader uses memory or a stream.</summary>
    internal void CheckCancellation() => cancellationToken.ThrowIfCancellationRequested();

    /// <summary>Rejects impossible counts before iterating or allocating any count-sized collection.</summary>
    /// <param name="count">The signed representation of a declared unsigned count.</param>
    /// <param name="offset">The beginning of the counted records.</param>
    /// <param name="minimumSize">The smallest encoded record size for this domain.</param>
    /// <param name="available">The complete borrowed container extent.</param>
    internal void ValidateCount(int count, int offset, int minimumSize, long available)
    {
        CheckCancellation();
        if (count < 0 || offset < 0 || offset > available || (long)count * minimumSize > available - offset)
            throw new InvalidDataException("The OMT declared record count exceeds its encoded directory extent.");
        if (count > OmtFile.MaximumStrictDirectoryRecords - _records.Count)
            throw new NotSupportedException("The OMT directory exceeds the strict metadata record budget.");
    }

    /// <summary>Records one exact metadata extent before model selection can hide it.</summary>
    /// <param name="kind">The raw record family.</param>
    /// <param name="offset">Its container-relative start.</param>
    /// <param name="length">Its exact encoded extent.</param>
    /// <param name="parent">The containing census record, if applicable.</param>
    /// <param name="entry">The original chunk occurrence ordinal, if applicable.</param>
    /// <param name="freeBlock">The original released-range ordinal, if applicable.</param>
    /// <param name="count">An exact declared count, if applicable.</param>
    /// <param name="type">An exact type-header tag, if applicable.</param>
    /// <returns>The assigned stable census ordinal.</returns>
    internal int Record(OmtDirectoryRecordKind kind, int offset, int length, int? parent = null,
        int? entry = null, int? freeBlock = null, int? count = null, string? type = null)
    {
        CheckCancellation();
        if (_records.Count == OmtFile.MaximumStrictDirectoryRecords)
            throw new NotSupportedException("The OMT directory exceeds the strict metadata record budget.");
        var ordinal = _records.Count;
        _records.Add(new(ordinal, kind, offset, length, parent, entry, freeBlock, count, type));
        return ordinal;
    }

    /// <summary>Retains one original name and occurrence before legacy extraction naming is applied.</summary>
    /// <param name="typeOrdinal">The source type-group ordinal.</param>
    /// <param name="indexWithinType">The entry's index in that type group.</param>
    /// <param name="type">The original four-character type.</param>
    /// <param name="id">The original signed chunk identifier.</param>
    /// <param name="name">The complete original display name.</param>
    /// <param name="offset">The validated payload offset.</param>
    /// <param name="length">The validated payload length.</param>
    /// <param name="recordOffset">The original directory-record offset.</param>
    /// <param name="recordLength">The complete encoded record length.</param>
    /// <param name="parent">The exact type-header census ordinal.</param>
    internal void Entry(int typeOrdinal, int indexWithinType, string type, int id, string name,
        int offset, int length, int recordOffset, int recordLength, int parent)
    {
        var ordinal = _entries.Count;
        Record(OmtDirectoryRecordKind.Entry, recordOffset, recordLength, parent, entry: ordinal);
        _entries.Add(new(ordinal, typeOrdinal, indexWithinType, type, id, name, offset, length, recordOffset, recordLength));
    }

    /// <summary>Reads bounded exact Latin-1 names with cancellation between fixed-size chunks.</summary>
    /// <param name="reader">The borrowed source whose payload is never copied wholesale.</param>
    /// <param name="offset">The validated first character byte.</param>
    /// <param name="length">The validated original character count.</param>
    /// <returns>The unchanged Latin-1 characters, without trimming or zero termination.</returns>
    internal string ReadName(BorrowedBinaryReader reader, int offset, int length)
    {
        CheckCancellation();
        if (length > OmtFile.MaximumStrictNameCharacters ||
            length > OmtFile.MaximumStrictTotalNameCharacters - _nameCharacters)
            throw new NotSupportedException("The OMT directory exceeds the strict name-text budget.");
        _nameCharacters += length;
        var text = new StringBuilder();
        Span<byte> buffer = stackalloc byte[1024];
        while (length > 0)
        {
            CheckCancellation();
            var count = Math.Min(length, buffer.Length);
            reader.Read(offset, buffer[..count]);
            text.Append(Encoding.Latin1.GetString(buffer[..count]));
            offset += count;
            length -= count;
        }
        CheckCancellation();
        return text.ToString();
    }
}

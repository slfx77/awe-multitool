// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Omt;

/// <summary>One bounded raw metadata record counted independently of downstream model enumeration.</summary>
/// <param name="Ordinal">The exact census order: container header, then complete directory traversal.</param>
/// <param name="Kind">The fixed record family, independent of any application interpretation.</param>
/// <param name="Offset">The record's original container-relative byte offset.</param>
/// <param name="Length">The complete encoded record extent.</param>
/// <param name="ParentOrdinal">The parent census record, or null for the container header.</param>
/// <param name="EntryOrdinal">The original SourceEntries ordinal for Entry records, otherwise null.</param>
/// <param name="FreeBlockOrdinal">The original FreeBlocks ordinal for FreeBlock records, otherwise null.</param>
/// <param name="DeclaredCount">The exact count on count/type-header records, otherwise null.</param>
/// <param name="Type">The unchanged type on TypeHeader records, otherwise null.</param>
public sealed record OmtDirectoryCensusRecord(int Ordinal, OmtDirectoryRecordKind Kind, int Offset, int Length,
    int? ParentOrdinal = null, int? EntryOrdinal = null, int? FreeBlockOrdinal = null,
    int? DeclaredCount = null, string? Type = null);

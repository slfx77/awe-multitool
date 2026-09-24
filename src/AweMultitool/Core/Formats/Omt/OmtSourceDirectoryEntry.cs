// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Omt;

/// <summary>One original directory occurrence, independent of extraction names or model selection.</summary>
/// <param name="Ordinal">The zero-based occurrence across every type in original directory order.</param>
/// <param name="TypeOrdinal">The original type-header ordinal, including repeated or empty type groups.</param>
/// <param name="IndexWithinType">The entry's ordinal within that exact type group.</param>
/// <param name="Type">The unchanged four-byte type code mapped directly to characters.</param>
/// <param name="Id">The original signed 32-bit chunk identity; negative values are retained.</param>
/// <param name="Name">The original Latin-1 display name, including empty names, whitespace and duplicate spelling.</param>
/// <param name="Offset">The original nonnegative payload offset from the container's beginning.</param>
/// <param name="Length">The original nonnegative payload extent.</param>
/// <param name="RecordOffset">The container-relative beginning of this directory record.</param>
/// <param name="RecordLength">The complete encoded record extent, including the original name encoding.</param>
public sealed record OmtSourceDirectoryEntry(int Ordinal, int TypeOrdinal, int IndexWithinType,
    string Type, int Id, string Name, int Offset, int Length, int RecordOffset, int RecordLength);

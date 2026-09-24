// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Omt;

/// <summary>The fixed raw-directory record families counted before any model or asset filtering.</summary>
public enum OmtDirectoryRecordKind
{
    /// <summary>The eight-byte container magic and directory pointer.</summary>
    Header,
    /// <summary>The directory's original number of type groups.</summary>
    TypeCount,
    /// <summary>One four-byte type and its declared entry count, including empty groups.</summary>
    TypeHeader,
    /// <summary>One original chunk identity, extent and name record.</summary>
    Entry,
    /// <summary>The declared number of free-block records.</summary>
    FreeBlockCount,
    /// <summary>One original released extent, without examining its old payload.</summary>
    FreeBlock
}

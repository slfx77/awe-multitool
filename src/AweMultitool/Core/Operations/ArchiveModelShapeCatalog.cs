// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Retains a bounded immutable shape census tied to one exact outer record and original directory hash.</summary>
internal sealed class ArchiveModelShapeCatalog
{
    /// <summary>Copies the completed shape list without taking ownership of the source or any decoded payload.</summary>
    /// <param name="reference">The exact original catalog reference supplied to discovery.</param>
    /// <param name="directoryFingerprint">SHA-256 over original container length, header and directory bytes.</param>
    /// <param name="shapes">The strict directory's shape entries in original order.</param>
    internal ArchiveModelShapeCatalog(AssetReference reference, string directoryFingerprint,
        IReadOnlyList<ArchiveModelShape> shapes)
    {
        Reference = reference;
        DirectoryFingerprint = directoryFingerprint;
        Shapes = Array.AsReadOnly(shapes.ToArray());
    }

    /// <summary>The exact original archive or loose-file occurrence, never a temporary preparation path.</summary>
    internal AssetReference Reference { get; }
    /// <summary>Byte-exact directory identity; it does not claim that unread shape or texture payloads were hashed.</summary>
    internal string DirectoryFingerprint { get; }
    /// <summary>The immutable original-order list, preserving duplicate IDs, duplicate names and empty names.</summary>
    internal IReadOnlyList<ArchiveModelShape> Shapes { get; }
}

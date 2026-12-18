// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;

namespace AweMultitool;

/// <summary>One folder of the opened source in the Files tree: its subfolders, then its files, in catalog order.</summary>
/// <param name="name">The folder's name; the root carries the opened folder's or file's name.</param>
/// <param name="path">The folder's path with a trailing slash, empty for the root.</param>
/// <param name="parent">The enclosing folder, or null for the root.</param>
internal sealed class ArchiveFolder(string name, string path, ArchiveFolder? parent)
{
    /// <summary>The folder's name as the tree and the breadcrumb show it.</summary>
    internal string Name { get; set; } = name;

    /// <summary>The folder's path with a trailing slash, empty for the root.</summary>
    internal string Path { get; } = path;

    /// <summary>The enclosing folder, or null for the root.</summary>
    internal ArchiveFolder? Parent { get; } = parent;

    /// <summary>The subfolders, in the order the catalog first names them.</summary>
    internal List<ArchiveFolder> Folders { get; } = [];

    /// <summary>The records directly in this folder.</summary>
    internal List<ArchiveCatalogEntry> Entries { get; } = [];

    /// <summary>Whether this folder is <paramref name="scope" /> or lies inside it.</summary>
    internal bool IsWithin(ArchiveFolder scope)
    {
        for (var folder = this; folder is not null; folder = folder.Parent)
            if (ReferenceEquals(folder, scope)) return true;
        return false;
    }
}

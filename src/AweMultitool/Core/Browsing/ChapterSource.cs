// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Browsing;

/// <summary>An original chapter occurrence and its fully decoded metadata after its source stream has closed.</summary>
public sealed class ChapterSource
{
    /// <summary>Retains an original path and parsed chapter without reopening or normalizing its authored references.</summary>
    /// <param name="path">The full source occurrence path, distinguishing equal chapter filenames.</param>
    /// <param name="chapter">The complete chapter with its original entry order and start flags.</param>
    /// <exception cref="ArgumentNullException">The path or chapter is null.</exception>
    public ChapterSource(string path, ChapterIndex chapter)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(chapter);
        Path = path;
        Chapter = chapter;
    }

    /// <summary>The original source occurrence path, retained as metadata rather than an open-file owner.</summary>
    public string Path { get; }

    /// <summary>The decoded chapter metadata, independent of the retired input stream.</summary>
    public ChapterIndex Chapter { get; }
}

// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Browsing;

/// <summary>The retained scene occurrences, decoded chapters and expected chapter failures for one source root.</summary>
public sealed class SceneBrowserCatalogResult
{
    /// <summary>Freezes discovery collections while retaining original scene and chapter occurrence objects.</summary>
    /// <param name="scenes">The unchanged scene-catalog order and companion metadata.</param>
    /// <param name="chapters">Decoded chapter occurrences in original-path order.</param>
    /// <param name="chapterFailures">Expected chapter failures with their source paths.</param>
    /// <exception cref="ArgumentNullException">Any collection is null.</exception>
    public SceneBrowserCatalogResult(IReadOnlyList<SceneEntry> scenes, IReadOnlyList<ChapterSource> chapters,
        IReadOnlyList<ChapterReadFailure> chapterFailures)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(chapterFailures);
        Scenes = Array.AsReadOnly(scenes.ToArray());
        Chapters = Array.AsReadOnly(chapters.ToArray());
        ChapterFailures = Array.AsReadOnly(chapterFailures.ToArray());
    }

    /// <summary>Original scene occurrences in the existing catalog's path order, without decoding scene or art payloads.</summary>
    public IReadOnlyList<SceneEntry> Scenes { get; }

    /// <summary>Decoded chapter occurrences in original path order; equal filenames remain distinct.</summary>
    public IReadOnlyList<ChapterSource> Chapters { get; }

    /// <summary>Expected malformed or unreadable chapter failures that do not discard successful scene discovery.</summary>
    public IReadOnlyList<ChapterReadFailure> ChapterFailures { get; }
}

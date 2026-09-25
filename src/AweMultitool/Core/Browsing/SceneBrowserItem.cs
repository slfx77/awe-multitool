// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Browsing;

/// <summary>One scene or decoded chapter occurrence presented by the shared native file browser.</summary>
public sealed class SceneBrowserItem
{
    /// <summary>Retains a scene's existing metadata without decoding it or changing its relative path.</summary>
    /// <param name="scene">The original scene catalog occurrence.</param>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    public SceneBrowserItem(SceneEntry scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Scene = scene;
        Path = scene.Path;
        Stem = scene.Stem;
        RelativePath = scene.RelativePath;
        ArtContainer = scene.ArtContainer;
    }

    /// <summary>Retains a chapter occurrence and derives only its browser-relative display path.</summary>
    /// <param name="chapter">The original chapter and authored scene references.</param>
    /// <param name="root">The same source root that discovered the chapter.</param>
    /// <exception cref="ArgumentNullException">The chapter or root is null.</exception>
    public SceneBrowserItem(ChapterSource chapter, string root)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(root);
        Chapter = chapter;
        Path = chapter.Path;
        Stem = System.IO.Path.GetFileNameWithoutExtension(chapter.Path);
        RelativePath = System.IO.Path.GetRelativePath(root, chapter.Path);
    }

    /// <summary>The original scene, or null when this browser row describes a chapter.</summary>
    public SceneEntry? Scene { get; }

    /// <summary>The original chapter, or null when this browser row describes a scene.</summary>
    public ChapterSource? Chapter { get; }

    /// <summary>The full original source path, preserving duplicate filename occurrences.</summary>
    public string Path { get; }

    /// <summary>The existing scene stem or chapter filename without its extension.</summary>
    public string Stem { get; }

    /// <summary>The original occurrence path relative to its admitted source root.</summary>
    public string RelativePath { get; }

    /// <summary>The scene's optional companion art container; chapters never acquire an art source.</summary>
    public string? ArtContainer { get; }

    /// <summary>Supplies existing scene fields or authored chapter paths without resolving or reading referenced files.</summary>
    /// <param name="item">The original browser row retained by the current catalog.</param>
    /// <returns>Scene metadata or the chapter's source names followed by its authored reference paths in original order.</returns>
    /// <exception cref="ArgumentNullException">The browser row is null.</exception>
    public static IEnumerable<string?> SearchFields(SceneBrowserItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Scene is { } scene ? SceneBrowserFilter.SearchFields(scene) : ChapterSearchFields(item);
    }

    /// <summary>Enumerates chapter display and reference metadata without changing authored slash, case or duplicate ordering.</summary>
    /// <param name="item">A chapter row whose constructor guarantees its decoded source exists.</param>
    /// <returns>The chapter's source fields and every existing reference path.</returns>
    private static IEnumerable<string?> ChapterSearchFields(SceneBrowserItem item)
    {
        yield return item.Stem;
        yield return item.Path;
        yield return item.RelativePath;
        yield return item.Chapter!.Chapter.Name;
        foreach (var scene in item.Chapter.Chapter.Scenes) yield return scene.Path;
    }
}

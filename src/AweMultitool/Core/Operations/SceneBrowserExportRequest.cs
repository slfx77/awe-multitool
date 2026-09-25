// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one scene or parsed chapter for the browser's existing owned export job.</summary>
internal sealed class SceneBrowserExportRequest
{
    /// <summary>Retains an existing scene request without changing its format, preview ownership or failure policy.</summary>
    /// <param name="sceneRequest">The exact scene request whose captured options remain authoritative.</param>
    /// <exception cref="ArgumentNullException">The scene request is null.</exception>
    public SceneBrowserExportRequest(SceneExportRequest sceneRequest)
    {
        ArgumentNullException.ThrowIfNull(sceneRequest);
        SceneRequest = sceneRequest;
        Root = sceneRequest.Root;
        SourcePath = sceneRequest.Entry.Path;
    }

    /// <summary>Captures parsed chapter metadata and its source-relative text destination without reopening the input.</summary>
    /// <param name="chapter">The decoded chapter occurrence retained independently of its closed input stream.</param>
    /// <param name="root">The captured installation root used for relative directories.</param>
    /// <param name="folder">The independently selected export directory.</param>
    /// <exception cref="ArgumentNullException">The chapter, root or folder is null.</exception>
    public SceneBrowserExportRequest(ChapterSource chapter, string root, string folder)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(folder);
        Root = root;
        SourcePath = chapter.Path;
        ChapterRequest = new SceneRecordExportRequest(chapter.Chapter,
            ScriptExportOperation.GuiDestination(root, chapter.Path, folder, ".loc.txt"));
    }

    /// <summary>The captured installation root, independent of later browser navigation.</summary>
    public string Root { get; }

    /// <summary>The original scene or chapter occurrence, including directories that distinguish equal filenames.</summary>
    public string SourcePath { get; }

    /// <summary>The planned output filename, using the existing scene policy or chapter-specific .loc.txt suffix.</summary>
    /// <remarks>Scene path validation is deferred until this property or the original scene operation needs it;
    /// constructing this wrapper does not move scene failures outside their existing per-item boundary.</remarks>
    public string Destination
    {
        get
        {
            if (SceneRequest is not { } scene) return ChapterRequest!.Destination;
            return scene.UseRelativeLayout
                ? SceneExportOperation.GuiDestination(scene.Root, scene.Destination, scene.Entry, scene.Format)
                : scene.Destination;
        }
    }

    /// <summary>The unchanged scene request, or null for chapter text.</summary>
    public SceneExportRequest? SceneRequest { get; }

    /// <summary>The parsed chapter and exact text destination, or null for a scene.</summary>
    public SceneRecordExportRequest? ChapterRequest { get; }
}

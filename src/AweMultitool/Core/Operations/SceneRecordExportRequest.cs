using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>Captures scene or chapter metadata and its exact destination independently of presentation.</summary>
/// <remarks>The caller retains the scene source until execution settles; the operation never retires borrowed documents.</remarks>
internal sealed class SceneRecordExportRequest
{
    /// <summary>Captures an unchanged scene for its established text or JSON representation.</summary>
    /// <param name="scene">The parsed scene and source owner retained through publication.</param>
    /// <param name="destination">The caller's exact path, including the existing output extension.</param>
    /// <param name="asJson">Whether to write structured JSON instead of tab-separated metadata.</param>
    public SceneRecordExportRequest(SceneDocument scene, string destination, bool asJson = false)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(destination);
        Scene = scene;
        Destination = destination;
        AsJson = asJson;
    }

    /// <summary>Captures a chapter index for its ordered start-marker and path lines.</summary>
    /// <param name="chapter">The owned, unchanged chapter metadata.</param>
    /// <param name="destination">The exact destination selected by the caller.</param>
    public SceneRecordExportRequest(ChapterIndex chapter, string destination)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        ArgumentNullException.ThrowIfNull(destination);
        Chapter = chapter;
        Destination = destination;
    }

    public SceneDocument? Scene { get; }
    public ChapterIndex? Chapter { get; }
    public string Destination { get; }
    public bool AsJson { get; }
}

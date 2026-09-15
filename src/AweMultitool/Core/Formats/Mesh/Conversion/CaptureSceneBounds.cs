using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains the capture viewer's sky exclusion while including sprites and every flipbook frame.</summary>
internal sealed class CaptureSceneBounds
{
    private readonly ScenePresentationWorkspace _presentation;

    /// <summary>Records inherited sky flags in the validated scene without changing interactive viewer framing.</summary>
    /// <param name="document">The admitted capture document.</param>
    /// <param name="sceneIndex">The selected scene whose pose will be measured.</param>
    /// <param name="cancellationToken">Cancellation checked during hierarchy traversal.</param>
    internal CaptureSceneBounds(SceneDocument document, int sceneIndex, CancellationToken cancellationToken)
    {
        _presentation = new ScenePresentationWorkspace(document, sceneIndex, cancellationToken);
    }

    /// <summary>Measures already sampled geometry, including hidden flipbook frames as the web viewer does.</summary>
    /// <param name="pose">The capture's borrowed rest or animated pose.</param>
    /// <param name="cancellationToken">Cancellation checked while measuring indexed positions.</param>
    /// <returns>World bounds outside sky subtrees, or null when no geometry remains.</returns>
    /// <exception cref="ArgumentException">The pose belongs to another document or selected scene.</exception>
    internal Bounds3? Measure(ScenePoseWorkspace pose, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(pose.Document, _presentation.Document) || pose.SceneIndex != _presentation.SceneIndex)
            throw new ArgumentException("Capture bounds require the admitted document and selected scene's pose.", nameof(pose));
        return ScenePoseBounds.Measure(pose, node => !_presentation.IsSky(node), cancellationToken);
    }
}

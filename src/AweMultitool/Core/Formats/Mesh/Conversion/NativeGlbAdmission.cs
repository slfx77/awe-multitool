using System.Diagnostics.CodeAnalysis;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Checks imported scene and animation behavior without round-tripping through an application model.</summary>
/// <remarks>GPU material and reflected-face capability admission remains in the shared Windows renderer.
/// Portable admission does not establish shader support or authored-front culling for skinned geometry.
/// Unsupported pose or camera-presentation behavior is explicit.</remarks>
internal static class NativeGlbAdmission
{
    /// <summary>Checks the actual selected scene and either the copied clip or legacy capture's simultaneous clips.</summary>
    /// <param name="scene">The complete imported shared document.</param>
    /// <param name="state">Copied viewport state, or null for source defaults.</param>
    /// <param name="captureAllClips">Whether ordinary capture must preserve every clip's simultaneous playback.</param>
    /// <param name="reason">An explicit capability reason, or null on admission.</param>
    /// <param name="cancellationToken">Source preparation cancellation.</param>
    /// <returns>Whether portable pose and presentation semantics are representable before GPU resource admission.</returns>
    internal static bool TryAdmit(ModelDocument scene, SceneCaptureState? state, bool captureAllClips,
        out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        reason = state is null ? null : NativeCaptureAdmission.ValidateState(scene, state);
        if (reason is not null) return false;
        return TryAdmitSelectedScene(scene, state?.SceneIndex ?? scene.DefaultSceneIndex,
            captureAllClips && state is null, out _, out reason, cancellationToken);
    }

    /// <summary>Checks one explicitly requested scene without changing the document's default or copied capture state.</summary>
    /// <param name="scene">The complete imported shared document.</param>
    /// <param name="sceneIndex">The exact original scene index requested by the viewer.</param>
    /// <param name="captureAllClips">Whether the caller requires the legacy simultaneous-clip capture policy.</param>
    /// <param name="reason">The invalid scene or unsupported presentation reason, or null on admission.</param>
    /// <param name="cancellationToken">Source preparation cancellation.</param>
    /// <returns>Whether the requested roots have supported, finite, frameable geometry.</returns>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    /// <exception cref="InvalidDataException">The document contains malformed graph, geometry or animation data.</exception>
    /// <exception cref="OperationCanceledException">Admission is canceled.</exception>
    internal static bool TryAdmit(ModelDocument scene, int sceneIndex, bool captureAllClips,
        out string? reason, CancellationToken cancellationToken) =>
        TryAdmit(scene, sceneIndex, captureAllClips, out _, out reason, cancellationToken);

    /// <summary>Checks a selected scene and returns its measured rest bounds for immediate preview reuse.</summary>
    /// <param name="scene">The complete imported shared document.</param>
    /// <param name="sceneIndex">The exact original scene ordinal requested by the viewer.</param>
    /// <param name="captureAllClips">Whether all authored clips must support simultaneous capture.</param>
    /// <param name="bounds">Finite selected-scene rest bounds on admission; null on refusal.</param>
    /// <param name="reason">The invalid scene or unsupported presentation reason, or null on admission.</param>
    /// <param name="cancellationToken">Cancellation during validation, rest sampling and measurement.</param>
    /// <returns>Whether the requested roots have supported, finite, frameable geometry.</returns>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    /// <exception cref="InvalidDataException">The source contains malformed graph, geometry or animation data.</exception>
    /// <exception cref="OperationCanceledException">Admission is canceled.</exception>
    internal static bool TryAdmit(ModelDocument scene, int sceneIndex, bool captureAllClips,
        [NotNullWhen(true)] out Bounds3? bounds, out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        bounds = null;
        if ((uint)sceneIndex >= (uint)scene.Scenes.Count)
        {
            reason = $"The requested scene index {sceneIndex} does not exist in the source ({scene.Scenes.Count} scenes).";
            return false;
        }
        return TryAdmitSelectedScene(scene, sceneIndex, captureAllClips, out bounds, out reason, cancellationToken);
    }

    /// <summary>Admits source preparation and applies common validation, pose and framing checks.</summary>
    /// <param name="scene">The immutable document; unresolved source materials require preparation before native pose evaluation.</param>
    /// <param name="sceneIndex">An existing scene index, already resolved from explicit or default selection.</param>
    /// <param name="captureAllClips">Whether all authored clips must support simultaneous capture.</param>
    /// <param name="bounds">The already measured selected-scene bounds on success; null on refusal.</param>
    /// <param name="reason">The unsupported presentation reason, or null on admission.</param>
    /// <param name="cancellationToken">Cancellation during workspace construction and bounds measurement.</param>
    /// <returns>Whether the selected scene can be presented before GPU material admission.</returns>
    private static bool TryAdmitSelectedScene(ModelDocument scene, int sceneIndex, bool captureAllClips,
        [NotNullWhen(true)] out Bounds3? bounds, out string? reason, CancellationToken cancellationToken)
    {
        bounds = null;
        reason = null;
        try
        {
            SceneValidation.RequirePreparedMaterials(scene, cancellationToken);
            SceneValidation.ValidatePose(scene, cancellationToken);
            var presentation = new ScenePresentationWorkspace(scene, sceneIndex, cancellationToken);
            if (!presentation.HasPreviewGeometry)
            {
                reason = "The selected GLB scene has no frameable indexed geometry.";
                return false;
            }
            if (captureAllClips)
                ScenePoseEvaluator.ValidateLayers(scene, CaptureAnimationPolicy.CreateLayers(scene, 0, cancellationToken), cancellationToken);
            bounds = presentation.MeasureRestPreviewBounds(128L * 1024 * 1024, cancellationToken);
            if (bounds is null)
            {
                reason = "The selected GLB scene has no finite native framing bounds.";
                return false;
            }
            return true;
        }
        catch (NotSupportedException failure)
        {
            reason = failure.Message;
            return false;
        }
    }
}

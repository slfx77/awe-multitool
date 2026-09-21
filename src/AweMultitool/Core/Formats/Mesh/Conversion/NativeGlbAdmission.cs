using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Checks imported scene and animation behavior without round-tripping through an application model.</summary>
/// <remarks>GPU material capability admission remains in the shared Windows renderer. Unsupported behavior is explicit.</remarks>
internal static class NativeGlbAdmission
{
    /// <summary>Checks the actual selected scene and either the copied clip or legacy capture's simultaneous clips.</summary>
    /// <param name="scene">The complete imported shared document.</param>
    /// <param name="state">Copied viewport state, or null for source defaults.</param>
    /// <param name="captureAllClips">Whether ordinary capture must preserve every clip's simultaneous playback.</param>
    /// <param name="reason">An explicit capability reason, or null on admission.</param>
    /// <param name="cancellationToken">Source preparation cancellation.</param>
    /// <returns>Whether portable pose and presentation semantics are representable before GPU resource admission.</returns>
    internal static bool TryAdmit(SceneDocument scene, SceneCaptureState? state, bool captureAllClips,
        out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        reason = state is null ? null : NativeCaptureAdmission.ValidateState(scene, state);
        if (reason is not null) return false;
        SceneValidation.Validate(scene, cancellationToken);
        try
        {
            var sceneIndex = state?.SceneIndex ?? scene.DefaultSceneIndex;
            var presentation = new ScenePresentationWorkspace(scene, sceneIndex, cancellationToken);
            if (!presentation.HasPreviewGeometry)
            {
                reason = "The selected GLB scene has no frameable indexed geometry.";
                return false;
            }
            if (captureAllClips && state is null)
                ScenePoseEvaluator.ValidateLayers(scene, CaptureAnimationPolicy.CreateLayers(scene, 0, cancellationToken), cancellationToken);
            var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
            var pose = evaluator.CreateWorkspace(sceneIndex, 128L * 1024 * 1024, cancellationToken);
            evaluator.EvaluateRest(pose, cancellationToken);
            if (presentation.MeasurePreviewBounds(pose, cancellationToken) is null)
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

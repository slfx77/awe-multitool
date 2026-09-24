using System.Diagnostics.CodeAnalysis;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Admits captures only when the native renderer preserves the capture command's animation behavior.</summary>
internal static class NativeCaptureAdmission
{
    /// <summary>Admits the selected viewport scene and clip without combining unrelated roots or clips.</summary>
    /// <param name="document">The source selected by the ordinary capture input options.</param>
    /// <param name="state">The copied viewport state whose scene and clip identities must still exist.</param>
    /// <param name="scene">The admitted immutable scene, or null on failure.</param>
    /// <param name="reason">An explicit unsupported capability or stale source identity.</param>
    /// <param name="cancellationToken">Cancellation checked during source adaptation.</param>
    /// <returns>Whether the selected native viewport can be replayed with its original scene and animation indices.</returns>
    internal static bool TryAdapt(LegacyModelDocument document, SceneCaptureState state,
        [NotNullWhen(true)] out ModelDocument? scene, out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!NativeModelPreviewAdmission.TryAdapt(document, state.SceneIndex, out scene, out reason, cancellationToken)) return false;
        reason = ValidateState(scene, state);
        if (reason is null) return true;
        scene = null;
        return false;
    }

    /// <summary>Adapts a scene without replacing the legacy capture's simultaneous clips with a single selected clip.</summary>
    /// <param name="document">The game builder's normalized source.</param>
    /// <param name="scene">The owned native scene on success, otherwise null.</param>
    /// <param name="reason">The capability requiring the retained web capture, or null on success.</param>
    /// <param name="cancellationToken">Cancellation checked during admission and adaptation.</param>
    /// <returns>Whether native capture can preserve every supported source clip.</returns>
    internal static bool TryAdapt(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? reason, CancellationToken cancellationToken)
    {
        if (!NativeModelPreviewAdmission.TryAdapt(document, out scene, out reason, cancellationToken)) return false;
        try
        {
            ScenePoseEvaluator.ValidateLayers(scene, CaptureAnimationPolicy.CreateLayers(scene, 0, cancellationToken),
                cancellationToken);
            return true;
        }
        catch (NotSupportedException failure)
        {
            scene = null;
            reason = failure.Message;
            return false;
        }
    }

    /// <summary>Rejects a copied scene or selected clip identity that does not exist in the admitted source.</summary>
    /// <param name="scene">The complete adopted source document.</param>
    /// <param name="state">The validated portable viewport state.</param>
    /// <returns>A diagnostic for an invalid identity, otherwise null.</returns>
    internal static string? ValidateState(ModelDocument scene, SceneCaptureState state)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(state);
        if ((uint)state.SceneIndex >= (uint)scene.Scenes.Count)
            return $"--view-state scene index {state.SceneIndex} does not exist in the source ({scene.Scenes.Count} scenes).";
        if (state.ClipIndex is { } clip && (uint)clip >= (uint)scene.Animations.Count)
            return $"--view-state clip index {clip} does not exist in the selected source ({scene.Animations.Count} clips). " +
                   "Retain the original --animate or --animation input when replaying an animated model.";
        if (state.AnimationLayers is { } layers)
            for (var index = 0; index < layers.Count; index++)
                if ((uint)layers[index].ClipIndex >= (uint)scene.Animations.Count)
                    return $"--view-state animation layer {index} references clip index {layers[index].ClipIndex}, " +
                           $"which does not exist in the selected source ({scene.Animations.Count} clips). " +
                           "Retain the original scenario, layer and animation inputs when replaying a composed level.";
        return null;
    }
}

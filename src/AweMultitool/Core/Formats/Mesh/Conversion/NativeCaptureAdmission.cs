using System.Diagnostics.CodeAnalysis;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Admits captures only when the native renderer preserves the capture command's animation behavior.</summary>
internal static class NativeCaptureAdmission
{
    /// <summary>Adapts a scene without replacing the legacy capture's simultaneous clips with a single selected clip.</summary>
    /// <param name="document">The game builder's normalized source.</param>
    /// <param name="scene">The owned native scene on success, otherwise null.</param>
    /// <param name="reason">The capability requiring the retained web capture, or null on success.</param>
    /// <param name="cancellationToken">Cancellation checked during admission and adaptation.</param>
    /// <returns>Whether native capture can preserve every supported source clip.</returns>
    internal static bool TryAdapt(ModelDocument document, [NotNullWhen(true)] out SceneDocument? scene,
        out string? reason, CancellationToken cancellationToken)
    {
        if (!NativeModelPreviewAdmission.TryAdapt(document, out scene, out reason, cancellationToken)) return false;
        if (scene.Animations.Count <= 1) return true;
        scene = null;
        reason = "Capture plays all animation clips together; native capture does not yet support simultaneous clips.";
        return false;
    }
}

using System.Diagnostics.CodeAnalysis;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Admits the source's default scene for static model artwork while retaining the complete document.</summary>
/// <remarks>Application models define scene zero as their default, including sources with implicit roots.
/// Imported GLBs retain their authored default. An empty or unsupported default never selects other roots.
/// Imported GPU material admission remains with the Windows thumbnail source.</remarks>
internal static class NativeModelThumbnailAdmission
{
    /// <summary>Applies existing native capability gates to the exact scene later used for thumbnail capture.</summary>
    /// <param name="prepared">The completed source preparation, including any original imported GLB and diagnostics.</param>
    /// <param name="scene">The complete admitted document, or null when content is absent or unsupported.</param>
    /// <param name="sceneIndex">The unchanged original default ordinal, meaningful for capture only on success.</param>
    /// <param name="reason">The existing source or admission limitation, without replacing its diagnostic text.</param>
    /// <param name="cancellationToken">Cancellation checked before selection and throughout native admission.</param>
    /// <returns>Whether the source default has supported portable pose and presentation behavior.</returns>
    /// <exception cref="ArgumentNullException">The preparation is null.</exception>
    /// <exception cref="InvalidDataException">Source data is malformed.</exception>
    /// <exception cref="OperationCanceledException">The source or thumbnail worker was retired.</exception>
    internal static bool TryAdmit(ModelPreviewPreparation prepared, [NotNullWhen(true)] out SceneDocument? scene,
        out int sceneIndex, out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        sceneIndex = prepared.SharedScene?.DefaultSceneIndex ?? 0;
        reason = prepared.NativeUnsupportedReason;
        if (prepared.SharedScene is { } imported)
        {
            if (NativeGlbAdmission.TryAdmit(imported, sceneIndex, false, out reason, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                scene = imported;
                return true;
            }
        }
        else if (prepared.Document is { } document &&
                 NativeModelPreviewAdmission.TryAdapt(document, sceneIndex, out scene, out reason, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return true;
        }
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        return false;
    }
}

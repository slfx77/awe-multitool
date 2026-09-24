using System.Diagnostics.CodeAnalysis;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains the accepted ASE-only export route while borrowing the common AWE model adapter.</summary>
internal static class AseNeutralSceneAdapter
{
    /// <summary>Adapts only an explicitly identified ASE document without expanding legacy export routing.</summary>
    /// <param name="document">The existing ASE builder output.</param>
    /// <param name="scene">The owned shared scene when representable, otherwise null.</param>
    /// <param name="unsupportedReason">The exact producer or capability requiring the existing writer.</param>
    /// <param name="cancellationToken">Cancellation checked even for an unsupported producer.</param>
    /// <returns>Whether the existing ASE shared-export route admits this document.</returns>
    internal static bool TryAdapt(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        if (document.SourceKind == ModelSourceKind.Ase)
            return ModelNeutralSceneAdapter.TryAdapt(document, out scene, out unsupportedReason, cancellationToken);
        scene = null;
        unsupportedReason = "The document was not produced by the ASE builder.";
        return false;
    }
}

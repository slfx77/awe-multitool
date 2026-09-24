// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Resolves supported source anatomy for the shared portrait measurement and framing pipeline.</summary>
internal static class ModelPortraitBinding
{
    /// <summary>Resolves a source-specific head, face and shoulder region without changing the selected pose.</summary>
    /// <param name="scene">The exact retained normalized document used by the preview or capture.</param>
    /// <param name="cancellationToken">Cancellation while admitting source anatomy and indexed influences.</param>
    /// <returns>A binding for verified anatomy, or null for unsupported or ambiguous source profiles.</returns>
    /// <exception cref="InvalidDataException">Present authored anatomy contradicts its normalized hierarchy.</exception>
    internal static PortraitAnatomyBinding? TryCreate(ModelDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        return scene.SourceFormat switch
        {
            "Granny1" => GrnPortraitBinding.TryCreate(scene)?.Anatomy,
            "Granny2" => Gr2PortraitBinding.TryCreate(scene, cancellationToken),
            _ => null
        };
    }
}

using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Uses the common Granny loader for conversion without duplicating parser or model-builder selection.</summary>
internal sealed class GrannyModelPreparationOperation : IExecutableOperation<GrannyModelPreparationRequest, LegacyModelDocument?>
{
    /// <summary>Prepares one model on a worker with bounded source reads and the original texture observation order.</summary>
    /// <param name="request">Captured paths, source selection, borrowed resolver and optional texture consumer.</param>
    /// <param name="cancellationToken">Cancels bounded reads, texture work and result publication.</param>
    /// <returns>The owned model, or null for an animation-only source; input and observer failures propagate unchanged.</returns>
    public Task<LegacyModelDocument?> ExecuteAsync(GrannyModelPreparationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => GrannyModelLoader.LoadForConversion(request.ModelPath, request.TextureLibrary,
            request.AnimateOwnAnimation, request.AnimationPath, request.Granny2Animation,
            request.ObserveTextures, cancellationToken), cancellationToken);
    }
}

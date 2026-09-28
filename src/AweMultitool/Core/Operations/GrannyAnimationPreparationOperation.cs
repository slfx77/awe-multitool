using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prevalidates an explicitly selected Granny 2 clip through the common bounded loader.</summary>
internal sealed class GrannyAnimationPreparationOperation : IExecutableOperation<string, Gr2TypeTree>
{
    /// <summary>Reads the exact animation once before model jobs can create output.</summary>
    /// <param name="request">The original animation path, never replaced by a discovered sibling.</param>
    /// <param name="cancellationToken">Cancels bounded reads and parsing boundaries.</param>
    /// <returns>A parsed tree containing at least one animation clip; source, format and cancellation failures propagate.</returns>
    public Task<Gr2TypeTree> ExecuteAsync(string request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request);
        return Task.Run(() => GrannyModelLoader.ReadGranny2Animation(request, null, cancellationToken,
            Array.MaxLength, qualifyEmptyAnimation: false), cancellationToken);
    }
}

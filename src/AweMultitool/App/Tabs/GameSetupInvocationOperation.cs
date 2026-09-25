using AweMultitool.Core.Install;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

/// <summary>Routes one independent invocation through the registered portable setup operation.</summary>
internal sealed class GameSetupInvocationOperation : IExecutableOperation<GameSetupInvocation, GameSetupResult>
{
    /// <summary>Observes the original terminal result before shared cancellation can suppress confirmation.</summary>
    /// <param name="request">The captured native invocation.</param>
    /// <param name="cancellationToken">The shared job's explicit cancellation.</param>
    /// <returns>The unchanged portable outcome with all completed steps.</returns>
    public async Task<GameSetupResult> ExecuteAsync(GameSetupInvocation request, CancellationToken cancellationToken = default)
    {
        var result = await AweOperations.SetupGameAsync(request.Request, cancellationToken).ConfigureAwait(false);
        request.Completed(result);
        return result;
    }
}

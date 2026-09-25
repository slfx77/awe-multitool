using AweMultitool.Core.Install;

namespace AweMultitool;

/// <summary>Retains the captured request and a terminal observer independent of shared cancellation confirmation.</summary>
/// <param name="Request">The original options and per-step observer.</param>
/// <param name="Completed">Retains the full portable outcome before returning it to the shared job.</param>
internal sealed record GameSetupInvocation(GameSetupRequest Request, Action<GameSetupResult> Completed);

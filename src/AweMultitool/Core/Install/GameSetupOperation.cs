using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Install;

/// <summary>Executes the existing game setup and restore sequence for both native and command-line callers.</summary>
public sealed class GameSetupOperation : IExecutableOperation<GameSetupRequest, GameSetupResult>
{
    /// <summary>Runs captured setup steps on a worker and retains their ordered outcomes.</summary>
    /// <param name="request">The independent game directory, supplied components, options and optional observer.</param>
    /// <param name="cancellationToken">Stops between actions and during DLL staging, without interrupting a patch or restore.</param>
    /// <returns>A partial or complete result; expected file failures and cancellation are recorded in the result.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <remarks>An already canceled request returns an empty canceled result. Unexpected failures and observer
    /// exceptions propagate. The operation never launches the game, downloads components or rolls back earlier writes.</remarks>
    public Task<GameSetupResult> ExecuteAsync(GameSetupRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Execute(request, cancellationToken), CancellationToken.None);
    }

    /// <summary>Captures file failures at iterator boundaries while keeping observer failures separate.</summary>
    /// <param name="request">The immutable options used throughout this sequence.</param>
    /// <param name="cancellationToken">Cancellation checked by the file-step enumerator.</param>
    /// <returns>Completed steps, the first expected failure, or an explicit canceled state.</returns>
    private static GameSetupResult Execute(GameSetupRequest request, CancellationToken cancellationToken)
    {
        var completed = new List<GameSetupStep>();
        using var steps = EnumerateSteps(request, cancellationToken).GetEnumerator();
        while (true)
        {
            bool hasStep;
            try
            {
                hasStep = steps.MoveNext();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new GameSetupResult(request, completed.AsReadOnly(), null, true);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new GameSetupResult(request, completed.AsReadOnly(), error, false);
            }

            if (!hasStep) return new GameSetupResult(request, completed.AsReadOnly(), null, false);
            completed.Add(steps.Current);
            request.StepCompleted?.Invoke(steps.Current);
        }
    }

    /// <summary>Applies the existing step-selection rules and yields only completed file decisions.</summary>
    /// <param name="request">The original directory and options; supplied DLLs do not narrow step selection.</param>
    /// <param name="cancellationToken">Stops between actions and before a staged DLL replaces its destination.</param>
    /// <returns>Outcomes in executable, wrapper, hook and support-file order, or the corresponding restore order.</returns>
    /// <exception cref="DirectoryNotFoundException">The game directory does not exist.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested between file actions.</exception>
    private static IEnumerable<GameSetupStep> EnumerateSteps(
        GameSetupRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(request.GameDirectory))
            throw new DirectoryNotFoundException($"Directory not found: {request.GameDirectory}");

        var all = !request.CdCheck && !request.Launcher && !request.Restore;
        if (request.Restore || all || request.CdCheck)
        {
            // Measure both original inputs before patching either, retaining the command's admission order.
            var executables = CdCheckPatch.Inspect(request.GameDirectory);
            foreach (var status in executables)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (status.State == CdCheckState.Missing && !status.Target.Required) continue;
                var outcome = request.Restore
                    ? CdCheckPatch.Restore(status, request.DryRun)
                    : CdCheckPatch.Apply(status, request.Force, request.DryRun);
                yield return new GameSetupStep(GameSetupStepKind.File, status.Target.FileName, outcome,
                    request.Restore ? GameSetupAction.Restore : GameSetupAction.Patch);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (request.Restore)
        {
            foreach (var (fileName, outcome) in LauncherAssets.RemoveSteps(
                         request.GameDirectory, request.DryRun, cancellationToken))
                yield return new GameSetupStep(GameSetupStepKind.File, fileName, outcome, GameSetupAction.Restore);
            yield break;
        }

        if (request.WrapperSource is not null)
        {
            var outcome = LauncherAssets.DeployWrapper(
                request.GameDirectory, request.WrapperSource, request.Force, request.DryRun, cancellationToken);
            yield return new GameSetupStep(GameSetupStepKind.File, LauncherAssets.WrapperFileName,
                outcome, GameSetupAction.Install);
        }
        else if (all && !File.Exists(Path.Combine(request.GameDirectory, LauncherAssets.WrapperFileName)))
        {
            yield return new GameSetupStep(GameSetupStepKind.MissingWrapper, LauncherAssets.WrapperFileName);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (request.HookSource is not null)
        {
            var outcome = LauncherAssets.DeployHook(
                request.GameDirectory, request.HookSource, request.Force, request.DryRun, cancellationToken);
            yield return new GameSetupStep(GameSetupStepKind.File, LauncherAssets.HookFileName,
                outcome, GameSetupAction.Install);
        }
        else if (all && !File.Exists(Path.Combine(request.GameDirectory, LauncherAssets.HookFileName)))
        {
            yield return new GameSetupStep(GameSetupStepKind.MissingHook, LauncherAssets.HookFileName);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (all || request.Launcher)
        {
            foreach (var (fileName, outcome) in LauncherAssets.WriteSteps(
                         request.GameDirectory, request.Force, request.DryRun, cancellationToken))
                yield return new GameSetupStep(GameSetupStepKind.File, fileName, outcome, GameSetupAction.Write);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }
}

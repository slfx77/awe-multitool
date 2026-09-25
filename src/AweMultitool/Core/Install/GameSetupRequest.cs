namespace AweMultitool.Core.Install;

/// <summary>Captures an independent game-directory operation without depending on the Explore source.</summary>
/// <param name="GameDirectory">The installed directory containing the game executables.</param>
/// <param name="CdCheck">Selects executable patching; with no step flags, all setup steps run.</param>
/// <param name="Launcher">Selects launcher and configuration writing.</param>
/// <param name="WrapperSource">An optional caller-supplied DDrawCompat ZIP or DLL.</param>
/// <param name="HookSource">An optional caller-supplied JimmyHook DLL.</param>
/// <param name="Restore">Restores executables and removes support files instead of performing setup.</param>
/// <param name="DryRun">Inspects and reports intended actions without writing, replacing or removing files.</param>
/// <param name="Force">Allows unknown hashes and replacement of support files; expected patch bytes remain mandatory.</param>
public sealed record GameSetupRequest(
    string GameDirectory,
    bool CdCheck = false,
    bool Launcher = false,
    string? WrapperSource = null,
    string? HookSource = null,
    bool Restore = false,
    bool DryRun = false,
    bool Force = false)
{
    /// <summary>Observes each ordered outcome after it is retained, on the operation worker thread.</summary>
    /// <remarks>Observers must marshal native updates themselves. Exceptions propagate without being reclassified
    /// as file failures. An observer may cancel the supplied token; cancellation is observed before the next
    /// file action. Already completed writes are not rolled back.</remarks>
    public Action<GameSetupStep>? StepCompleted { get; init; }
}

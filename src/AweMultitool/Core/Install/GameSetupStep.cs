namespace AweMultitool.Core.Install;

/// <summary>Describes one ordered setup outcome without GUI text or terminal markup.</summary>
/// <param name="Kind">Whether this is a file decision or an optional-component notice.</param>
/// <param name="FileName">The invariant target name relative to the game directory.</param>
/// <param name="Result">The file outcome, or null for an optional-component notice.</param>
/// <param name="Action">The requested action used to describe applied and dry-run file outcomes.</param>
public sealed record GameSetupStep(
    GameSetupStepKind Kind,
    string FileName,
    InstallResult? Result = null,
    GameSetupAction Action = GameSetupAction.Patch);

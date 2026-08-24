namespace AweMultitool.Core.Install;

/// <summary>What a repair step did to one file. Every step reports in these terms.</summary>
public enum InstallAction
{
    /// <summary>The step wrote the file.</summary>
    Applied,

    /// <summary>The file was already in the wanted state, so nothing was written.</summary>
    AlreadyApplied,

    /// <summary>The step had nothing to act on, or deliberately left an existing file alone.</summary>
    Skipped,

    /// <summary>The step deleted the file.</summary>
    Removed,
}

/// <summary>
/// One step's outcome for one file: what happened, plus a fact about the file that explains why.
/// </summary>
/// <remarks>
/// <see cref="Detail"/> states the observation rather than the action — "original build, backup
/// written" — so a dry run and a real run can share it and only the verb the caller prints differs.
/// </remarks>
/// <param name="Action">What happened to the file.</param>
/// <param name="Detail">Why, in a form fit to print after the action.</param>
public sealed record InstallResult(InstallAction Action, string Detail);

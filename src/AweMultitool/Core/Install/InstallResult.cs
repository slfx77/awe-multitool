namespace AweMultitool.Core.Install;

/// <summary>
///     One step's outcome for one file: what happened, plus a fact about the file that explains why.
/// </summary>
/// <remarks>
///     <see cref="Detail" /> states the observation rather than the action — "original build, backup
///     written" — so a dry run and a real run can share it and only the verb the caller prints differs.
/// </remarks>
/// <param name="Action">What happened to the file.</param>
/// <param name="Detail">Why, in a form fit to print after the action.</param>
public sealed record InstallResult(InstallAction Action, string Detail);
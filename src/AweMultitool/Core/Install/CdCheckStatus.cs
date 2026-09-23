namespace AweMultitool.Core.Install;

/// <summary>What one executable in a game directory currently is.</summary>
/// <param name="Target">The description this file was measured against.</param>
/// <param name="FilePath">Full path to the file.</param>
/// <param name="State">Which of the known builds it is, if any.</param>
/// <param name="Sha256">Its hash, or <see langword="null" /> when the file is absent.</param>
public sealed record CdCheckStatus(
    CdCheckTarget Target,
    string FilePath,
    CdCheckState State,
    string? Sha256);
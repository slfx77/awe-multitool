namespace AweMultitool.Core.Install;

/// <summary>
///     One executable the disc check lives in: where the check starts in the file, and the two hashes
///     that bracket the edit.
/// </summary>
/// <param name="FileName">File name inside the game directory.</param>
/// <param name="Offset">File offset of the check's prologue.</param>
/// <param name="OriginalSha256">SHA-256 of the retail file.</param>
/// <param name="PatchedSha256">SHA-256 the same file must have once patched.</param>
/// <param name="Required">Whether an install is unusable without this file.</param>
public sealed record CdCheckTarget(
    string FileName,
    long Offset,
    string OriginalSha256,
    string PatchedSha256,
    bool Required);
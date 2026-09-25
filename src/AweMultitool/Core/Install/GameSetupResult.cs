namespace AweMultitool.Core.Install;

/// <summary>Preserves completed setup steps even when a later action fails or cancellation stops the sequence.</summary>
/// <param name="Request">The captured options describing the independent input and intended action.</param>
/// <param name="Steps">An immutable ordered snapshot of completed outcomes and optional-component notices.</param>
/// <param name="Error">The first expected file failure, or null when no file failure occurred.</param>
/// <param name="IsCanceled">Whether cancellation prevented completion of the entire sequence.</param>
public sealed record GameSetupResult(
    GameSetupRequest Request,
    IReadOnlyList<GameSetupStep> Steps,
    Exception? Error,
    bool IsCanceled)
{
    /// <summary>Whether every selected step completed without a file failure or cancellation.</summary>
    /// <remarks>A successful run may contain skipped files and missing optional components. Dry-run success
    /// describes inspection only; neither success nor failure implies that prior changes were rolled back.</remarks>
    public bool Succeeded => Error is null && !IsCanceled;
}

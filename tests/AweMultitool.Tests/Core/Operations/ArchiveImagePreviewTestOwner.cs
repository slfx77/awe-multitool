namespace AweMultitool.Tests.Core.Operations;

/// <summary>Records ordered prerequisite retirement without introducing a second source or scheduler.</summary>
internal sealed class ArchiveImagePreviewTestOwner : IAsyncDisposable
{
    private readonly Action _release;

    /// <summary>Retains the fixture's release observation.</summary>
    /// <param name="release">The action performed when this ordered prerequisite is released.</param>
    internal ArchiveImagePreviewTestOwner(Action release) => _release = release;

    /// <summary>Performs the fixture's exact release observation.</summary>
    /// <returns>Immediate completion after the observation succeeds.</returns>
    public ValueTask DisposeAsync()
    {
        _release();
        return ValueTask.CompletedTask;
    }
}

using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>A source whose actual last-lease cleanup can be delayed or failed without replacing BrowserSession.</summary>
internal sealed class BrowserSourceLoadTestSource : IAssetSource
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposalCalls;

    /// <summary>Creates an otherwise empty source, optionally holding cleanup until the test releases it.</summary>
    /// <param name="delayDisposal">Whether last-owner disposal remains incomplete until explicitly released.</param>
    internal BrowserSourceLoadTestSource(bool delayDisposal = false)
    {
        if (!delayDisposal) _release.SetResult();
    }

    /// <summary>Identifies this particular source independently of session generation numbers.</summary>
    public string Id { get; } = Guid.NewGuid().ToString("N");
    /// <summary>Uses the source identity for display in tests.</summary>
    public string DisplayName => Id;
    /// <summary>Uses exact path comparisons.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>Counts actual last-owner cleanup calls.</summary>
    internal int DisposalCalls => Volatile.Read(ref _disposalCalls);
    /// <summary>Signals entry into last-owner cleanup.</summary>
    internal TaskCompletionSource DisposalEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Rejects asset enumeration; these tests exercise session ownership rather than readers.</summary>
    /// <param name="prefix">Unused source prefix.</param><param name="cancellationToken">Unused reader cancellation.</param>
    /// <returns>No enumeration is provided.</returns>
    /// <exception cref="NotSupportedException">Enumeration is outside this fixture's scope.</exception>
    public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    /// <summary>Rejects asset reads; the load callback controls the test's pending work.</summary>
    /// <param name="reference">Unused asset reference.</param><param name="cancellationToken">Unused reader cancellation.</param>
    /// <returns>No stream is provided.</returns>
    /// <exception cref="NotSupportedException">Reads are outside this fixture's scope.</exception>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    /// <summary>Records real source cleanup and awaits the test's release or failure.</summary>
    /// <returns>Completion only after the cleanup gate finishes.</returns>
    public async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposalCalls);
        DisposalEntered.TrySetResult();
        await _release.Task;
    }

    /// <summary>Allows the real last-lease cleanup to complete.</summary>
    internal void ReleaseDisposal() => _release.TrySetResult();

    /// <summary>Makes the real last-lease cleanup fail.</summary>
    /// <param name="failure">The exact failure that must remain observable.</param>
    internal void FailDisposal(Exception failure) => _release.TrySetException(failure);
}

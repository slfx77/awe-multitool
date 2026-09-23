using System.Runtime.CompilerServices;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Supplies a controlled actual BrowserSession owner whose asynchronous retirement can be observed.</summary>
internal sealed class NativeLeaseTestSource : IAssetSource
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Exception? _failure;

    /// <summary>Creates an initially held source release with an optional exact failure object.</summary>
    /// <param name="failure">Exception thrown only after the test releases the disposal gate.</param>
    internal NativeLeaseTestSource(Exception? failure = null) => _failure = failure;

    /// <summary>Counts actual source disposal calls independently of wrapper callers.</summary>
    internal int DisposalCalls { get; private set; }

    /// <summary>Gets a source identity; the tests compare actual snapshot ownership rather than this label.</summary>
    public string Id => "native-lease-test-source";

    /// <summary>Gets the unused display label.</summary>
    public string DisplayName => Id;

    /// <summary>Uses explicit ordinal asset paths in this empty source.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;

    /// <summary>Enumerates no assets while respecting caller cancellation.</summary>
    /// <param name="prefix">Unused prefix because this ownership fixture has no entries.</param>
    /// <param name="cancellationToken">Caller cancellation observed before empty completion.</param>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        yield break;
    }

    /// <summary>Rejects payload reads because these tests exercise only the real session's ownership transitions.</summary>
    /// <param name="reference">Any reference; the fixture contains no assets.</param>
    /// <param name="cancellationToken">Cancellation takes precedence over the unsupported read.</param>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new NotSupportedException("The lease fixture has no payloads.");
    }

    /// <summary>Counts entry to the actual asynchronous disposal before waiting for controlled completion.</summary>
    /// <returns>A completion that retains the exact optional source failure.</returns>
    public async ValueTask DisposeAsync()
    {
        DisposalCalls++;
        await _release.Task.ConfigureAwait(false);
        if (_failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failure).Throw();
        }
    }

    /// <summary>Allows the sole expected source release to complete without canceling cleanup.</summary>
    internal void CompleteRelease() => _release.TrySetResult();
}

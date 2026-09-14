using AweMultitool.Core.Diagnostics;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Retains the existing Explore lease for native retirement with optional release observations.</summary>
internal sealed class ObservedNativeSourceLease : IAsyncDisposable
{
    private readonly BrowserLease _lease;
    private readonly ViewerParityTrace? _trace;
    private readonly object _gate = new();
    private Task? _release;

    /// <summary>Accepts ownership of an already acquired lease inside the native preparation factory.</summary>
    /// <param name="lease">The actual session lease released after native dependents retire.</param>
    /// <param name="trace">Optional borrowed parity writer; null leaves ownership and release behavior unchanged.</param>
    internal ObservedNativeSourceLease(BrowserLease lease, ViewerParityTrace? trace = null)
    {
        _lease = lease;
        _trace = trace;
        _trace?.Record("native-source-acquired", new { sourceGeneration = lease.Snapshot.Generation });
    }

    /// <summary>Releases the original session lease once, after the shared view retires its prepared scene.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_release is not null) return new ValueTask(_release);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = completion.Task;
            _ = ReleaseAsync(completion);
            return new ValueTask(_release);
        }
    }

    /// <summary>Drains the sole release callback and optionally records it after publishing the shared completion marker.</summary>
    /// <param name="completion">The task shared by all release callers, including any source or trace failure.</param>
    private async Task ReleaseAsync(TaskCompletionSource completion)
    {
        try
        {
            await _lease.DisposeAsync().ConfigureAwait(false);
            _trace?.Record("native-source-released", new { sourceGeneration = _lease.Snapshot.Generation });
            completion.TrySetResult();
        }
        catch (Exception exception) { completion.TrySetException(exception); }
    }
}
